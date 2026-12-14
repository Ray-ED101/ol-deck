namespace RayedDeck.Core;

/// <summary>
/// The complete set of things a paired phone may ask this PC to do.
/// The phone sends only one of these fixed ids; it can never supply a
/// command, path, or arguments. Anything not listed here is rejected.
/// There is deliberately no shutdown or restart, and no WhatsApp: it is a
/// Store app whose presence cannot be detected reliably enough to report
/// honestly.
/// </summary>
public static class DeckActions
{
    public const string Chrome = "chrome";
    public const string Brave = "brave";
    public const string Edge = "edge";
    public const string VsCode = "vscode";
    public const string Files = "files";
    public const string Premiere = "premiere";
    public const string Photoshop = "photoshop";
    public const string Notepad = "notepad";
    public const string Calculator = "calculator";
    public const string TaskManager = "task-manager";
    public const string Settings = "settings";
    public const string MuteVolume = "mute-volume";
    public const string LockPc = "lock-pc";
    public const string SleepPc = "sleep-pc";
    public const string DisplayOff = "display-off";
    public const string MediaPrevious = "media-previous";
    public const string MediaPlayPause = "media-play-pause";
    public const string MediaNext = "media-next";

    /// <summary>All action ids, in the order they are reported in /state:
    /// the controls catalogue first, then the media keys.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Chrome, Brave, Edge, VsCode, Files, Premiere, Photoshop, Notepad,
        Calculator, TaskManager, Settings, MuteVolume, LockPc, SleepPc,
        DisplayOff, MediaPrevious, MediaPlayPause, MediaNext,
    ];

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? id) => id is not null && Known.Contains(id);

    /// <summary>The three media controls. These go to the media session
    /// rather than the shortcut launcher, because they have to reach the
    /// selected session and no other; after one succeeds the cached media
    /// snapshot describes the moment before the tap, so it is dropped.</summary>
    public static bool IsMediaKey(string? id) =>
        id is MediaPrevious or MediaPlayPause or MediaNext;
}
