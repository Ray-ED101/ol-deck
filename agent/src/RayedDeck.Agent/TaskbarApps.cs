using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How a taskbar toggle ended, for the server's status code.</summary>
internal enum TaskbarToggleStatus
{
    Done,
    Unknown,
    Refused,
}

internal sealed record TaskbarToggleResult(
    TaskbarToggleStatus Status, TaskbarToggleResponse? Response);

/// <summary>
/// The apps pinned to this PC's taskbar, for a taskbar tile already
/// saved. Every app shortcut toggles since v0.7.7, so no library
/// offers these any more; the kind, the state and the endpoints stay
/// so a saved tile keeps working and stays editable, and a layout is
/// never silently dropped or converted.
///
/// The pinned shortcuts are the .lnk files Windows itself keeps in
/// the user's User Pinned\TaskBar folder, resolved here through
/// IShellLink — target, its own pinned arguments and working folder,
/// all of which stay in this process. The phone sees an opaque id
/// derived from the shortcut's name, a label and whether the program
/// is running; a tap names the id and nothing else, so there is
/// nowhere for a path, an argument or a shell to arrive. Only a
/// shortcut whose target is a program file still on the disk is
/// listed: a pinned folder, a script, a Store app's shell shortcut
/// and an uninstalled leftover have no program whose running state
/// could be told honestly, so they are left out rather than listed
/// wrong. The order is the labels', because the taskbar's own order
/// lives in an undocumented registry blob this will not guess at.
///
/// Running is a process whose image is that target, asked through
/// QueryFullProcessImageName so a same-named program elsewhere does
/// not count; File Explorer is its folder windows, since the shell
/// process is always there. Opening starts the target directly,
/// unelevated, with the arguments the person at the PC pinned it
/// with. Closing is graceful only: WM_CLOSE to the program's own
/// visible windows, a bounded wait, and an honest still-running
/// answer when the program asks about unsaved work, lives in the
/// tray, or simply will not go. Nothing here ever force-kills a
/// process — a desk panel that can lose someone's unsaved work in one
/// tap is not a feature. Two pins of the same program share its
/// running state and its windows, because Windows gives no way to
/// tell their processes apart; an elevated program whose image
/// cannot be read may read as not running. The shortcuts are cached
/// for a few seconds and fault-isolated, one unreadable shortcut
/// costing itself alone, and the running state is the shared
/// snapshot's (see <see cref="AppProcesses"/>), never an enumeration
/// of its own.
/// </summary>
internal sealed class TaskbarApps
{
    private readonly AppProcesses processes;

    private sealed record App(
        string Id,
        string Label,
        string Target,
        string Arguments,
        string WorkingDirectory);

    private sealed record Reading(IReadOnlyList<App> Apps);

    private readonly CachedReading<Reading> _reading;

    // Each shortcut as it last resolved, by the file's own stamp and
    // size. The folder is still listed every three seconds, exactly
    // as before; what a listing no longer does is create a shell COM
    // object and resolve every pin again to learn that nothing
    // changed, which was the expensive half of this reading by far.
    // A shortcut edited, replaced or removed is the next listing's,
    // and so is a program that vanished or came back: a listed app's
    // target is checked every reading, and a pin whose target was
    // missing is resolved again the reading it exists.
    private readonly Dictionary<string, Resolved> _resolved =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed record Resolved(
        long StampTicks, long Length, App? App, string? MissingTarget);

    public TaskbarApps(AppProcesses processes)
    {
        this.processes = processes;
        _reading = new CachedReading<Reading>(
            TimeSpan.FromSeconds(3), () => new Reading(Read()));
    }
    private readonly Dictionary<string, byte[]?> _icons = new(StringComparer.Ordinal);
    private readonly object _iconGate = new();

    public IReadOnlyList<TaskbarAppState>? State() => State(processes.Current());

    /// <summary>The same, from the one snapshot a state poll already
    /// took (see ShortcutLauncher.States).</summary>
    public IReadOnlyList<TaskbarAppState>? State(ProcessSnapshot? held) =>
        _reading.Get() is { } reading && held is { } snapshot
            ? reading.Apps
                .Select(app => new TaskbarAppState(
                    app.Id, app.Label, snapshot.Target(app.Target).Running == true))
                .ToList()
            : null;

    /// <summary>One pinned program's own icon, through the same
    /// extractor and caps as a PC app's logo, or null.</summary>
    public byte[]? IconPng(string id)
    {
        if (_reading.Get()?.Apps.FirstOrDefault(app => app.Id == id) is not { } app)
        {
            return null;
        }

        lock (_iconGate)
        {
            if (!_icons.TryGetValue(id, out var png))
            {
                png = CustomAppIconExtractor.Extract(new CustomApp(id, app.Label, app.Target));
                if (png is not null)
                {
                    _icons[id] = png;
                }
            }

            return png;
        }
    }

    public bool Knows(string id) =>
        _reading.Get()?.Apps.Any(app => app.Id == id) == true;

    /// <summary>Open it if it is not running, close it gracefully if it
    /// is. The answer is what a fresh reading says afterwards, never
    /// what the tap hoped.</summary>
    public TaskbarToggleResult Toggle(string id) => processes.Serialized(() =>
    {
        _reading.Invalidate();
        if (_reading.Get()?.Apps.FirstOrDefault(app => app.Id == id) is not { } app)
        {
            return new TaskbarToggleResult(TaskbarToggleStatus.Unknown, null);
        }

        var presence = processes.Fresh()?.Target(app.Target);
        var result = presence?.Running == true ? Close(app, presence) : Open(app, presence);
        _reading.Invalidate();
        processes.Invalidate();
        return result;
    });

    private TaskbarToggleResult Open(App app, AppPresence? before)
    {
        try
        {
            if (Elevation.IsAdmin)
            {
                var launch = Elevation.StartExecutable(
                    app.Target, app.Arguments, app.WorkingDirectory);
                processes.NoteLaunch(
                    "taskbar", launch.Route, launch.Error, launch.ProcessId is not null);
                if (launch.ProcessId is not { } processId)
                {
                    return Refused(app, false,
                        $"{app.Label} could not be opened safely without "
                        + "administrator rights, so it was not opened with them.");
                }

                WindowActivator.AllowForeground(processId);
            }
            else
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = app.Target,
                    // The arguments the shortcut was pinned with, at the
                    // PC; the phone named an id and supplied none of this.
                    Arguments = app.Arguments,
                    UseShellExecute = false,
                    // The default, said out loud: a pin's own minimised
                    // shortcut style is not read, and no tile launch asks
                    // for a hidden or minimised window.
                    WindowStyle = ProcessWindowStyle.Normal,
                    WorkingDirectory = app.WorkingDirectory,
                });
                if (process is null)
                {
                    return Refused(app, false, $"{app.Label} could not be opened.");
                }

                WindowActivator.AllowForeground(process.Id);
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 740)
        {
            return Refused(app, false,
                $"{app.Label} needs administrator rights, so the agent will not "
                + "open it. Open it at the PC instead.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException
                                       or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            return Refused(app, false, $"{app.Label} could not be opened.");
        }

        // Its real window waited for and brought to the front, then
        // the truth from that snapshot: a launcher that hands over
        // and exits may honestly read as not running yet, and the
        // next state corrects it.
        var launched = processes.ActivateAfterLaunch(
            before?.Candidates?.Select(c => c.Handle).ToList() ?? [],
            snapshot => snapshot.Target(app.Target));
        return new TaskbarToggleResult(TaskbarToggleStatus.Done,
            new TaskbarToggleResponse(true, app.Id,
                launched.Presence?.Running == true,
                AppProcesses.OpenedMessage(app.Label, launched.Activation)));
    }

    private TaskbarToggleResult Close(App app, AppPresence presence)
    {
        var close = processes.Close(
            presence.Windows, snapshot => snapshot.Target(app.Target).Running);
        return close.Status == GracefulClose.Closed
            ? new TaskbarToggleResult(TaskbarToggleStatus.Done,
                new TaskbarToggleResponse(true, app.Id, false, $"{app.Label} closed."))
            : Refused(app, true, AppProcesses.RefusedMessage(app.Label, close));
    }

    private static TaskbarToggleResult Refused(App app, bool running, string message) =>
        new(TaskbarToggleStatus.Refused,
            new TaskbarToggleResponse(false, app.Id, running, message));

    // -- the pinned shortcuts ----------------------------------------------

    private IReadOnlyList<App> Read()
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        string[] shortcuts;
        try
        {
            shortcuts = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.lnk")
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var apps = new List<App>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var shortcut in shortcuts)
        {
            seen.Add(shortcut);
            try
            {
                var file = new FileInfo(shortcut);
                var stamp = file.LastWriteTimeUtc.Ticks;
                var length = file.Length;
                if (!_resolved.TryGetValue(shortcut, out var held)
                    || held.StampTicks != stamp || held.Length != length
                    || (held.MissingTarget is { } missing
                        && CustomAppLauncher.IsPresent(missing))
                    || (held.App is { WorkingDirectory.Length: > 0 } known
                        && !Directory.Exists(known.WorkingDirectory)))
                {
                    var (app, missingTarget) = Resolve(shortcut);
                    held = new Resolved(stamp, length, app, missingTarget);
                    _resolved[shortcut] = held;
                }

                if (held.App is { } listed
                    && CustomAppLauncher.IsPresent(listed.Target))
                {
                    apps.Add(listed);
                }
            }
            catch (Exception)
            {
                // One shortcut Windows will not resolve costs itself.
            }
        }

        foreach (var gone in _resolved.Keys.Where(path => !seen.Contains(path)).ToList())
        {
            _resolved.Remove(gone);
        }

        return apps
            .GroupBy(app => app.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(app => app.Label, StringComparer.OrdinalIgnoreCase)
            .Take(DeviceControlRules.MaxTaskbarApps)
            .ToList();
    }

    /// <summary>One pin resolved, or nothing and — where the only
    /// trouble was a program not on the disk — that program's path,
    /// so the reading can notice it coming back without resolving
    /// the shortcut again to ask.</summary>
    private static (App? App, string? MissingTarget) Resolve(string shortcut)
    {
        object? linkObject = null;
        try
        {
            var type = Type.GetTypeFromCLSID(
                new Guid("00021401-0000-0000-C000-000000000046")); // ShellLink
            if (type is null || Activator.CreateInstance(type) is not { } created)
            {
                return (null, null);
            }

            linkObject = created;
            var file = (IPersistFile)linkObject;
            if (file.Load(shortcut, 0) != 0)
            {
                return (null, null);
            }

            var link = (IShellLinkW)linkObject;
            var target = new StringBuilder(1024);
            var arguments = new StringBuilder(1024);
            var working = new StringBuilder(1024);
            if (link.GetPath(target, target.Capacity, IntPtr.Zero, 0) != 0)
            {
                return (null, null);
            }

            _ = link.GetArguments(arguments, arguments.Capacity);
            _ = link.GetWorkingDirectory(working, working.Capacity);
            var path = Environment.ExpandEnvironmentVariables(target.ToString().Trim());
            var args = arguments.ToString().Trim();
            var name = Path.GetFileNameWithoutExtension(shortcut);
            if (!CustomAppLauncher.IsPresent(path))
            {
                return (null, path.Length > 0 ? path : null);
            }

            if (Validation.CleanDisplayName(name, PanelLayoutRules.MaxTaskbarLabelLength)
                    is not { } label
                // Explorer carrying arguments is a Store app or a
                // folder wearing a program's clothes; its running
                // state could only be a lie.
                || (Path.GetFileName(path).Equals("explorer.exe",
                        StringComparison.OrdinalIgnoreCase) && args.Length > 0))
            {
                return (null, null);
            }

            var directory = Environment.ExpandEnvironmentVariables(working.ToString().Trim());
            return (new App(
                OpaqueIds.For("taskbar", Path.GetFileName(shortcut).ToLowerInvariant()),
                label,
                path,
                args,
                Directory.Exists(directory)
                    ? directory
                    : Path.GetDirectoryName(path) ?? string.Empty), null);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            return (null, null);
        }
        finally
        {
            AudioVolume.Release(linkObject);
        }
    }
}

[ComImport]
[Guid("000214F9-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellLinkW
{
    [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int maximum, IntPtr findData, uint flags);
    [PreserveSig] int GetIdList(out IntPtr idList);
    [PreserveSig] int SetIdList(IntPtr idList);
    [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maximum);
    [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
    [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory, int maximum);
    [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);
    [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int maximum);
    [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    [PreserveSig] int GetHotkey(out short hotkey);
    [PreserveSig] int SetHotkey(short hotkey);
    [PreserveSig] int GetShowCmd(out int command);
    [PreserveSig] int SetShowCmd(int command);
    [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int maximum, out int index);
    [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
    [PreserveSig] int Resolve(IntPtr window, uint flags);
    [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
}

[ComImport]
[Guid("0000010B-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPersistFile
{
    [PreserveSig] int GetClassId(out Guid classId);
    [PreserveSig] int IsDirty();
    [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode);
    [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string? path, [MarshalAs(UnmanagedType.Bool)] bool remember);
    [PreserveSig] int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string? path);
    [PreserveSig] int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string path);
}
