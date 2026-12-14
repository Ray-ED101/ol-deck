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
/// </summary>
internal sealed class ShortcutLauncher
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private readonly object _gate = new();
    private Dictionary<string, string?> _resolved = [];
    private DateTimeOffset _resolvedAt = DateTimeOffset.MinValue;

    /// <summary>Availability of every action, in protocol order.</summary>
    public IReadOnlyList<ActionState> States() =>
        DeckActions.All.Select(id => new ActionState(id, IsAvailable(id))).ToList();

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

    /// <summary>Runs a known, available action and returns a short message.</summary>
    public string Run(string id)
    {
        switch (id)
        {
            case DeckActions.LockPc:
                if (!Native.LockWorkStation())
                {
                    throw new InvalidOperationException("Windows refused to lock the PC.");
                }

                return "PC locked.";
            case DeckActions.SleepPc:
                if (!Native.TrySleep())
                {
                    throw new InvalidOperationException("Windows refused to sleep the PC.");
                }

                // Only reached on wake, by which time the phone has long
                // since seen the agent go away; see Native.TrySleep.
                return "PC slept.";
            case DeckActions.DisplayOff:
                Native.TurnDisplayOff();
                return "Display off.";
            case DeckActions.Settings:
                Launch("ms-settings:");
                return "Settings opened.";
            case DeckActions.MuteVolume:
                return AudioVolume.ToggleMute() switch
                {
                    true => "Muted.",
                    false => "Unmuted.",
                    null => throw new InvalidOperationException("No audio output device is available."),
                };
            case DeckActions.MediaPrevious or DeckActions.MediaPlayPause or DeckActions.MediaNext:
                // Never run from here: a media control has to reach the
                // selected session, which only the media session knows,
                // and the server routes these to it. A global key pressed
                // from the launcher would land on whichever app Windows
                // fancies.
                throw new InvalidOperationException(
                    "Media controls are run by the media session.");
            default:
                var path = Resolve(id)
                    ?? throw new InvalidOperationException("That app is not installed on this PC.");
                Launch(path);
                return "Opened.";
        }
    }

    private static void Launch(string fileName)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = true,
        });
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
