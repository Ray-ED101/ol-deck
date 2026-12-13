using System.Diagnostics;
using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Resolves and runs the fixed shortcut actions. Install locations are found
/// on this PC (App Paths registry, then the usual folders); the phone only
/// ever names an action id and supplies no path or arguments.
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
        DeckActions.LockPc or DeckActions.Settings or DeckActions.MuteVolume
            or DeckActions.MediaPrevious or DeckActions.MediaPlayPause or DeckActions.MediaNext => true,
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
            case DeckActions.MediaPrevious:
                Native.PressMediaKey(Native.VkMediaPrevTrack);
                return "Previous track.";
            case DeckActions.MediaPlayPause:
                Native.PressMediaKey(Native.VkMediaPlayPause);
                return "Play/pause.";
            case DeckActions.MediaNext:
                Native.PressMediaKey(Native.VkMediaNextTrack);
                return "Next track.";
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
                    [DeckActions.VsCode] = FindVsCode(),
                    [DeckActions.Premiere] = FindPremiere(),
                    [DeckActions.Files] = Existing(Path.Combine(Windows, "explorer.exe")),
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

    private static string? FindPremiere()
    {
        if (AppPath("Adobe Premiere Pro.exe") is { } registered)
        {
            return registered;
        }

        // Adobe installs into a year-stamped folder, e.g.
        // C:\Program Files\Adobe\Adobe Premiere Pro 2026\Adobe Premiere Pro.exe
        try
        {
            var adobe = Path.Combine(ProgramFiles, "Adobe");
            if (!Directory.Exists(adobe))
            {
                return null;
            }

            return Directory.GetDirectories(adobe, "Adobe Premiere Pro*")
                .OrderByDescending(folder => folder, StringComparer.OrdinalIgnoreCase)
                .Select(folder => Path.Combine(folder, "Adobe Premiere Pro.exe"))
                .FirstOrDefault(File.Exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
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
