namespace RayedDeck.Core;

/// <summary>One fixed action as a tile may name it: the allowlisted id and
/// the words the panel shows for it by default. The titles and subtitles
/// mirror the phone's catalogue, so the PC editor previews the same tile
/// the phone will draw; they are display text only and never reach a
/// launcher.</summary>
public sealed record DeckActionInfo(string Id, string Title, string Subtitle);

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

    /// <summary>Every fixed action a tile can run, in the phone catalogue's
    /// order. The three media keys are not here: they belong to the media
    /// card, and a layout naming one as a tile is not a layout either
    /// editor can make.</summary>
    public static IReadOnlyList<DeckActionInfo> Catalogue { get; } =
    [
        new(Chrome, "Chrome", "Open browser"),
        new(Brave, "Brave", "Open browser"),
        new(Edge, "Edge", "Open browser"),
        new(VsCode, "VS Code", "Start coding"),
        new(Files, "Files", "File Explorer"),
        new(Premiere, "Premiere", "Edit video"),
        new(Photoshop, "Photoshop", "Edit photos"),
        new(Notepad, "Notepad", "Quick notes"),
        new(Calculator, "Calculator", "Do the maths"),
        new(TaskManager, "Task Manager", "Processes on the PC"),
        new(Settings, "Settings", "Windows settings"),
        new(MuteVolume, "Mute", "Toggle PC sound"),
        new(LockPc, "Lock PC", "Secure Windows"),
        new(SleepPc, "Sleep PC", "Put Windows to sleep"),
        new(DisplayOff, "Display Off", "Turn the screens off"),
    ];

    /// <summary>The eight Controls tiles the panel shipped with; also the
    /// layout reset and the settings selection's exact count.</summary>
    public static IReadOnlyList<string> DefaultControlIds { get; } =
        [Chrome, VsCode, Files, Premiere, TaskManager, Settings, MuteVolume, LockPc];

    /// <summary>The four Home shortcuts the panel shipped with.</summary>
    public static IReadOnlyList<string> DefaultHomeShortcutIds { get; } =
        [Chrome, VsCode, Files, LockPc];

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? id) => id is not null && Known.Contains(id);

    /// <summary>The catalogue entry an id names, or null for anything else,
    /// media keys included.</summary>
    public static DeckActionInfo? TileAction(string? id) =>
        Catalogue.FirstOrDefault(action => action.Id == id);

    public static bool IsTileAction(string? id) => TileAction(id) is not null;

    /// <summary>The fixed actions that launch an app, as opposed to a
    /// control of the PC itself. These are the ones a tile lights while
    /// the app runs and closes gracefully on a second tap, where the
    /// app's running state can be read reliably; mute, lock, sleep,
    /// display-off and the media keys have no app to close and keep
    /// doing exactly what they did.</summary>
    public static IReadOnlyList<string> AppIds { get; } =
    [
        Chrome, Brave, Edge, VsCode, Files, Premiere, Photoshop, Notepad,
        Calculator, TaskManager, Settings,
    ];

    public static bool IsApp(string? id) => id is not null && AppIds.Contains(id);

    /// <summary>The three media controls. These go to the media session
    /// rather than the shortcut launcher, because they have to reach the
    /// selected session and no other; after one succeeds the cached media
    /// snapshot describes the moment before the tap, so it is dropped.</summary>
    public static bool IsMediaKey(string? id) =>
        id is MediaPrevious or MediaPlayPause or MediaNext;
}
