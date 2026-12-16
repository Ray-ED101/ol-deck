using System.Diagnostics;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// One agent per signed-in session. With a tray icon the window is easy to
/// forget about, so launching the executable again must not collide with
/// the running copy over the port: a named mutex spots the duplicate before
/// any server starts, and a named event lets a normal second launch ask the
/// running copy to show its window, then exit. A <c>--tray</c> second launch
/// (auto-start racing a manual start) just exits quietly. The names are in
/// the Local namespace, so another signed-in user gets their own agent —
/// and an honest port-in-use error if both want 8767.
///
/// A second named event carries <c>--quit</c>: a launch with that
/// argument asks the running copy to stop cleanly — server stopped,
/// state flushed, tray icon removed — and waits for it to be gone, so an
/// installer can replace the executable without force-killing anything.
/// It is local to the signed-in session by construction; no endpoint
/// and nothing the phone can send reaches it.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\ol-DeckAgent";
    private const string ShowEventName = @"Local\ol-DeckAgent.ShowWindow";
    private const string QuitEventName = @"Local\ol-DeckAgent.Quit";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showRequested;
    private readonly EventWaitHandle _quitRequested;

    private SingleInstance(Mutex mutex, EventWaitHandle showRequested, EventWaitHandle quitRequested)
    {
        _mutex = mutex;
        _showRequested = showRequested;
        _quitRequested = quitRequested;
    }

    /// <summary>The claim on being the agent, or null when one is already
    /// running in this session. The show event is created here, before the
    /// server starts, so a second launch always has someone to signal.</summary>
    public static SingleInstance? TryAcquire()
    {
        Mutex mutex;
        bool created;
        try
        {
            mutex = new Mutex(initiallyOwned: false, MutexName, out created);
        }
        catch (UnauthorizedAccessException)
        {
            // The other executable, elevated: its mutex sits at high
            // integrity and this process may not open it, which is
            // itself the answer that an agent is running. The names
            // are shared across both executables on purpose, so the
            // two modes can never fight over the port or the layouts.
            return null;
        }

        if (!created)
        {
            mutex.Dispose();
            return null;
        }

        // Existence is the claim, not ownership: holding the handle for the
        // life of the process is enough, and there is no abandoned-mutex
        // case to recover from after a crash.
        return new SingleInstance(
            mutex,
            new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName),
            new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName));
    }

    /// <summary>Asks the running copy to show its window. Creating the
    /// event when it is missing covers the sliver of startup between the
    /// other copy claiming the mutex and creating the event: the signal
    /// stays set, and its listener picks it up as soon as it starts.</summary>
    public static void SignalExisting()
    {
        try
        {
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            show.Set();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException
                                       or WaitHandleCannotBeOpenedException)
        {
            // The running copy is there either way; the tray icon still
            // opens it. A second launch never crashes over this.
        }
    }

    /// <summary>
    /// Asks the running copy in this session to quit, and waits until it
    /// is actually gone. True when no agent is running at the end of it,
    /// including when none was running to begin with — <c>--quit</c>
    /// against nothing starts nothing and leaves no signal behind to
    /// kill the next launch. False only when an agent is still there
    /// after <paramref name="timeout"/> (a modal dialog nobody has
    /// answered, say), which is the answer an installer needs before it
    /// decides what to do; nothing here force-kills it.
    /// </summary>
    public static bool SignalQuitAndWait(TimeSpan timeout)
    {
        if (!IsRunning())
        {
            return true;
        }

        EventWaitHandle quit;
        try
        {
            quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException
                                       or WaitHandleCannotBeOpenedException)
        {
            return false;
        }

        using (quit)
        {
            // The claim is the mutex existing, so the agent being gone
            // is the mutex being gone. Each check lets go of its handle
            // again: holding one would keep the object alive past the
            // agent itself and wait for ever. The signal is repeated
            // while waiting, which covers the sliver of startup between
            // the other copy claiming the mutex and listening for it.
            var deadline = DateTimeOffset.UtcNow + timeout;
            var nextSignal = DateTimeOffset.MinValue;
            while (DateTimeOffset.UtcNow < deadline)
            {
                if (!IsRunning())
                {
                    return true;
                }

                if (DateTimeOffset.UtcNow >= nextSignal)
                {
                    quit.Set();
                    nextSignal = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
                }

                Thread.Sleep(100);
            }

            return !IsRunning();
        }
    }

    /// <summary>Which mode the running copy is, from its token's
    /// integrity, or null where Windows will not read it. Never its
    /// file name: the ordinary executable run as administrator is
    /// admin mode, and the name said otherwise — which is how a
    /// second launch could be told the wrong copy was serving. The
    /// names below only find the process; the mutex above is the
    /// protection, not this.</summary>
    public static bool? RunningAdmin()
    {
        var session = Process.GetCurrentProcess().SessionId;
        foreach (var name in new[] { "ol-DeckAgent-Admin", "ol-DeckAgent" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process)
                {
                    try
                    {
                        if (process.Id != Environment.ProcessId
                            && process.SessionId == session)
                        {
                            return AppCloseRules.AdminFromIntegrity(
                                Elevation.IntegrityOf(process.Id));
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException
                                                   or System.ComponentModel.Win32Exception)
                    {
                        // Gone mid-list; the mutex already answered.
                    }
                }
            }
        }

        return null;
    }

    private static bool IsRunning()
    {
        try
        {
            if (!Mutex.TryOpenExisting(MutexName, out var mutex))
            {
                return false;
            }

            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // An elevated copy's mutex, at high integrity.
            return true;
        }
    }

    /// <summary>Runs <paramref name="showWindow"/> (on a background thread;
    /// marshalling to the window is the window's business) whenever another
    /// launch asks for the window.</summary>
    public void ListenForShowRequests(Action showWindow)
    {
        var thread = new Thread(() =>
        {
            try
            {
                while (_showRequested.WaitOne())
                {
                    showWindow();
                }
            }
            catch (ObjectDisposedException)
            {
                // Quitting disposed the event under the wait; done.
            }
        })
        {
            IsBackground = true,
            Name = "ol-DeckAgent show-window listener",
        };
        thread.Start();
    }

    /// <summary>Runs <paramref name="quit"/> (on a background thread;
    /// marshalling to the window is the window's business) when a
    /// <c>--quit</c> launch asks this copy to stop. Once: quitting is
    /// not a thing that happens twice.</summary>
    public void ListenForQuitRequests(Action quit)
    {
        var thread = new Thread(() =>
        {
            try
            {
                if (_quitRequested.WaitOne())
                {
                    quit();
                }
            }
            catch (ObjectDisposedException)
            {
                // Quitting some other way disposed the event; done.
            }
        })
        {
            IsBackground = true,
            Name = "ol-DeckAgent quit listener",
        };
        thread.Start();
    }

    public void Dispose()
    {
        _quitRequested.Dispose();
        _showRequested.Dispose();
        _mutex.Dispose();
    }
}
