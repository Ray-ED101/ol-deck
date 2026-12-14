namespace RayedDeck.Core;

/// <summary>The editor library's sections, in the order they are offered.
/// One section is on screen at a time; the v0.5 library was every tile in
/// one scroll box, which is what these replace.</summary>
public enum TileLibraryCategory
{
    Cards,
    Actions,
    Stats,
    PcApps,
    Commands,
    Notes,
}

public static class TileLibrary
{
    public static IReadOnlyList<TileLibraryCategory> Categories { get; } =
    [
        TileLibraryCategory.Cards, TileLibraryCategory.Actions,
        TileLibraryCategory.Stats, TileLibraryCategory.PcApps,
        TileLibraryCategory.Commands, TileLibraryCategory.Notes,
    ];

    public static string Label(TileLibraryCategory category) => category switch
    {
        TileLibraryCategory.Cards => "Cards",
        TileLibraryCategory.Actions => "Actions",
        TileLibraryCategory.Stats => "Stats",
        TileLibraryCategory.PcApps => "PC apps",
        TileLibraryCategory.Commands => "Commands",
        _ => "Notes",
    };

    /// <summary>Which section a kind is added from. Every built-in card
    /// is Cards, on every page, and each custom kind has its own
    /// section, so no tile is in two places or none.</summary>
    public static TileLibraryCategory CategoryFor(TileKind kind) => kind switch
    {
        TileKind.Action => TileLibraryCategory.Actions,
        TileKind.Stat => TileLibraryCategory.Stats,
        TileKind.PcApp => TileLibraryCategory.PcApps,
        TileKind.Command => TileLibraryCategory.Commands,
        TileKind.Note => TileLibraryCategory.Notes,
        _ => TileLibraryCategory.Cards,
    };
}

/// <summary>Which parts of a window are waiting to be rebuilt.</summary>
[Flags]
public enum UiRebuild
{
    None = 0,
    Library = 1,
    Inspector = 2,
}

/// <summary>
/// Rebuilds asked for while a control is still inside its own event.
///
/// This exists because of a real crash. In v0.5 the accent preset's
/// <c>SelectedIndexChanged</c>, the hex box's <c>Leave</c> and the colour
/// picker's <c>Click</c> all rebuilt the inspector synchronously, and
/// rebuilding disposes every control in it — including the one whose
/// event was still on the stack, with its native dropdown or focus change
/// half finished. The same shape sat under the tile library's double
/// click. Now an event only records what is stale here and the window
/// rebuilds once, after the event has returned, however many times it
/// was asked. Pure, so the coalescing is tested where the window cannot
/// run at all.
/// </summary>
public sealed class DeferredRebuild
{
    private UiRebuild _pending;

    public UiRebuild Pending => _pending;

    /// <summary>Records stale parts. True only when this is the first
    /// request since the last rebuild — the one that needs to schedule
    /// the deferred pass; the rest ride on it.</summary>
    public bool Request(UiRebuild parts)
    {
        var first = _pending == UiRebuild.None && parts != UiRebuild.None;
        _pending |= parts;
        return first;
    }

    /// <summary>The stale parts, cleared. Cleared before the rebuild
    /// runs, so anything a rebuild itself asks for schedules a fresh
    /// pass rather than being swallowed by the one in progress.</summary>
    public UiRebuild Take()
    {
        var pending = _pending;
        _pending = UiRebuild.None;
        return pending;
    }
}

/// <summary>
/// The editor's words for the three pages. The page itself is Controls
/// everywhere there is room for it — the phone preview's header, the
/// reset message, the start-page choice — and its internal name never
/// changes. The PAGE selector's third button is the one place without
/// the room: on the real PC "Controls" wrapped its last letter onto a
/// second line, so that button alone says "Control", at the user's
/// word, and the window keeps it on one line. Pure, so which place says
/// what is tested rather than remembered.
/// </summary>
public static class EditorPages
{
    /// <summary>The page's full name, the internal one's own spelling.</summary>
    public static string Name(PanelPage page) => page.ToString();

    /// <summary>The PAGE selector button's label.</summary>
    public static string SelectorLabel(PanelPage page) =>
        page == PanelPage.Controls ? "Control" : Name(page);
}
