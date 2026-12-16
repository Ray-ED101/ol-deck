using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>One app as a process snapshot found it: whether it is
/// running — null where Windows would not say reliably, never a
/// guessed false — and the real windows a graceful close may ask.
/// The windows are that app's alone, a Store app's frame included only
/// where its own process is inside it.</summary>
internal sealed record AppPresence(
    bool? Running, IReadOnlyList<IntPtr> Windows,
    IReadOnlyList<AppWindow>? Candidates = null);

/// <summary>One presented window of an app, for bringing the app to
/// the front after a launch: whether the taskbar would carry it, and
/// its place in Windows' front-to-back enumeration. The close list
/// above is narrower on purpose and unchanged by this.</summary>
internal sealed record AppWindow(IntPtr Handle, bool TaskbarWindow, int ZOrder);

/// <summary>How a graceful close ended. There is no fourth answer
/// where the process was killed, because nothing here ever does.</summary>
internal enum GracefulClose
{
    Closed,
    NoWindow,
    Refused,
    StillRunning,
}

/// <summary>A graceful close and, where Windows refused the message
/// itself, the Win32 error it answered with — kept, because the
/// version that threw it away blamed administrator rights for every
/// refusal, an agent already administrator included.</summary>
internal sealed record CloseResult(GracefulClose Status, int Error = 0);

/// <summary>
/// The one process-and-window reading every app tile shares.
///
/// Every app shortcut lights while its app runs now — the fixed apps,
/// the programs chosen at the PC, and a taskbar tile already saved —
/// and a state poll must not enumerate the PC's processes once for
/// each of them. So there is one snapshot, taken at most once in two
/// seconds and thrown away the moment a toggle changes something:
/// every process by name, every presented top-level window — visible
/// and uncloaked, because the shell cloaks a suspended Store app's
/// frame instead of hiding it and IsWindowVisible alone lit Settings
/// for ever (Core's window rules name the whole of it) — and the
/// processes inside a Store app's frame. A process's image path is
/// read only where its name could be an app somebody asked about, and
/// kept for the snapshot's life, so a same-named program in another
/// folder never counts and the ordinary poll stays cheap. The core
/// sampler is untouched by any of this.
///
/// Closing is graceful only, the taskbar tiles' rule now every app's:
/// WM_CLOSE to that app's own real windows, a bounded wait, and an
/// honest still-running answer when the program asks about unsaved
/// work, lives in the tray, or runs with rights this agent may not
/// post to. Nothing here ever force-kills a process — a desk panel
/// that can lose someone's unsaved work in one tap is not a feature.
/// Toggles are serialised through here too, so two taps naming the
/// same program by different tiles can never race each other.
/// </summary>
/// <summary>An opened app as a fresh snapshot found it, and the fixed
/// word for how bringing its window forward ended.</summary>
internal sealed record LaunchedApp(AppPresence? Presence, string Activation);

internal sealed class AppProcesses(AgentLog? log = null, DiagnosticsState? diagnostics = null)
{
    private readonly CachedReading<ProcessSnapshot> _reading =
        new(TimeSpan.FromSeconds(2), ProcessSnapshot.Read);
    private readonly object _toggleGate = new();

    /// <summary>The shared snapshot, or null where the enumeration
    /// failed whole — its own fault, never the state's.</summary>
    public ProcessSnapshot? Current() => _reading.Get();

    /// <summary>A snapshot taken now, whatever was cached.</summary>
    public ProcessSnapshot? Fresh()
    {
        _reading.Invalidate();
        return _reading.Get();
    }

    public void Invalidate() => _reading.Invalidate();

    /// <summary>One toggle at a time, across every kind of app tile.</summary>
    public T Serialized<T>(Func<T> toggle)
    {
        lock (_toggleGate)
        {
            return toggle();
        }
    }

    /// <summary>One launch in the log, fixed words and counts only:
    /// the kind of tile, the route really taken, whether a process
    /// started, and Windows' own error where a start refused. No
    /// label, no path, no process id — a fixed shortcut's kind is
    /// its fixed id, which the protocol already names.</summary>
    public void NoteLaunch(string kind, AppLaunchRoute route, int error, bool started) =>
        log?.Write(started ? AgentLogLevel.Info : AgentLogLevel.Warning, "app-launch",
            $"kind={kind} route={route.ToString().ToLowerInvariant()} "
            + $"state={(started ? "started" : "refused")} error={error} "
            + $"admin={(Elevation.IsAdmin ? "true" : "false")}");

    /// <summary>Asks an app's windows to close and waits, bounded, for
    /// the app to really be gone. <paramref name="running"/> is asked
    /// of a fresh snapshot each time, so the answer is what Windows
    /// says afterwards, never what the tap hoped; a snapshot that
    /// cannot be taken mid-wait proves nothing and the wait goes on to
    /// its bound.</summary>
    public CloseResult Close(
        IReadOnlyList<IntPtr> windows, Func<ProcessSnapshot, bool?> running)
    {
        // The target's integrity while its windows are certainly
        // there: read after the close, as it was, a program that
        // really went answered unknown, and a reused handle could
        // have named somebody else.
        var target = TargetIntegrity(windows);
        if (windows.Count == 0)
        {
            return Done(new CloseResult(GracefulClose.NoWindow), windows, target);
        }

        var posted = false;
        var error = 0;
        foreach (var window in windows)
        {
            if (PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero)) // WM_CLOSE
            {
                posted = true;
            }
            else if (error == 0)
            {
                // The first refusal's own number, read at once: 5 is
                // UIPI's integrity boundary, 1400 a window already
                // gone, and anything else is itself, never dressed as
                // either (see Core's AppCloseRules).
                error = Marshal.GetLastWin32Error();
            }
        }

        if (!posted)
        {
            // A window gone between the snapshot and the tap may be
            // the program gone with it, which is a close, not a
            // refusal; Windows is asked again rather than the tap
            // answered from a stale window.
            return Done(
                error == AppCloseRules.InvalidWindow
                        && Fresh() is { } fresh && running(fresh) == false
                    ? new CloseResult(GracefulClose.Closed)
                    : new CloseResult(GracefulClose.Refused, error),
                windows, target);
        }

        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(3);
        while (true)
        {
            if (Fresh() is { } snapshot && running(snapshot) == false)
            {
                return Done(new CloseResult(GracefulClose.Closed), windows, target);
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                // A refusal beside a posted window keeps its number:
                // some windows asked and the app still there is not
                // the same evidence as every window asked.
                return Done(new CloseResult(GracefulClose.StillRunning, error), windows, target);
            }

            Thread.Sleep(150);
        }
    }

    private static uint? TargetIntegrity(IReadOnlyList<IntPtr> windows)
    {
        foreach (var window in windows)
        {
            if (GetWindowThreadProcessId(window, out var processId) != 0
                && Elevation.IntegrityOf((int)processId) is { } level)
            {
                return level;
            }
        }

        return null;
    }

    /// <summary>One close in the log, fixed words and counts only:
    /// how it ended, Windows' own error where it refused, and both
    /// integrity levels, so a refusal can be told from the wrong
    /// agent mode, a protected program and a stale window without
    /// anyone guessing. No app, no path, no process id, no handle.</summary>
    private CloseResult Done(
        CloseResult result, IReadOnlyList<IntPtr> windows, uint? target)
    {
        var reason = result.Status == GracefulClose.Refused
            ? AppCloseRules.RefusalWord(result.Error, Elevation.IsAdmin)
            : "none";
        // In memory beside the log line, so the copied diagnostics
        // carry the last close even where the log's recent lines no
        // longer do.
        diagnostics?.NoteClose(new AppCloseDiagnostic(
            DateTimeOffset.UtcNow,
            result.Status.ToString().ToLowerInvariant(),
            result.Error, reason, windows.Count,
            AppCloseRules.IntegrityWord(target)));
        log?.Write(AgentLogLevel.Info, "app-close",
            $"state={result.Status.ToString().ToLowerInvariant()} "
            + $"error={result.Error} "
            + $"reason={reason} "
            + $"windows={windows.Count} "
            + $"admin={(Elevation.IsAdmin ? "true" : "false")} "
            + $"agent-integrity={AppCloseRules.IntegrityWord(Elevation.OwnIntegrity)} "
            + $"target-integrity={AppCloseRules.IntegrityWord(target)}");
        return result;
    }

    /// <summary>After a launch, the app's real window waited for,
    /// bounded, and brought to the front — the half every launcher
    /// used to skip, which is why a tile's app flashed in the taskbar
    /// while the person worked in another window. The windows that
    /// were there before the launch are named so a new folder or a
    /// newly uncloaked frame beats an old window, and Core chooses
    /// among the snapshot's presented windows alone, so a cloaked
    /// ghost can never be activated and the close list a second tap
    /// uses is exactly what it was. A window that will not come
    /// forward is asked again a bounded few times as it settles; an
    /// app that shows no window in the wait — a tray program, a slow
    /// cold start, a launcher handing over — is no-window, opened all
    /// the same, and the next state reads its running truth. The log
    /// gets the fixed word alone, never an app, a path or a handle.</summary>
    public LaunchedApp ActivateAfterLaunch(
        IReadOnlyCollection<IntPtr> before,
        Func<ProcessSnapshot, AppPresence?> presence)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        AppPresence? found = null;
        var activation = "no-window";
        var attempts = 0;
        while (true)
        {
            Thread.Sleep(200);
            if (Fresh() is { } snapshot)
            {
                found = presence(snapshot) ?? found;
            }

            var chosen = WindowActivationRules.Select(
                (found?.Candidates ?? [])
                    .Select(candidate => new ActivationCandidate(
                        candidate.Handle.ToInt64(), candidate.TaskbarWindow,
                        before.Contains(candidate.Handle), candidate.ZOrder))
                    .ToList());
            if (chosen is not null)
            {
                attempts++;
                activation = WindowActivator.Activate(new IntPtr(chosen.Handle));
                if (activation is "foreground" or "attached-foreground"
                        or "already-foreground" or "hung-window"
                    || attempts >= 3)
                {
                    break;
                }

                // A window still settling may take the next ask; the
                // snapshot is read again too, so a splash replaced by
                // the real window is not the one asked twice.
                Thread.Sleep(350);
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                // A refusal beside a posted window keeps its number:
                // some windows asked and the app still there is not
                // the same evidence as every window asked.
                break;
            }
        }

        log?.Write(AgentLogLevel.Info, "app-activation", $"state={activation}");
        Invalidate();
        return new LaunchedApp(found, activation);
    }

    /// <summary>What an opened app says, honest where Windows kept
    /// its window in the taskbar: opened is true either way, and a
    /// slow app with no window yet is not accused of refusing.</summary>
    public static string OpenedMessage(string label, string activation) =>
        activation is "refused" or "hung-window"
            ? $"{label} opened, but Windows would not bring it to the front."
            : $"{label} opened.";

    /// <summary>What a refused close says, in the phone's words, for
    /// every kind of app tile: the true reason as far as it can be
    /// known, and that nothing was forced.</summary>
    public static string RefusedMessage(string label, CloseResult close) =>
        close.Status switch
        {
            GracefulClose.NoWindow =>
                $"{label} is running with no window to close — it may be "
                + "in the tray or running in the background. Nothing was force-closed.",
            GracefulClose.Refused => AppCloseRules.RefusalWord(
                    close.Error, Elevation.IsAdmin) switch
            {
                // UIPI, from below: the one refusal the admin agent
                // really answers, and how to reach it said whole,
                // because elevating a second launch while this one
                // serves changes nothing.
                "higher-integrity" =>
                    $"Windows would not let the agent ask {label} to close — "
                    + "it runs at higher integrity than the non-admin agent "
                    + "already serving, and no non-admin agent can close it. "
                    + "Quit the agent at the PC first, then start the Admin "
                    + "agent; starting it while this copy serves changes "
                    + "nothing. Nothing was force-closed.",
                "denied-while-admin" =>
                    $"Windows would not let the agent ask {label} to close, "
                    + "even with the agent running as administrator — the "
                    + "program is protected or above it. Close it at the PC; "
                    + "nothing was force-closed.",
                "window-gone" =>
                    $"{label}'s window changed as the tap landed, so nothing "
                    + "was asked to close. Try again.",
                _ =>
                    $"Windows would not let the agent ask {label} to close "
                    + $"(error {close.Error}). Nothing was force-closed.",
            },
            _ => $"{label} is still running. It may be asking about unsaved "
                + "work on the PC; nothing was force-closed.",
        };

    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}

/// <summary>
/// One reading of the PC's processes and presented windows, with the
/// questions an app tile asks of it. Image paths are resolved lazily
/// and kept here, so asking about twenty programs costs the image
/// reads of the processes whose names could be those programs and no
/// others.
/// </summary>
internal sealed class ProcessSnapshot
{
    private sealed record Window(
        IntPtr Handle, uint ProcessId, WindowFacts Facts,
        IReadOnlyList<uint> ChildProcessIds)
    {
        public string Class => Facts.Class;
    }

    private readonly IReadOnlyList<Window> _windows;
    private readonly Dictionary<uint, string?> _images = [];
    private readonly object _imageGate = new();

    // The processes by name, and each program file's presence as this
    // snapshot already answered it. A state poll asks about every app
    // tile, and the same snapshot serves two seconds of polls: walking
    // every process per app, then the windows again per poll, was work
    // whose answer could not have changed inside one snapshot.
    private readonly Dictionary<string, List<uint>> _byName =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppPresence> _targets =
        new(StringComparer.OrdinalIgnoreCase);

    private ProcessSnapshot(
        IReadOnlyList<(uint Id, string Name)> processes, IReadOnlyList<Window> windows)
    {
        foreach (var (id, name) in processes)
        {
            if (!_byName.TryGetValue(name, out var ids))
            {
                _byName[name] = ids = [];
            }

            ids.Add(id);
        }

        _windows = windows;
    }

    /// <summary>Whether this snapshot saw a process of that name,
    /// for a reading that would otherwise enumerate every process
    /// again to ask (the CPU temperature's monitor check).</summary>
    public bool HasProcess(string name) => _byName.ContainsKey(name);

    public static ProcessSnapshot Read()
    {
        var processes = new List<(uint, string)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    processes.Add(((uint)process.Id, process.ProcessName));
                }
                catch (Exception ex) when (ex is InvalidOperationException
                                               or Win32Exception)
                {
                    // A process that ended mid-list, or will not be named.
                }
            }
        }

        var windows = new List<Window>();
        _ = EnumWindows((window, data) =>
        {
            if (!IsWindowVisible(window)
                || GetWindowThreadProcessId(window, out var processId) == 0)
            {
                return true;
            }

            var className = new StringBuilder(256);
            _ = GetClassName(window, className, className.Capacity);
            var name = className.ToString();
            // The cloak is the whole Settings bug: a suspended app's
            // frame keeps every visible style while the shell presents
            // nothing. A DWM that will not answer proves no cloak, as
            // Microsoft's own check has it, and the extended styles
            // and owner are what the taskbar's rules are made of.
            var cloaked = 0u;
            if (DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */,
                    out var cloak, sizeof(uint)) == 0)
            {
                cloaked = cloak;
            }

            var facts = new WindowFacts(
                Visible: true,
                cloaked,
                unchecked((uint)GetWindowLongPtr(window, -20 /* GWL_EXSTYLE */).ToInt64()),
                GetWindow(window, 4 /* GW_OWNER */) != IntPtr.Zero,
                name);
            if (!WindowEligibility.IsPresented(facts))
            {
                return true;
            }

            // A Store app's window belongs to the frame host, and the
            // app itself is a child inside it. Only a frame is looked
            // inside, and only for which processes are there, so a
            // Calculator or a Settings window can be told from every
            // other frame on the PC without touching any of them.
            var children = new List<uint>();
            if (name == "ApplicationFrameWindow")
            {
                _ = EnumChildWindows(window, (child, childData) =>
                {
                    if (GetWindowThreadProcessId(child, out var childId) != 0
                        && !children.Contains(childId))
                    {
                        children.Add(childId);
                    }

                    return true;
                }, IntPtr.Zero);
            }

            windows.Add(new Window(window, processId, facts, children));
            return true;
        }, IntPtr.Zero);
        return new ProcessSnapshot(processes, windows);
    }

    /// <summary>One program file's presence: a process whose image is
    /// that file, so a same-named program elsewhere does not count.
    /// File Explorer is its folder windows alone, because the shell
    /// process is always there and is never the tile's to close.</summary>
    public AppPresence Target(string target)
    {
        lock (_imageGate)
        {
            if (_targets.TryGetValue(target, out var held))
            {
                return held;
            }
        }

        var explorer = Path.GetFileName(target)
            .Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
        var presence = Presence(
            [Path.GetFileNameWithoutExtension(target)],
            image => image.Equals(target, StringComparison.OrdinalIgnoreCase),
            windowOnly: explorer,
            explorer: explorer);
        lock (_imageGate)
        {
            _targets[target] = presence;
        }

        return presence;
    }

    /// <summary>An app Windows may keep in more than one known place —
    /// a Store package, a system copy and its alias — by the process
    /// names it can have and the fixed rule its image must meet. The
    /// rule is the agent's own; nothing in it arrived from the phone.
    /// <paramref name="windowOnly"/> is for an app whose process may
    /// linger suspended after its window goes, where the window is
    /// the honest running state.</summary>
    public AppPresence Presence(
        IReadOnlyList<string> stems,
        Func<string, bool> imageMatches,
        bool windowOnly = false,
        bool explorer = false)
    {
        var matched = new HashSet<uint>();
        var unreadable = false;
        foreach (var id in stems
                     .SelectMany(stem => _byName.GetValueOrDefault(stem) ?? [])
                     .Distinct())
        {

            if (ImagePath(id) is { } image)
            {
                if (imageMatches(image))
                {
                    matched.Add(id);
                }
            }
            else
            {
                unreadable = true;
            }
        }

        // The shell's own windows never reached the snapshot, and
        // neither did a cloaked ghost. A window-only app — Settings
        // in its ApplicationFrameHost frame, Calculator, Notepad, a
        // folder — is its taskbar windows alone, for the highlight
        // and the tap together, so the two can never mean different
        // windows. An ordinary program's close asks its taskbar
        // windows where it has any, and only falls back to a
        // presented dialog or tool window where it has none, so an
        // unusual main window keeps its graceful close.
        var own = _windows
            .Select((window, zOrder) => (Window: window, ZOrder: zOrder))
            .Where(entry => explorer
                ? entry.Window.Class == "CabinetWClass" && matched.Contains(entry.Window.ProcessId)
                : matched.Contains(entry.Window.ProcessId)
                  || (entry.Window.Class == "ApplicationFrameWindow"
                      && entry.Window.ChildProcessIds.Any(matched.Contains)))
            .ToList();
        var taskbar = own
            .Where(entry => WindowEligibility.IsTaskbarWindow(entry.Window.Facts))
            .ToList();
        var windows = (windowOnly || taskbar.Count > 0 ? taskbar : own)
            .Select(entry => entry.Window.Handle)
            .ToList();
        var running = windowOnly ? windows.Count > 0 : matched.Count > 0;
        // A process of the right name whose image Windows would not
        // give up could be this app, so a no beside it is not a no
        // this will sign. A yes needs no such care.
        return new AppPresence(running ? true : unreadable ? null : false, windows,
            own.Select(entry => new AppWindow(
                entry.Window.Handle,
                WindowEligibility.IsTaskbarWindow(entry.Window.Facts),
                entry.ZOrder)).ToList());
    }

    private string? ImagePath(uint processId)
    {
        lock (_imageGate)
        {
            if (_images.TryGetValue(processId, out var held))
            {
                return held;
            }

            var image = ReadImagePath(processId);
            _images[processId] = image;
            return image;
        }
    }

    private static string? ReadImagePath(uint processId)
    {
        var handle = OpenProcess(0x1000, false, processId); // QUERY_LIMITED_INFORMATION
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var path = new StringBuilder(1024);
            var size = (uint)path.Capacity;
            return QueryFullProcessImageName(handle, 0, path, ref size)
                ? path.ToString()
                : null;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private delegate bool WindowEnumProc(IntPtr window, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(
        IntPtr parent, WindowEnumProc callback, IntPtr data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int maximum);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(
        IntPtr window, uint attribute, out uint value, uint size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(
        uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW",
        CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(
        IntPtr process, uint flags, StringBuilder path, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
