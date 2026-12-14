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
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\ol-DeckAgent";
    private const string ShowEventName = @"Local\ol-DeckAgent.ShowWindow";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showRequested;

    private SingleInstance(Mutex mutex, EventWaitHandle showRequested)
    {
        _mutex = mutex;
        _showRequested = showRequested;
    }

    /// <summary>The claim on being the agent, or null when one is already
    /// running in this session. The show event is created here, before the
    /// server starts, so a second launch always has someone to signal.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: false, MutexName, out var created);
        if (!created)
        {
            mutex.Dispose();
            return null;
        }

        // Existence is the claim, not ownership: holding the handle for the
        // life of the process is enough, and there is no abandoned-mutex
        // case to recover from after a crash.
        return new SingleInstance(
            mutex, new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName));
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

    public void Dispose()
    {
        _showRequested.Dispose();
        _mutex.Dispose();
    }
}
