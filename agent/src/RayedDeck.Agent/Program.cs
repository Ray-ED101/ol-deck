using System.Net.Sockets;
using System.Windows;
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
/// The window is code-only WPF, which is per-monitor DPI aware on its
/// own and measures in device-independent units; WinForms survives only
/// for the tray icon WPF does not have.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Before any window machinery: --quit is a headless request to
        // the running copy, and it wins over --tray.
        if (StartupCommand.RequestsQuit(args))
        {
            return SingleInstance.SignalQuitAndWait(TimeSpan.FromSeconds(10)) ? 0 : 1;
        }

        var startInTray = StartupCommand.StartsInTray(args);
        using var instance = SingleInstance.TryAcquire();
        if (instance is null)
        {
            if (!startInTray)
            {
                SingleInstance.SignalExisting();
            }

            return 0;
        }

        // Explicit shutdown, because a tray start shows no window at
        // all and closing the window only hides it: Quit is the one
        // thing that ends the loop, and it says so itself. Made before
        // the server starts so a startup failure has a dialog to show.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        AgentServer? server = null;
        try
        {
            server = new AgentServer(StartupCommand.WithoutOwnArguments(args));
            // No message loop exists yet, so blocking here cannot deadlock.
            server.StartAsync().GetAwaiter().GetResult();
        }
        catch (IOException ex) when (ex.InnerException is SocketException
        { SocketErrorCode: SocketError.AddressAlreadyInUse })
        {
            server?.Log.Write(AgentLogLevel.Error, "startup-failed", "kind=port-in-use");
            // A second copy in this session never gets this far, so the port
            // is held by another program, or an agent in another session.
            WpfUi.Message(null, "ol-DeckAgent",
                $"Port {AgentServer.Port} is already in use by another program, " +
                "so ol-DeckAgent cannot serve the phone. Close whatever is " +
                "using the port and try again.");
            return 1;
        }
        catch (Exception ex)
        {
            // The type only: an exception message can quote a path.
            server?.Log.Write(AgentLogLevel.Error, "startup-failed", $"kind={ex.GetType().Name}");
            WpfUi.Message(null, "ol-DeckAgent",
                $"ol-DeckAgent could not start.\n\n{ex.Message}");
            return 1;
        }

        // A window bug is logged and said plainly rather than taking the
        // server down with it; see ReportUiException for the bounds.
        app.DispatcherUnhandledException += (_, e) =>
        {
            ReportUiException(server!.Log, e.Exception);
            e.Handled = true;
        };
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
            var window = new MainWindow(server!);
            app.MainWindow = window;
            instance.ListenForShowRequests(window.ShowWindow);
            instance.ListenForQuitRequests(window.RequestQuit);
            if (!startInTray)
            {
                window.Show();
            }

            // A tray start runs the loop with the window never shown:
            // the tray icon is already there, and a show or quit request
            // that arrived during startup is queued on the dispatcher
            // and honoured as soon as the loop turns.
            app.Run();
            return 0;
        }
        finally
        {
            server!.StopAsync().GetAwaiter().GetResult();
        }
    }

    private static DateTimeOffset _lastUiErrorShown = DateTimeOffset.MinValue;

    /// <summary>
    /// A bug in a window, caught where the dispatcher hands it over. It
    /// is logged with its type and the method it came from — never its
    /// message, which can quote a path — and the person is told once,
    /// with where the log is, while the agent keeps serving the phone.
    /// This hides nothing: the error is on screen and in Copy
    /// diagnostics, and a window left in a bad state can be closed and
    /// reopened. A painting bug can fire on every frame, so the dialog
    /// is shown at most once a minute; every one is still a log line the
    /// rotating log bounds.
    /// </summary>
    private static void ReportUiException(AgentLog log, Exception ex)
    {
        log.Write(AgentLogLevel.Error, "ui-exception",
            $"kind={ex.GetType().Name} site={Site(ex)}");
        var now = DateTimeOffset.UtcNow;
        if (now - _lastUiErrorShown < TimeSpan.FromMinutes(1))
        {
            return;
        }

        _lastUiErrorShown = now;
        try
        {
            // No owner: the window that failed may be a modal editor or
            // hidden in the tray, and this dialog must be reachable
            // either way.
            WpfUi.Message(null, "ol-DeckAgent",
                "ol-DeckAgent hit a window error and kept running; the phone "
                + "is still being served.\n\n"
                + $"{ex.GetType().Name} in {Site(ex)}\n\n"
                + "If a window looks wrong, close and reopen it. Copy "
                + "diagnostics in the agent window carries the log line "
                + "for this, and the log itself is in the RayedDeck folder "
                + "under your local app data.");
        }
        catch (InvalidOperationException)
        {
            // No window to show it on; the log line already landed.
        }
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
