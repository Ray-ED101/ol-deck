using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using RayedDeck.Core;
using Windows.Management.Deployment;

namespace RayedDeck.Agent;

/// <summary>
/// Resolves and runs the fixed shortcut actions. Install locations are found
/// on this PC (App Paths registry, then the usual folders, and the package
/// list for the one Store app); the phone only ever names an action id and
/// supplies no path or arguments. Availability is what was actually found
/// here, re-checked every minute, never an assumption that a PC must have
/// an app because Windows usually ships it.
///
/// An app action toggles now, through the shared snapshot and graceful
/// close every app tile uses (see <see cref="AppProcesses"/>). The
/// ordinary programs are their resolved executable's process. The
/// special cases are said as they are: Files is File Explorer's
/// folder windows alone, never the shell; Settings, Calculator and
/// Notepad are their window, because a Store or system app's process
/// may linger suspended after the window goes and a lingering process
/// is not an open app; Task Manager is its process, tray included,
/// and a close Windows will not take from an unelevated agent is an
/// honest refusal. Where a running state cannot be read reliably —
/// the app is not here, its program is not where Windows keeps it, a
/// process of its name will not give up its image — it is null, the
/// tile stays unlit, and a tap still opens the app.
/// </summary>
internal sealed class ShortcutLauncher(AppProcesses processes)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private readonly object _gate = new();
    private Dictionary<string, string?> _resolved = [];
    private DateTimeOffset _resolvedAt = DateTimeOffset.MinValue;

    /// <summary>Availability of every action, in protocol order, with
    /// an app's real running state from the one shared snapshot. A
    /// snapshot that could not be taken costs the running states
    /// alone, said as null; availability is still what this PC has.</summary>
    public IReadOnlyList<ActionState> States() => States(processes.Current());

    /// <summary>The same, from the one snapshot a state poll already
    /// took: the poll's sections can run past the snapshot's two
    /// seconds between here and the taskbar, and asking the cache
    /// again then enumerated every process and window a second or
    /// third time inside one poll.</summary>
    public IReadOnlyList<ActionState> States(ProcessSnapshot? snapshot)
    {
        return DeckActions.All.Select(id => new ActionState(
            id, IsAvailable(id),
            snapshot is not null && DeckActions.IsApp(id)
                ? Presence(id, snapshot)?.Running
                : null)).ToList();
    }

    public bool IsAvailable(string id) => id switch
    {
        // Windows itself, not an install: the lock, the settings scheme,
        // the mute toggle (which still refuses honestly with no output
        // device), the display broadcast and the media controls, which
        // the media session runs and may still refuse for the selected
        // app's own reasons.
        DeckActions.LockPc or DeckActions.Settings or DeckActions.MuteVolume
            or DeckActions.DisplayOff
            or DeckActions.MediaPrevious or DeckActions.MediaPlayPause or DeckActions.MediaNext => true,
        // Not every PC offers sleep, so Windows is asked.
        DeckActions.SleepPc => Native.SuspendAllowed(),
        _ => Resolve(id) is not null,
    };

    /// <summary>Runs a known, available action. A control of the PC
    /// does exactly what it did, with no running state beside it; an
    /// app opens, or closes gracefully where it is really running,
    /// and the answer carries its state read back. A refused close is
    /// the response itself, still running said plainly, as a refused
    /// media control is.</summary>
    public ActionResponse Run(string id)
    {
        if (DeckActions.IsApp(id))
        {
            return processes.Serialized(() => ToggleApp(id));
        }

        var message = id switch
        {
            DeckActions.LockPc => Native.LockWorkStation()
                ? "PC locked."
                : throw new InvalidOperationException("Windows refused to lock the PC."),
            // Only reached on wake, by which time the phone has long
            // since seen the agent go away; see Native.TrySleep.
            DeckActions.SleepPc => Native.TrySleep()
                ? "PC slept."
                : throw new InvalidOperationException("Windows refused to sleep the PC."),
            DeckActions.DisplayOff => DisplayOff(),
            DeckActions.MuteVolume => AudioVolume.ToggleMute() switch
            {
                true => "Muted.",
                false => "Unmuted.",
                null => throw new InvalidOperationException(
                    "No audio output device is available."),
            },
            // Never run from here: a media control has to reach the
            // selected session, which only the media session knows,
            // and the server routes these to it. A global key pressed
            // from the launcher would land on whichever app Windows
            // fancies.
            _ => throw new InvalidOperationException(
                "Media controls are run by the media session."),
        };
        return new ActionResponse(true, message);

        static string DisplayOff()
        {
            Native.TurnDisplayOff();
            return "Display off.";
        }
    }

    private ActionResponse ToggleApp(string id)
    {
        var label = DeckActions.TileAction(id)?.Title ?? "That app";
        var presence = processes.Fresh() is { } snapshot ? Presence(id, snapshot) : null;
        if (presence?.Running == true)
        {
            var close = processes.Close(presence.Windows,
                fresh => Presence(id, fresh)?.Running);
            processes.Invalidate();
            return close.Status == GracefulClose.Closed
                ? new ActionResponse(true, $"{label} closed.", false)
                : new ActionResponse(
                    false, AppProcesses.RefusedMessage(label, close), true);
        }

        // Not running, or not reliably readable: either way a tap
        // opens the app, which is what the tile always did. Settings
        // is the scheme Windows ships; the rest are what was resolved
        // on this PC, Calculator's own scheme included.
        var before = presence?.Candidates?.Select(c => c.Handle).ToList() ?? [];
        Launch(id, id == DeckActions.Settings
            ? "ms-settings:"
            : Resolve(id)
              ?? throw new InvalidOperationException("That app is not installed on this PC."));
        // Its real window waited for and brought to the front, a
        // Store frame and an Explorer folder included, then its state
        // as that same snapshot read it; a slow cold start may show
        // no window in the bounded wait, and the next state corrects
        // the running truth either way.
        var launched = processes.ActivateAfterLaunch(
            before, fresh => Presence(id, fresh));
        return new ActionResponse(true,
            AppProcesses.OpenedMessage(label, launched.Activation),
            launched.Presence?.Running);
    }

    /// <summary>One fixed app as a snapshot finds it, or null where
    /// the app is not here to be found. The image rules are fixed and
    /// agent-side: a resolved executable exactly, or the places
    /// Windows itself keeps a system or Store app, so a same-named
    /// program of somebody else's never speaks for it.</summary>
    private AppPresence? Presence(string id, ProcessSnapshot snapshot)
    {
        switch (id)
        {
            case DeckActions.Settings:
                // The scheme always opens something, but the running
                // state is only claimed where the Settings program is
                // where Windows keeps it, and only its window counts.
                return Existing(Path.Combine(
                        Windows, "ImmersiveControlPanel", "SystemSettings.exe")) is { } settings
                    ? snapshot.Presence(["SystemSettings"],
                        image => image.Equals(settings, StringComparison.OrdinalIgnoreCase),
                        windowOnly: true)
                    : null;
            case DeckActions.Calculator:
                return Resolve(id) is null
                    ? null
                    : snapshot.Presence(["CalculatorApp", "Calculator"],
                        image => InPackage(image, "Microsoft.WindowsCalculator_")
                            && (Path.GetFileName(image).Equals(
                                    "CalculatorApp.exe", StringComparison.OrdinalIgnoreCase)
                                || Path.GetFileName(image).Equals(
                                    "Calculator.exe", StringComparison.OrdinalIgnoreCase)),
                        windowOnly: true);
            case DeckActions.Notepad:
                // One tile, three Notepads: the classic system copy,
                // the Store package the system copy or the per-user
                // alias may be routed to, and the resolved file where
                // it is a real one. The alias itself is never a running
                // process's image, so it proves nothing either way.
                return Resolve(id) is not { } notepad
                    ? null
                    : snapshot.Presence(["notepad"],
                        image => image.Equals(notepad, StringComparison.OrdinalIgnoreCase)
                            || image.Equals(Path.Combine(Windows, "System32", "notepad.exe"),
                                StringComparison.OrdinalIgnoreCase)
                            || image.Equals(Path.Combine(Windows, "notepad.exe"),
                                StringComparison.OrdinalIgnoreCase)
                            || (InPackage(image, "Microsoft.WindowsNotepad_")
                                && Path.GetFileName(image).Equals(
                                    "Notepad.exe", StringComparison.OrdinalIgnoreCase)),
                        windowOnly: true);
            default:
                return Resolve(id) is { } target ? snapshot.Target(target) : null;
        }
    }

    /// <summary>Whether an image is inside one named Store package's
    /// folder. The package folder carries its version and publisher
    /// after the name, which is why this is a prefix and not a path;
    /// the folder itself is still Windows' own.</summary>
    private static bool InPackage(string image, string package) =>
        image.Contains($@"\WindowsApps\{package}", StringComparison.OrdinalIgnoreCase);

    private void Launch(string id, string fileName)
    {
        var route = AgentModeRules.FixedShortcutRoute(
            Elevation.IsAdmin, id,
            File.Exists(fileName)
                && fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        if (route == AppLaunchRoute.Elevated)
        {
            LaunchTaskManager(fileName);
            return;
        }

        if (route == AppLaunchRoute.DeElevated)
        {
            // A real program from the admin agent, with the person's
            // own token: Explorer above all must never be elevated.
            // A scheme below is the shell's to route in either mode.
            var launch = Elevation.StartExecutable(fileName, string.Empty,
                Path.GetDirectoryName(fileName) ?? string.Empty);
            processes.NoteLaunch(
                id, launch.Route, launch.Error, launch.ProcessId is not null);
            if (launch.ProcessId is not { } processId)
            {
                throw new InvalidOperationException(
                    "That app could not be opened safely without administrator "
                    + "rights, so it was not opened with them.");
            }

            WindowActivator.AllowForeground(processId);
            return;
        }

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = true,
            // Said out loud, though it is the default: no launcher
            // here ever asks for a hidden or minimised window. The
            // taskbar flash was the foreground lock, not a style.
            WindowStyle = ProcessWindowStyle.Normal,
        });
        // A scheme the shell routed may hand back no process at all;
        // where there is one, it gets whatever foreground rights the
        // agent really holds, for itself alone.
        if (process is not null)
        {
            WindowActivator.AllowForeground(process.Id);
        }
    }

    /// <summary>The fixed Task Manager from the admin agent, with the
    /// agent's own rights: Windows auto-elevates this exact program
    /// to high integrity from either mode, so this lends it nothing
    /// it would not have taken, and it is what lets the same agent
    /// bring its window forward and ask it gracefully to close. The
    /// exact System32 file is proved again here, the fixed id named
    /// it, and no argument exists to supply; anything else refuses
    /// rather than starting elevated.</summary>
    private void LaunchTaskManager(string fileName)
    {
        var taskManager = Path.Combine(Windows, "System32", "Taskmgr.exe");
        if (!fileName.Equals(taskManager, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(taskManager))
        {
            processes.NoteLaunch(
                DeckActions.TaskManager, AppLaunchRoute.Refuse, 0, started: false);
            throw new InvalidOperationException(
                "Task Manager is not where Windows keeps it, so it was not opened.");
        }

        int? processId;
        try
        {
            processId = Elevation.StartWithOwnRights(
                taskManager, string.Empty, Path.GetDirectoryName(taskManager) ?? string.Empty);
        }
        catch (Win32Exception ex)
        {
            processes.NoteLaunch(DeckActions.TaskManager, AppLaunchRoute.Elevated,
                ex.NativeErrorCode, started: false);
            throw new InvalidOperationException(
                $"Windows would not open Task Manager (error {ex.NativeErrorCode}).");
        }

        processes.NoteLaunch(DeckActions.TaskManager, AppLaunchRoute.Elevated, 0,
            processId is not null);
        if (processId is not { } started)
        {
            throw new InvalidOperationException("Windows would not open Task Manager.");
        }

        WindowActivator.AllowForeground(started);
    }

    private string? Resolve(string id)
    {
        lock (_gate)
        {
            if (DateTimeOffset.UtcNow - _resolvedAt >= CacheFor)
            {
                _resolved = new Dictionary<string, string?>
                {
                    [DeckActions.Chrome] = FindChrome(),
                    [DeckActions.Brave] = FindBrave(),
                    [DeckActions.Edge] = FindEdge(),
                    [DeckActions.VsCode] = FindVsCode(),
                    [DeckActions.Files] = Existing(Path.Combine(Windows, "explorer.exe")),
                    [DeckActions.Premiere] = FindAdobe("Adobe Premiere Pro", "Adobe Premiere Pro.exe"),
                    [DeckActions.Photoshop] = FindAdobe("Adobe Photoshop", "Photoshop.exe"),
                    [DeckActions.Notepad] = FindNotepad(),
                    [DeckActions.Calculator] = FindCalculator(),
                    [DeckActions.TaskManager] = Existing(Path.Combine(Windows, "System32", "Taskmgr.exe")),
                };
                _resolvedAt = DateTimeOffset.UtcNow;
            }

            return _resolved.GetValueOrDefault(id);
        }
    }

    private static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static string ProgramFilesX86 => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string? FindChrome() =>
        AppPath("chrome.exe") ?? FirstExisting(
            Path.Combine(ProgramFiles, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(ProgramFilesX86, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(LocalAppData, "Google", "Chrome", "Application", "chrome.exe"));

    private static string? FindVsCode() =>
        AppPath("Code.exe") ?? FirstExisting(
            Path.Combine(LocalAppData, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(ProgramFiles, "Microsoft VS Code", "Code.exe"),
            Path.Combine(ProgramFilesX86, "Microsoft VS Code", "Code.exe"));

    private static string? FindBrave() =>
        AppPath("brave.exe") ?? FirstExisting(
            Path.Combine(ProgramFiles, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
            Path.Combine(ProgramFilesX86, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
            Path.Combine(LocalAppData, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"));

    private static string? FindEdge() =>
        // The stable folders only, no App Path: every Edge channel's
        // executable is called msedge.exe, so a registered path could be
        // Beta or Dev passed off as Edge. Stable installs under Program
        // Files (x86) even on 64-bit Windows; the other folder is checked
        // too.
        FirstExisting(
            Path.Combine(ProgramFilesX86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(ProgramFiles, "Microsoft", "Edge", "Application", "msedge.exe"));

    /// <summary>Notepad as this PC has it. The system executable comes
    /// first: on Windows 11 launching it is routed to the Store Notepad
    /// or the classic one according to the user's own app-execution-alias
    /// setting, which is their choice to make, not the agent's. The
    /// per-user alias is the fallback for a PC with no system copy.</summary>
    private static string? FindNotepad() =>
        FirstExisting(
            Path.Combine(Windows, "System32", "notepad.exe"),
            Path.Combine(Windows, "notepad.exe"),
            Path.Combine(LocalAppData, "Microsoft", "WindowsApps", "notepad.exe"));

    /// <summary>
    /// Calculator, the catalogue's one Store app. It has no executable to
    /// look for — System32's calc.exe is a stub that exists whether or
    /// not the app does, so finding it would prove nothing — but the
    /// package list can be asked directly: the exact package family,
    /// installed for this user, as a real app package rather than a
    /// framework, resource or bundle leftover. Only then is its
    /// registered ms-calculator: scheme offered, so the panel never shows
    /// a Calculator that opens "you'll need a new app" instead. Any
    /// failure to ask is unavailable, not a guess.
    /// </summary>
    private static string? FindCalculator()
    {
        try
        {
            var packages = new PackageManager().FindPackagesForUser(
                string.Empty, "Microsoft.WindowsCalculator_8wekyb3d8bbwe");
            return packages.Any(package =>
                    !package.IsFramework && !package.IsResourcePackage && !package.IsBundle)
                ? "ms-calculator:"
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>An Adobe app: its registered App Path, or the newest
    /// year-stamped folder Adobe installs into, e.g.
    /// C:\Program Files\Adobe\Adobe Photoshop 2026\Photoshop.exe.
    /// Newest by folder name, so a beta folder never outranks a release
    /// year, and an empty leftover folder is skipped for one that still
    /// holds the executable.</summary>
    private static string? FindAdobe(string folderPrefix, string executable)
    {
        if (AppPath(executable) is { } registered)
        {
            return registered;
        }

        foreach (var root in new[] { ProgramFiles, ProgramFilesX86 })
        {
            try
            {
                var adobe = Path.Combine(root, "Adobe");
                if (!Directory.Exists(adobe))
                {
                    continue;
                }

                var found = Directory.GetDirectories(adobe, folderPrefix + "*")
                    .OrderByDescending(folder => folder, StringComparer.OrdinalIgnoreCase)
                    .Select(folder => Path.Combine(folder, executable))
                    .FirstOrDefault(File.Exists);
                if (found is not null)
                {
                    return found;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // This root is unreadable; the other may not be.
            }
        }

        return null;
    }

    /// <summary>The executable an installer registered under App Paths, if any.</summary>
    private static string? AppPath(string executable)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(
                    $@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{executable}");
                if (key?.GetValue(null) is string path && Existing(path.Trim('"')) is { } found)
                {
                    return found;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException
                                           or UnauthorizedAccessException)
            {
                // Registry not readable for this hive; fall through to paths.
            }
        }

        return null;
    }

    private static string? FirstExisting(params string[] paths) => paths.FirstOrDefault(File.Exists);

    private static string? Existing(string path) => File.Exists(path) ? path : null;
}
