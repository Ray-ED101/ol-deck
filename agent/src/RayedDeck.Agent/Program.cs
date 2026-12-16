using System.Net.Sockets;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// ol-DeckAgent — a small home-LAN companion for the Android panel.
///
/// One copy per signed-in session, claimed before anything else starts: a
/// second launch asks the running copy to show its window and exits, and a
/// <c>--tray</c> second launch (auto-start) exits quietly. Then the server
/// starts, so a startup failure (the port already in use, above all) is a
/// dialog rather than a window that looks alive while nothing is
/// listening. The window runs until Quit; closing it only hides it to the
/// system tray, and <c>--tray</c> starts it hidden there.
///
/// <c>--quit</c> is the other launch: it asks the running copy in this
/// session to stop cleanly, waits up to ten seconds for it to be gone,
/// and starts nothing. Exit code 0 means no agent is running afterwards
/// (including when none was), 1 that one is still there. That is the
/// contract an installer needs before replacing the executable, and it
/// is reachable only from this PC's command line.
///
/// The window is WinUI 3, per-monitor DPI aware and measuring in
/// device-independent units; the tray icon is Shell_NotifyIcon by hand,
/// because WinUI has none. This Main is the agent's own rather than the
/// XAML-generated one (<c>DISABLE_XAML_GENERATED_MAIN</c>), because
/// everything above has to happen before any window machinery: the
/// dialogs before there is a window are the native message box, and
/// <see cref="Application.Start"/> is reached only with a server already
/// listening.
/// </summary>
internal static class Program
{
    private static AgentServer? _server;
    private static SingleInstance? _instance;
    private static MainWindow? _window;
    private static bool _startInTray;
    private static int _stopped;

    [STAThread]
    private static int Main(string[] args)
    {
        // Before any window machinery: --quit is a headless request to
        // the running copy, and it wins over --tray.
        if (StartupCommand.RequestsQuit(args))
        {
            return SingleInstance.SignalQuitAndWait(TimeSpan.FromSeconds(10)) ? 0 : 1;
        }

        _startInTray = StartupCommand.StartsInTray(args);
        // A mode switch's successor, started by the copy it replaces
        // before that copy quits — so a declined administrator prompt
        // leaves the old agent serving — and waiting here for the
        // claim and the port that copy releases as it goes. See
        // ModeSwitchHandoff; an ordinary second launch waits for
        // nothing and is answered below.
        var modeSwitchFrom = ModeSwitchRules.PredecessorProcessId(args);
        using var instance = modeSwitchFrom is null
            ? SingleInstance.TryAcquire()
            : ModeSwitchHandoff.TryAcquireAfterPredecessor();
        if (instance is null)
        {
            if (modeSwitchFrom is not null)
            {
                DeckUi.MessageBox("ol-DeckAgent",
                    "The agent mode could not be switched: the copy that "
                    + "was running did not finish quitting, so this one "
                    + "did not start and nothing was force-closed.\n\n"
                    + "Quit the running agent from its window or tray "
                    + "icon, then start the mode you want.");
                return 1;
            }

            if (!_startInTray)
            {
                SingleInstance.SignalExisting();
                // One agent across both executables, said clearly: a
                // second launch that silently showed the other mode's
                // window would leave the person thinking this one ran.
                DeckUi.MessageBox("ol-DeckAgent",
                    AgentModeRules.AlreadyRunningMessage(SingleInstance.RunningAdmin()));
            }

            return 0;
        }

        _instance = instance;
        if (modeSwitchFrom is not null)
        {
            ModeSwitchHandoff.WaitForPortFree(AgentServer.Port);
        }

        AgentServer? server = null;
        try
        {
            server = new AgentServer(StartupCommand.WithoutOwnArguments(args));
            // Off this thread even here: no message loop exists yet, and
            // a continuation posted to a dispatcher that is not turning
            // is the quit bug below in miniature.
            Task.Run(server.StartAsync).GetAwaiter().GetResult();
        }
        catch (IOException ex) when (ex.InnerException is SocketException
        { SocketErrorCode: SocketError.AddressAlreadyInUse })
        {
            server?.Log.Write(AgentLogLevel.Error, "startup-failed", "kind=port-in-use");
            // A second copy in this session never gets this far, so the port
            // is held by another program, or an agent in another session.
            DeckUi.MessageBox("ol-DeckAgent",
                $"Port {AgentServer.Port} is already in use by another program, " +
                "so ol-DeckAgent cannot serve the phone. Close whatever is " +
                "using the port and try again.");
            return 1;
        }
        catch (Exception ex)
        {
            // The type only: an exception message can quote a path.
            server?.Log.Write(AgentLogLevel.Error, "startup-failed", $"kind={ex.GetType().Name}");
            DeckUi.MessageBox("ol-DeckAgent",
                $"ol-DeckAgent could not start.\n\n{ex.Message}");
            return 1;
        }

        _server = server;
        if (modeSwitchFrom is { } predecessor)
        {
            // Beside agent-started, whose admin and integrity are the
            // proof the switch landed in the mode it named.
            server.Log.Write(AgentLogLevel.Info, "mode-switch-completed",
                $"from-pid={predecessor} "
                + $"admin={(Elevation.IsAdmin ? "true" : "false")}");
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // Nothing can keep the process alive past this one; the log
            // line is so the next start has something to show for it.
            if (e.ExceptionObject is Exception ex)
            {
                server!.Log.Write(AgentLogLevel.Error, "unhandled-exception",
                    $"kind={ex.GetType().Name} site={Site(ex)}");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            server!.Log.Write(AgentLogLevel.Error, "background-exception",
                $"kind={e.Exception.GetType().Name} site={Site(e.Exception)}");
            e.SetObserved();
        };

        try
        {
            // Unpackaged and self-contained: the Windows App SDK
            // auto-initializer has already done its registration-free
            // WinRT, so there is no bootstrapper to call. The
            // synchronization context is what the generated Main would
            // have set, and an awaited dialog coming back on the UI
            // thread depends on it.
            Application.Start(_params =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
            return 0;
        }
        catch (Exception ex)
        {
            ReportStartupFailure(ex, "window-start");
            return 1;
        }
        finally
        {
            StopServer();
        }
    }

    /// <summary>
    /// The window, made when WinUI says the application has launched
    /// and not before. A tray start makes it and never activates it:
    /// the tray icon is already there, the loop is the application's
    /// own under an explicit shutdown, and a show or quit request that
    /// arrived during startup is queued on the dispatcher and honoured
    /// as soon as the loop turns.
    /// </summary>
    internal static void Launch()
    {
        try
        {
            var window = new MainWindow(_server!);
            _window = window;
            _instance!.ListenForShowRequests(window.ShowWindow);
            _instance.ListenForQuitRequests(window.RequestQuit);
            if (!_startInTray)
            {
                window.Activate();
            }
        }
        catch (Exception ex)
        {
            // Never silent again: the 2026-12-16 build disappeared
            // here with no window, dialog or useful log line.
            ReportStartupFailure(ex, "main-window");
            ExitApplication();
        }
    }

    private static void ReportStartupFailure(Exception ex, string stage)
    {
        _server?.Log.Write(AgentLogLevel.Error, "startup-failed",
            $"stage={stage} kind={ex.GetType().Name} site={Site(ex)}");
        DeckUi.MessageBox("ol-DeckAgent",
            "ol-DeckAgent could not open its window.\n\n"
            + $"{ex.GetType().Name} in {Site(ex)}\n{ex.Message}\n\n"
            + "This has been written to the agent log in the RayedDeck "
            + "folder under your local app data.");
    }

    /// <summary>
    /// How Quit ends the process, and the only way it may: the server
    /// stopped first, bounded, then the application told. A window
    /// calling <see cref="Application.Exit"/> itself would be trusting
    /// WinUI to hand this thread back afterwards, and the stop below is
    /// the one thing quitting must not lose — the v0.7.0 tray-quit bug
    /// was a headless agent holding the port, and its shape is not
    /// worth meeting again in a new framework. The windows are already
    /// closed when this is called, so the bounded wait is nobody's
    /// frozen window.
    /// </summary>
    internal static void ExitApplication()
    {
        StopServer();
        Application.Current.Exit();
    }

    /// <summary>
    /// The server stop, once however many ask. The v0.7.0 tray-quit
    /// bug, and its fix, carried over whole. This used to be
    /// server.StopAsync().GetAwaiter().GetResult() on the UI thread,
    /// after the message loop had returned and the dispatcher had shut
    /// down: the stop's continuations were captured by the dispatcher's
    /// synchronization context and posted to a loop that would never
    /// turn again, so the icon and window went and the process stayed,
    /// headless, for Task Manager. Now the stop runs on a thread-pool
    /// thread with ConfigureAwait(false) inside, the host's own
    /// shutdown timeout is three seconds, and the whole stop is bounded
    /// at six. Past that the process exits anyway, said in the log: the
    /// stores are written as they change, so a longer wait saves nothing
    /// and a headless agent holding the port costs the next launch.
    /// </summary>
    private static void StopServer()
    {
        if (_server is not { } server || Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        var outcome = ShutdownCoordinator
            .StopBoundedAsync(server.StopAsync, TimeSpan.FromSeconds(6))
            .GetAwaiter().GetResult();
        if (outcome != ShutdownOutcome.Completed)
        {
            server.Log.Write(AgentLogLevel.Warning, "agent-stop-bounded",
                $"outcome={outcome}");
            _instance?.Dispose();
            Environment.Exit(0);
        }
    }

    private static DateTimeOffset _lastUiErrorShown = DateTimeOffset.MinValue;

    /// <summary>
    /// A bug in a window, caught where WinUI hands it over. It is logged
    /// with its type and the method it came from — never its message,
    /// which can quote a path — and the person is told once, with where
    /// the log is, while the agent keeps serving the phone. This hides
    /// nothing: the error is on screen and in Copy diagnostics, and a
    /// window left in a bad state can be closed and reopened. A painting
    /// bug can fire on every frame, so the dialog is shown at most once a
    /// minute; every one is still a log line the rotating log bounds. A
    /// failure before the window exists is not handled here at all: there
    /// is no agent window to keep running, and swallowing it would leave
    /// a server with no door.
    /// </summary>
    internal static void ReportUiException(Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        if (_server is not { } server)
        {
            return;
        }

        if (_window is null)
        {
            e.Handled = true;
            ReportStartupFailure(e.Exception, "window-unhandled");
            ExitApplication();
            return;
        }

        e.Handled = true;
        var ex = e.Exception;
        server.Log.Write(AgentLogLevel.Error, "ui-exception",
            $"kind={ex.GetType().Name} site={Site(ex)}");
        var now = DateTimeOffset.UtcNow;
        if (now - _lastUiErrorShown < TimeSpan.FromMinutes(1))
        {
            return;
        }

        _lastUiErrorShown = now;
        // The native box, not a ContentDialog: the window that failed
        // may be a modal editor, hidden in the tray, or holding the one
        // dialog WinUI allows, and this must be reachable either way.
        DeckUi.MessageBox("ol-DeckAgent",
            "ol-DeckAgent hit a window error and kept running; the phone "
            + "is still being served.\n\n"
            + $"{ex.GetType().Name} in {Site(ex)}\n\n"
            + "If a window looks wrong, close and reopen it. Copy "
            + "diagnostics in the agent window carries the log line "
            + "for this, and the log itself is in the RayedDeck folder "
            + "under your local app data.");
    }

    /// <summary>The method an exception came from, by name only.</summary>
    private static string Site(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException is { } next)
        {
            inner = next;
        }

        return inner.TargetSite is { } method
            ? $"{method.DeclaringType?.Name}.{method.Name}"
            : "unknown";
    }
}
