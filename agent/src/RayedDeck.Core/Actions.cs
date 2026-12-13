namespace RayedDeck.Core;

/// <summary>
/// The complete set of things a paired phone may ask this PC to do.
/// The phone sends only one of these fixed ids; it can never supply a
/// command, path, or arguments. Anything not listed here is rejected.
/// </summary>
public static class DeckActions
{
    public const string Chrome = "chrome";
    public const string VsCode = "vscode";
    public const string Files = "files";
    public const string Premiere = "premiere";
    public const string LockPc = "lock-pc";
    public const string TaskManager = "task-manager";
    public const string Settings = "settings";
    public const string MuteVolume = "mute-volume";
    public const string MediaPrevious = "media-previous";
    public const string MediaPlayPause = "media-play-pause";
    public const string MediaNext = "media-next";

    /// <summary>All action ids, in the order they are reported in /state.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Chrome, VsCode, Files, Premiere, LockPc, TaskManager, Settings,
        MuteVolume, MediaPrevious, MediaPlayPause, MediaNext,
    ];

    private static readonly HashSet<string> Known = new(All, StringComparer.Ordinal);

    public static bool IsKnown(string? id) => id is not null && Known.Contains(id);
}
