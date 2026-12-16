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
        TileKind.PcApp or TileKind.TaskbarApp => TileLibraryCategory.PcApps,
        TileKind.WindowsControl => TileLibraryCategory.Actions,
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
    Pages = 4,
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

    /// <summary>One page key's selector label: "Control" for the core
    /// page without the room, the full name for everything else, an
    /// extra page's chosen name included.</summary>
    public static string SelectorLabel(PanelLayouts layout, string key) =>
        key == "controls" && !layout.CorePageNames.ContainsKey(key)
            ? "Control"
            : layout.PageName(key);
}

/// <summary>
/// Extra pages, edited: add, rename, delete and reorder among the
/// extras, pure so both the rules and their refusals are tested where
/// no window can run. <see cref="PageRules"/> is the any-page door
/// the editors use; every operation here that cannot happen (a ninth
/// visible page, a blank or overlong name, a page that is not there,
/// the last page, a move past the end) returns the layout it was
/// given rather than half of one.
/// </summary>
public static class ExtraPageRules
{
    public static PanelLayouts Add(PanelLayouts layout, string? name, string? id = null)
    {
        var pageId = id ?? PanelLayoutRules.NewExtraPageId();
        return layout.PageKeys.Count >= PanelLayoutRules.MaxPages
            || layout.ExtraPages.Count >= PanelLayoutRules.MaxExtraPages
            || !PanelLayoutRules.IsExtraPageId(pageId)
            || layout.ExtraPage(pageId) is not null
            || !PanelLayoutRules.TryCleanText(
                name, PanelLayoutRules.MaxPageNameLength, out var clean)
            || clean is null
                ? layout
                : layout with
                {
                    ExtraPages =
                    [
                        .. layout.ExtraPages,
                        new ExtraPanelPage(pageId, clean, new PageLayout([])),
                    ],
                };
    }

    public static PanelLayouts Rename(PanelLayouts layout, string id, string? name) =>
        layout.ExtraPage(id) is null
        || !PanelLayoutRules.TryCleanText(
            name, PanelLayoutRules.MaxPageNameLength, out var clean)
        || clean is null
            ? layout
            : layout with
            {
                ExtraPages = layout.ExtraPages
                    .Select(page => page.Id == id ? page with { Name = clean } : page)
                    .ToList(),
            };

    public static PanelLayouts Delete(PanelLayouts layout, string id) =>
        layout.ExtraPage(id) is null
        || layout.PageKeys.Count <= PanelLayoutRules.MinPages
            ? layout
            : layout with
            {
                ExtraPages = layout.ExtraPages.Where(page => page.Id != id).ToList(),
            };

    /// <summary>One extra page moved one place among the extras, or
    /// the layout unchanged at either end. The core three are never
    /// crossed, because the extras' order is the only order there is
    /// to change.</summary>
    public static PanelLayouts Move(PanelLayouts layout, string id, int delta)
    {
        var pages = layout.ExtraPages.ToList();
        var index = pages.FindIndex(page => page.Id == id);
        var next = index + Math.Sign(delta);
        if (index < 0 || delta == 0 || next < 0 || next >= pages.Count)
        {
            return layout;
        }

        (pages[index], pages[next]) = (pages[next], pages[index]);
        return layout with { ExtraPages = pages };
    }

    /// <summary>The page a panel starts on, the shared contract's
    /// order: the extra page named when it still exists, then the
    /// core start page when it is visible, then the first visible
    /// page. A layout validation would refuse for having no page at
    /// all answers Home rather than throwing in a window.</summary>
    public static string StartPageKey(PanelConfigDocument document)
    {
        var layout = document.Layout;
        if (document.Settings.StartPageId is { } id && layout.ExtraPage(id) is not null)
        {
            return id;
        }

        var core = document.Settings.StartPage.ToLowerInvariant();
        return layout.PageByKey(core) is not null
            ? core
            : layout.PageKeys.Count > 0 ? layout.PageKeys[0] : "home";
    }
}

/// <summary>
/// Any visible page, renamed or deleted — System, Home and Controls
/// included, because someone may want one page only. Deleting a core
/// page clears its tiles and marks its key (the page object remains
/// only for the document shape); deleting an extra removes it. The
/// last visible page, a page already gone and an unusable name all
/// return the layout unchanged, so a window can confirm first and
/// still never produce a panel with nowhere to stand. Undo is the
/// editor's document snapshot, which carries these fields whole.
/// </summary>
public static class PageRules
{
    public static PanelLayouts Rename(PanelLayouts layout, string key, string? name)
    {
        if (layout.PageByKey(key) is null
            || !PanelLayoutRules.TryCleanText(
                name, PanelLayoutRules.MaxPageNameLength, out var clean)
            || clean is null)
        {
            return layout;
        }

        if (!PanelLayoutRules.IsCorePageKey(key))
        {
            return ExtraPageRules.Rename(layout, key, clean);
        }

        var names = new Dictionary<string, string>(
            layout.CorePageNames, StringComparer.Ordinal);
        if (clean == PanelLayoutRules.DefaultCorePageName(key))
        {
            names.Remove(key);
        }
        else
        {
            names[key] = clean;
        }

        return layout with { CorePageNames = names };
    }

    public static PanelLayouts Delete(PanelLayouts layout, string key)
    {
        if (layout.PageByKey(key) is null
            || layout.PageKeys.Count <= PanelLayoutRules.MinPages)
        {
            return layout;
        }

        if (!PanelLayoutRules.IsCorePageKey(key))
        {
            return ExtraPageRules.Delete(layout, key);
        }

        var cleared = key switch
        {
            "system" => layout with { System = new PageLayout([]) },
            "home" => layout with { Home = new PageLayout([]) },
            _ => layout with { Controls = new PageLayout([]) },
        };
        return cleared with
        {
            DeletedCorePages = PanelLayoutRules.CorePageKeys
                .Where(core => core == key || layout.IsDeletedCorePage(core))
                .ToList(),
        };
    }
}

/// <summary>Which tile a canvas click means, in grid cells rather
/// than window units, so selection is tested where no window can
/// run. The whole cell rectangle answers, inset drawing gaps
/// included; edges are half-open, so a click on a shared border
/// belongs to one tile, not both; where tiles somehow overlap the
/// last drawn (the one on top) wins; empty cells and anything
/// outside the grid mean no tile, which deselects.</summary>
public static class EditorSelection
{
    public static PanelTile? TileAt(PageLayout page, double column, double row) =>
        double.IsFinite(column) && double.IsFinite(row)
            ? page.Tiles.LastOrDefault(tile =>
                column >= tile.Rect.Column
                && column < tile.Rect.Column + tile.Rect.Width
                && row >= tile.Rect.Row
                && row < tile.Rect.Row + tile.Rect.Height)
            : null;
}
