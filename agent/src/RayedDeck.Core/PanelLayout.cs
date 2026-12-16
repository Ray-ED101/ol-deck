namespace RayedDeck.Core;

/// <summary>
/// The panel layout on the PC side: the same pure data and the same rules
/// as the phone's <c>util/PanelLayout.kt</c>, mirrored rather than
/// approximated, so the PC editor can never build a page the phone would
/// refuse and the agent can check a synced layout before storing it.
///
/// Every page is a 48 by 24 grid. Tiles are instances with a stable id, a
/// kind, a small validated config and a rectangle. Nothing here knows
/// about WinForms, pixels or storage, so every collision rule is unit
/// tested without a window, exactly as on the phone.
///
/// Two deliberate differences from the phone, both stricter. The phone
/// reads its own private storage, so it drops a malformed logo id or an
/// unknown icon name and keeps the page; the agent reads a network
/// boundary, so a document carrying either is refused whole (see
/// <see cref="PanelConfigCodec"/>). And text the phone cleans by dropping
/// control characters is refused here when it still contains any, because
/// a phone that wrote it through its own rules never sends them.
/// </summary>
public enum PanelPage
{
    System,
    Home,
    Controls,
}

/// <summary>One rectangle on the grid, in cells.</summary>
public readonly record struct GridRect(int Column, int Row, int Width, int Height)
{
    public int Right => Column + Width;

    public int Bottom => Row + Height;

    /// <summary>Edge contact is not overlap; tiled cards share every seam.</summary>
    public bool Overlaps(GridRect other) =>
        Column < other.Right && Right > other.Column
        && Row < other.Bottom && Bottom > other.Row;

    public bool InsideGrid =>
        Column >= 0 && Row >= 0 && Width > 0 && Height > 0
        && Right <= PanelLayoutRules.Columns && Bottom <= PanelLayoutRules.Rows;
}

/// <summary>The smallest and largest a kind of tile may be, in cells.</summary>
public readonly record struct TileLimits(int MinWidth, int MinHeight, int MaxWidth, int MaxHeight)
{
    public bool Allows(GridRect rect) =>
        rect.Width >= MinWidth && rect.Width <= MaxWidth
        && rect.Height >= MinHeight && rect.Height <= MaxHeight;
}

public enum TileKind
{
    Clock,
    Cpu,
    Memory,
    Network,
    Media,
    Shortcuts,
    Volume,
    CpuHistory,
    SystemMemory,
    Storage,
    SystemNetwork,
    Processes,
    Gpu,
    AppVolume,
    Action,
    Stat,
    Note,
    PcApp,
    Command,
    Brightness,
    TaskbarApp,
    WindowsControl,
    BrightnessMixer,
}

/// <summary>Which way a slider tile's sliders run (v0.7.8). Only the
/// four slider tiles may carry one; absence keeps each kind's shipped
/// direction, so an old layout is unchanged. A media card's seek bar
/// is part of that card, not a slider tile, and never carries this.</summary>
public enum SliderOrientation
{
    Horizontal,
    Vertical,
}

/// <summary>What a stat tile may show. Every one is a number the panel
/// really has.</summary>
public enum StatMetric
{
    Cpu,
    Gpu,
    Memory,
    Network,
    Ping,
    Battery,
    Uptime,
    Drive,
}

public enum StatStyle
{
    Number,
    Meter,
    Graph,
}

/// <summary>
/// A tile's configuration, one flat shape so the synced document stays one
/// codec. Only the fields its kind uses are set, and
/// <see cref="PanelLayoutRules.ValidTile"/> is the boundary that says so:
/// a layout from another version, or a hand-made one, can never put a
/// chord, a path or an unknown action on screen.
///
/// <see cref="AppId"/> is an opaque id this PC issued and
/// <see cref="AppLabel"/> the label chosen here. <see cref="LogoId"/> names
/// a custom tile icon picked on either side; the picture syncs through
/// the per-device tile-icon store by this opaque id alone. <see cref="TitleOverride"/> and
/// <see cref="SubtitleOverride"/> replace a tile's default words when set;
/// <see cref="ShortcutLabels"/> does the same for the Shortcuts card's four
/// buttons, parallel to <see cref="ShortcutIds"/>, blank meaning default.
/// </summary>
/// <summary>One tile element moved or resized from its default. X and
/// Y are permille of the tile's own width and height, so the same
/// offset means the same relative move on the phone and in either PC
/// preview, whatever size the tile is drawn at. ScaleX and ScaleY are
/// permille of the element's own default size (1000 is the default),
/// a real visual scale about its top-left corner on both sides; text
/// scaled unevenly distorts, which is the user's choice to make.
///
/// <see cref="WidthCellsCenti"/> and <see cref="HeightCellsCenti"/>
/// (v0.7.8) are an absolute outer size instead: hundredths of a cell
/// of the same 48 by 24 page grid, both or neither, so the same typed
/// size in two different tiles is the same visual size. When present
/// the phone scales the element's natural size to exactly that box
/// (live content whose natural size changes is scaled to keep it, so
/// glyphs may distort, and neighbours never reflow); when absent the
/// legacy permille scales are honoured exactly as before. Any resize
/// in v0.7.8 writes the absolute pair and resets the scales, and
/// resetting an element removes the whole offset.</summary>
public sealed record ElementOffset(
    string Id, int X, int Y, int ScaleX = 1000, int ScaleY = 1000,
    int? WidthCellsCenti = null, int? HeightCellsCenti = null);

public sealed record TileConfig
{
    public string? ActionId { get; init; }

    public string? Label { get; init; }

    /// <summary>A drawn-icon name, or null for the action's own drawing.</summary>
    public string? Icon { get; init; }

    public string? LogoId { get; init; }

    public StatMetric? Stat { get; init; }

    public StatStyle? Style { get; init; }

    /// <summary>The drive name the PC reported, for a drive stat.</summary>
    public string? Drive { get; init; }

    public string? Note { get; init; }

    public string? AppId { get; init; }

    public string? AppLabel { get; init; }

    /// <summary>A command tile's opaque id: a built-in Windows shortcut
    /// or a hotkey made at the PC (see <see cref="CommandRules"/>). The
    /// chord itself never syncs; the label and its words do, so the tile
    /// reads properly even before the phone asks the agent.</summary>
    public string? CommandId { get; init; }

    public string? CommandLabel { get; init; }

    /// <summary>The shortcut in words, "Win+Shift+S", when known.</summary>
    public string? CommandDetail { get; init; }

    /// <summary>A brightness card's display, by the opaque id the state
    /// issued for it, and the name it had when chosen. Both null is the
    /// first controllable display, which is what a fresh card means.</summary>
    public string? DisplayId { get; init; }

    public string? DisplayLabel { get; init; }

    /// <summary>A taskbar tile's pinned app, by opaque id alone; the
    /// shortcut and its target never sync. The label is the pinned
    /// app's name when chosen, so the tile reads properly even while
    /// the PC is away.</summary>
    public string? TaskbarId { get; init; }

    public string? TaskbarLabel { get; init; }

    /// <summary>A Windows control tile's fixed control id, one of
    /// <see cref="WindowsControls"/> and nothing else.</summary>
    public string? ControlId { get; init; }

    /// <summary>The Shortcuts card's four fixed actions, in the user's order.</summary>
    public IReadOnlyList<string> ShortcutIds { get; init; } = [];

    public string? TitleOverride { get; init; }

    public string? SubtitleOverride { get; init; }

    public IReadOnlyList<string> ShortcutLabels { get; init; } = [];

    /// <summary>This tile's own colours, "#RRGGBB", each null to keep
    /// the deck theme's. An invalid colour is dropped to the deck theme
    /// in validation, never a reason to refuse a page.</summary>
    public string? ThemeAccent { get; init; }

    public string? ThemeBackground { get; init; }

    public string? ThemeText { get; init; }

    /// <summary>Whether external icons on this tile wear the accent
    /// duotone (the default) or their original colours.</summary>
    public bool IconThemed { get; init; } = true;

    /// <summary>The Shortcuts card's per-button custom icon ids,
    /// parallel to <see cref="ShortcutIds"/>; blank means no custom
    /// icon for that place. Tile icons sync by these opaque ids alone.</summary>
    public IReadOnlyList<string> ShortcutLogoIds { get; init; } = [];

    /// <summary>A slider tile's direction, or null for its shipped
    /// one. Valid only for Volume, App volume, Brightness and the
    /// Brightness mixer; any other kind carrying one is refused.</summary>
    public SliderOrientation? SliderOrientation { get; init; }

    /// <summary>Elements the user moved inside this tile, canonicalised
    /// by <see cref="PanelLayoutRules.CanonicalOffsets"/>.</summary>
    public IReadOnlyList<ElementOffset> ElementOffsets { get; init; } = [];
}

public sealed record PanelTile(string Id, TileKind Kind, GridRect Rect, TileConfig Config)
{
    public PanelTile(string id, TileKind kind, GridRect rect)
        : this(id, kind, rect, new TileConfig())
    {
    }
}

public sealed record PageLayout(IReadOnlyList<PanelTile> Tiles)
{
    public PanelTile? Tile(string id) => Tiles.FirstOrDefault(tile => tile.Id == id);
}

/// <summary>One page beyond the shipped three: a stable id
/// ("page-" and 8 to 24 lowercase letters or digits), the user's name
/// for it, and its tiles. Extra pages keep their array order after
/// whichever of System, Home and Controls remain; any page can be
/// renamed or deleted down to one visible page, and an extra page is
/// also reordered among the extras in either editor.</summary>
public sealed record ExtraPanelPage(string Id, string Name, PageLayout Layout);

public sealed record PanelLayouts(PageLayout System, PageLayout Home, PageLayout Controls)
{
    /// <summary>The extra pages, in the order the panel swipes through
    /// them after the visible core pages. Empty is the shipped panel,
    /// and the wire omits the field then.</summary>
    public IReadOnlyList<ExtraPanelPage> ExtraPages { get; init; } = [];

    /// <summary>Core pages the user deleted, by wire key. Their page
    /// objects stay in the document only so an old-shaped document
    /// remains readable; validation clears their tiles and no editor,
    /// render request or panel ever shows them. Absent on the wire is
    /// the shipped three.</summary>
    public IReadOnlyList<string> DeletedCorePages { get; init; } = [];

    /// <summary>Chosen names for core pages, by wire key. A missing
    /// key is that page's shipped name.</summary>
    public IReadOnlyDictionary<string, string> CorePageNames { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public PageLayout Page(PanelPage page) => page switch
    {
        PanelPage.System => System,
        PanelPage.Home => Home,
        _ => Controls,
    };

    public PanelLayouts WithPage(PanelPage page, PageLayout layout) => page switch
    {
        PanelPage.System => this with { System = layout },
        PanelPage.Home => this with { Home = layout },
        _ => this with { Controls = layout },
    };

    /// <summary>Every visible page's key in panel order: undeleted
    /// core pages by their wire names, then the extras by id. One key
    /// space for the editors, the render request and the start page,
    /// so a page is named the same way everywhere.</summary>
    public IReadOnlyList<string> PageKeys =>
        [
            .. PanelLayoutRules.CorePageKeys.Where(key => !IsDeletedCorePage(key)),
            .. ExtraPages.Select(page => page.Id),
        ];

    public bool IsDeletedCorePage(string? key) =>
        key is not null && DeletedCorePages.Contains(key, StringComparer.Ordinal);

    public ExtraPanelPage? ExtraPage(string? key) =>
        ExtraPages.FirstOrDefault(page => page.Id == key);

    /// <summary>One visible page by key, or null when the key names
    /// no page this layout shows — a deleted core or extra page,
    /// most often.</summary>
    public PageLayout? PageByKey(string? key) => IsDeletedCorePage(key)
        ? null
        : key switch
        {
            "system" => System,
            "home" => Home,
            "controls" => Controls,
            _ => ExtraPage(key)?.Layout,
        };

    /// <summary>One page by key for an editor that has already made
    /// sure the key is real; a key that is not is the first visible
    /// page rather than a crash or a deleted Home, and the editor
    /// re-homes its selection when a page goes.</summary>
    public PageLayout Page(string key) => PageByKey(key)
        ?? (PageKeys.Count > 0 ? PageByKey(PageKeys[0])! : Home);

    public PanelLayouts WithPage(string key, PageLayout layout) =>
        IsDeletedCorePage(key)
            ? this
            : key switch
            {
                "system" => this with { System = layout },
                "home" => this with { Home = layout },
                "controls" => this with { Controls = layout },
                _ => ExtraPage(key) is null
                    ? this
                    : this with
                    {
                        ExtraPages = ExtraPages
                            .Select(page => page.Id == key ? page with { Layout = layout } : page)
                            .ToList(),
                    },
            };

    /// <summary>A page's full name: a core page's chosen or shipped
    /// name, an extra page's chosen one.</summary>
    public string PageName(string key) => key switch
    {
        "system" or "home" or "controls" =>
            CorePageNames.TryGetValue(key, out var name)
                ? name
                : PanelLayoutRules.DefaultCorePageName(key),
        _ => ExtraPage(key)?.Name
            ?? (PageKeys.Count > 0 ? PageName(PageKeys[0]) : "Home"),
    };
}

/// <summary>The layout's bounds, catalogue facts and validation. The
/// numbers are the phone's, kept in one place here so a change on either
/// side is one diff to compare.</summary>
public static class PanelLayoutRules
{
    public const int Columns = 48;
    public const int Rows = 24;
    public const int Version = 1;
    /// <summary>A safety bound on a document, not a placement limit
    /// anyone can reach: every kind is at least 8 by 8 cells, 64 of
    /// the grid's 1152, so a page physically holds at most 18 tiles
    /// however they are packed. The grid and the kind
    /// limits are what say a page is full.</summary>
    public const int MaxTilesPerPage = 32;
    public const int MaxTileIdLength = 64;
    public const int MaxLabelLength = 24;
    public const int MaxNoteLength = 140;
    public const int MaxPcAppLabelLength = 40;
    public const int MaxCommandLabelLength = 40;
    public const int MaxCommandDetailLength = 48;
    public const int MaxTitleOverrideLength = 32;
    public const int MaxSubtitleOverrideLength = 48;
    public const int MaxDriveLength = 16;
    public const int ShortcutCount = 4;
    public const int ControlCount = 8;
    public const int MaxDisplayLabelLength = 40;
    public const int MaxTaskbarLabelLength = 40;

    /// <summary>The core pages' wire keys, in panel order.</summary>
    public static IReadOnlyList<string> CorePageKeys { get; } =
        ["system", "home", "controls"];

    public static bool IsCorePageKey(string? key) =>
        key is "system" or "home" or "controls";

    public static string DefaultCorePageName(string key) => key switch
    {
        "system" => "System",
        "controls" => "Controls",
        _ => "Home",
    };

    /// <summary>One to eight visible pages. Extras may number eight
    /// only when every core page was deleted; the visible total, not
    /// where a page came from, is the governing bound.</summary>
    public const int MinPages = 1;
    public const int MaxPages = 8;
    public const int MaxExtraPages = 8;

    public const int MaxPageNameLength = 24;

    /// <summary>An extra page id: "page-" and 8 to 24 lowercase
    /// letters or digits, the one shape either editor issues. Anything
    /// else — a core page's name, a path, a name with spaces — is not
    /// an extra page.</summary>
    public static bool IsExtraPageId(string? id) =>
        id is { Length: >= 13 and <= 29 }
        && id.StartsWith("page-", StringComparison.Ordinal)
        && id[5..].All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9');

    /// <summary>A fresh extra page id, random rather than counted, so
    /// a page made on the phone and one made at the PC in the same
    /// minute cannot be the same page by accident.</summary>
    public static string NewExtraPageId() =>
        "page-" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>Every built-in card, in catalogue order. No page owns
    /// any of them: any card may be placed on any page, as many times
    /// as the grid has room for, each placement its own instance with
    /// its own id and words. The shipped pages are only the defaults
    /// (see <see cref="Defaults"/>), not a rule.</summary>
    public static IReadOnlyList<TileKind> BuiltInKinds { get; } =
    [
        TileKind.Clock, TileKind.Cpu, TileKind.Memory, TileKind.Network,
        TileKind.Media, TileKind.Shortcuts, TileKind.Volume,
        TileKind.CpuHistory, TileKind.SystemMemory, TileKind.Storage,
        TileKind.SystemNetwork, TileKind.Processes,
        TileKind.Gpu, TileKind.AppVolume, TileKind.Brightness,
        TileKind.BrightnessMixer,
    ];

    public static IReadOnlyList<TileKind> CustomKinds { get; } =
        [
            TileKind.Action, TileKind.Stat, TileKind.Note, TileKind.PcApp, TileKind.Command,
            TileKind.TaskbarApp, TileKind.WindowsControl,
        ];

    /// <summary>Drawn icons a custom action may wear; names, so this file
    /// stays pure. The PC editor does not draw them and does not need to:
    /// it carries the name through.</summary>
    public static IReadOnlyList<string> IconNames { get; } =
    [
        "BROWSER", "CODE", "FOLDER", "FILM", "IMAGE", "NOTE", "CALCULATOR",
        "ACTIVITY", "GEAR", "MUSIC", "LOCK", "MOON", "DISPLAY_OFF", "SPEAKER",
        "CAMERA", "RECORD", "KEYBOARD", "CLIPBOARD", "DESKTOP", "SEARCH",
    ];

    /// <summary>Only a floor: since v0.7.1 no kind has a maximum of
    /// its own, so the 48 by 24 grid (and the neighbours on it) is the
    /// only cap on how large a tile may grow. The minimums are the
    /// v0.7.0 ones unchanged — below them a card cannot say what it
    /// is.</summary>
    public static TileLimits Limits(TileKind kind)
    {
        var (minWidth, minHeight) = kind switch
        {
            TileKind.Clock => (10, 8),
            TileKind.Cpu => (8, 8),
            TileKind.Memory => (8, 8),
            TileKind.Network => (9, 8),
            TileKind.Media => (19, 10),
            TileKind.Shortcuts => (10, 10),
            TileKind.Volume => (10, 9),
            TileKind.CpuHistory => (16, 8),
            TileKind.SystemMemory => (10, 8),
            TileKind.Storage => (13, 9),
            TileKind.SystemNetwork => (10, 8),
            TileKind.Processes => (13, 9),
            TileKind.Gpu => (10, 8),
            TileKind.AppVolume => (14, 10),
            TileKind.Brightness => (10, 8),
            // The App volume mixer's floor: named sliders need the
            // same room whichever quantity they move.
            TileKind.BrightnessMixer => (14, 10),
            // A taskbar app and a Windows control are buttons of the
            // PC app's and the action's size, so they keep those
            // kinds' floor below.
            _ => (8, 8),
        };
        return new TileLimits(minWidth, minHeight, Columns, Rows);
    }

    public const int MaxElementOffsets = 24;
    public const int MaxElementOffsetPermille = 900;
    public const int MinElementScalePermille = 400;
    public const int MaxElementScalePermille = 3000;
    public const int DefaultElementScalePermille = 1000;

    /// <summary>An absolute element size's bounds, in hundredths of a
    /// grid cell: a tenth of a cell at the least, never past the page
    /// itself on either axis.</summary>
    public const int MinElementCellsCenti = 10;
    public const int MaxElementWidthCellsCenti = Columns * 100;
    public const int MaxElementHeightCellsCenti = Rows * 100;

    /// <summary>Whether an offset's absolute size is a real one: both
    /// axes or neither, each inside its bound. Half a size is not a
    /// size, and neither is one past the page.</summary>
    public static bool ValidAbsoluteSize(ElementOffset offset) =>
        (offset.WidthCellsCenti is null && offset.HeightCellsCenti is null)
        || (offset.WidthCellsCenti is >= MinElementCellsCenti
                and <= MaxElementWidthCellsCenti
            && offset.HeightCellsCenti is >= MinElementCellsCenti
                and <= MaxElementHeightCellsCenti);

    /// <summary>The four slider tiles, the only kinds a direction
    /// belongs to. The media seek bar is part of the media card.</summary>
    public static bool SupportsSliderOrientation(TileKind kind) => kind is
        TileKind.Volume or TileKind.AppVolume
        or TileKind.Brightness or TileKind.BrightnessMixer;

    /// <summary>The direction a tile's sliders really run: the user's
    /// where they set one, the kind's shipped one otherwise — master
    /// volume and one display's brightness across, both mixers up —
    /// and null for a tile with no slider direction to have.</summary>
    public static SliderOrientation? EffectiveSliderOrientation(PanelTile tile) =>
        SupportsSliderOrientation(tile.Kind)
            ? tile.Config.SliderOrientation ?? (tile.Kind is
                TileKind.AppVolume or TileKind.BrightnessMixer
                    ? SliderOrientation.Vertical
                    : SliderOrientation.Horizontal)
            : null;

    /// <summary>The movable, resizable elements a kind of tile is made
    /// of, the shared v0.7.5 contract exactly. Rows and channels are
    /// by slot — the position, not the app or drive in it — so dynamic
    /// content flows through a place the user arranged. Both tile
    /// editors offer these and only these; an offset naming anything
    /// else is dropped. What stays grouped, honestly: the inside of a
    /// row (its name and numbers), the inside of a fader (label, track
    /// and mute), a note's lines, and a graph's own drawing.</summary>
    public static IReadOnlyList<string> ElementsFor(TileKind kind) => kind switch
    {
        TileKind.Clock => ["title", "value", "date", "detail", "ci"],
        TileKind.Cpu => ["title", "value", "temperature", "graph", "detail"],
        TileKind.Memory => ["title", "value", "bar", "detail", "extra"],
        TileKind.Network => ["title", "ping", "graph", "down", "up", "detail"],
        TileKind.Media =>
            [
                "title", "artwork", "track", "artist", "subtitle", "progress",
                "previous", "play", "next", "switch",
            ],
        TileKind.Shortcuts =>
            ["title", "subtitle", "button1", "button2", "button3", "button4"],
        TileKind.Volume =>
            ["title", "value", "mute", "detail", "slider", "output", "input"],
        TileKind.CpuHistory => ["title", "value", "temperature", "graph"],
        TileKind.SystemMemory => ["title", "value", "bar", "detail", "extra"],
        TileKind.Storage =>
            ["title", "subtitle", "row1", "row2", "row3", "row4", "more"],
        TileKind.SystemNetwork => ["title", "ping", "value", "graph", "detail"],
        TileKind.Processes =>
            [
                "title", "subtitle", "sort", "row1", "row2", "row3", "row4",
                "row5", "row6",
            ],
        TileKind.Gpu =>
            ["title", "value", "temperature", "graph", "bar", "barValue", "detail"],
        TileKind.AppVolume =>
            [
                "title", "master", "channel1", "channel2", "channel3", "channel4",
                "channel5", "channel6", "channel7", "channel8", "channel9", "paging",
            ],
        TileKind.Action or TileKind.PcApp or TileKind.Command
            or TileKind.TaskbarApp or TileKind.WindowsControl =>
            ["icon", "title", "subtitle"],
        TileKind.Stat => ["title", "value", "graph", "bar", "detail"],
        TileKind.Brightness => ["title", "value", "slider", "detail", "selector"],
        TileKind.BrightnessMixer =>
            [
                "title", "display1", "display2", "display3", "display4",
                "display5", "display6", "display7", "display8", "paging", "detail",
            ],
        _ => ["title", "body"],
    };

    /// <summary>The grouped elements v0.7.4 and earlier stored, and the
    /// individual elements each one was really made of. A stored
    /// grouped move expands to its individuals at migration time when
    /// none of them has an entry of its own, so a tile arranged before
    /// v0.7.5 stays arranged; only the move expands, never a scale,
    /// because a grouped element had no size of its own to keep.</summary>
    private static IReadOnlyList<(string Legacy, IReadOnlyList<string> Individuals)>
        LegacyElements(TileKind kind) => kind switch
        {
            TileKind.Media =>
                [
                    ("body", ["track", "artist", "subtitle"]),
                    ("controls", ["previous", "play", "next"]),
                ],
            TileKind.Shortcuts =>
                [("controls", ["button1", "button2", "button3", "button4"])],
            TileKind.Volume => [("controls", ["slider"])],
            TileKind.Storage =>
                [("list", ["row1", "row2", "row3", "row4", "more"])],
            TileKind.Processes =>
                [
                    ("controls", ["sort"]),
                    ("list", ["row1", "row2", "row3", "row4", "row5", "row6"]),
                ],
            TileKind.AppVolume =>
                [
                    ("controls", ["master"]),
                    ("list",
                        [
                            "channel1", "channel2", "channel3", "channel4", "channel5",
                            "channel6", "channel7", "channel8", "channel9", "paging",
                        ]),
                ],
            _ => [],
        };

    /// <summary>Offsets made canonical: only this kind's elements, the
    /// first valid entry per element, each axis inside -900..900
    /// permille, each scale inside 400..3000 and an absolute size
    /// both axes or neither inside the page, an entry that says
    /// what absence says dropped, a stored grouped move from before
    /// v0.7.5 expanded to its individuals when none has its own entry,
    /// and never more than <see cref="MaxElementOffsets"/>. Anything
    /// else is dropped rather than costing the page, exactly as an
    /// invalid tile colour is.</summary>
    public static IReadOnlyList<ElementOffset> CanonicalOffsets(
        TileKind kind, IReadOnlyList<ElementOffset>? offsets)
    {
        if (offsets is null || offsets.Count == 0)
        {
            return [];
        }

        static bool Axes(ElementOffset offset) =>
            offset.X is >= -MaxElementOffsetPermille and <= MaxElementOffsetPermille
            && offset.Y is >= -MaxElementOffsetPermille and <= MaxElementOffsetPermille;

        var known = ElementsFor(kind);
        var kept = new List<ElementOffset>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var offset in offsets)
        {
            if (!known.Contains(offset.Id)
                || seen.Contains(offset.Id)
                || !Axes(offset)
                || offset.ScaleX is < MinElementScalePermille or > MaxElementScalePermille
                || offset.ScaleY is < MinElementScalePermille or > MaxElementScalePermille
                || !ValidAbsoluteSize(offset))
            {
                continue;
            }

            // The first valid entry wins even when it is the default
            // and so dropped: a later duplicate never resurrects a
            // move the canonical form said was not there.
            seen.Add(offset.Id);
            if (offset.X != 0 || offset.Y != 0
                || offset.ScaleX != DefaultElementScalePermille
                || offset.ScaleY != DefaultElementScalePermille
                || offset.WidthCellsCenti is not null)
            {
                kept.Add(offset);
            }
        }

        foreach (var (legacy, individuals) in LegacyElements(kind))
        {
            if (individuals.Any(seen.Contains)
                || offsets.FirstOrDefault(o => o.Id == legacy && Axes(o)) is not { } grouped
                || (grouped.X == 0 && grouped.Y == 0))
            {
                continue;
            }

            foreach (var id in individuals)
            {
                seen.Add(id);
                kept.Add(new ElementOffset(id, grouped.X, grouped.Y));
            }
        }

        return kept.Take(MaxElementOffsets).ToList();
    }

    /// <summary>Per-button Shortcuts icon ids made canonical: at most
    /// four places, an entry that is not an opaque id blank, and
    /// trailing blanks dropped. The codec refuses a longer written
    /// list; this keeps an unvalidated editor config safe to encode.</summary>
    public static IReadOnlyList<string> CanonicalShortcutLogoIds(
        IReadOnlyList<string>? logoIds)
    {
        var logos = (logoIds ?? []).Take(ShortcutCount)
            .Select(id => IsOpaqueId(id) ? id : string.Empty).ToList();
        while (logos.Count > 0 && logos[^1].Length == 0)
        {
            logos.RemoveAt(logos.Count - 1);
        }

        return logos;
    }

    /// <summary>One element's offset on a tile, or (0,0) at its default
    /// place.</summary>
    public static ElementOffset OffsetOf(PanelTile tile, string elementId) =>
        tile.Config.ElementOffsets.FirstOrDefault(o => o.Id == elementId)
        ?? new ElementOffset(elementId, 0, 0);

    /// <summary>One element moved, its size kept, canonicalised — the
    /// one step both editors' dragging ends in. Axes are clamped into
    /// the contract rather than refused, because a drag past the bound
    /// means the bound.</summary>
    public static TileConfig WithOffset(
        TileKind kind, TileConfig config, string elementId, int x, int y)
    {
        var current = config.ElementOffsets.FirstOrDefault(o => o.Id == elementId);
        return WithTransform(kind, config, new ElementOffset(
            elementId, x, y,
            current?.ScaleX ?? DefaultElementScalePermille,
            current?.ScaleY ?? DefaultElementScalePermille,
            current?.WidthCellsCenti,
            current?.HeightCellsCenti));
    }

    /// <summary>One element's whole transform set (or cleared, at the
    /// default), canonicalised. A move and a resize both end here, so
    /// neither can drop the other.</summary>
    public static TileConfig WithTransform(
        TileKind kind, TileConfig config, ElementOffset transform) =>
        config with
        {
            ElementOffsets = CanonicalOffsets(kind,
            [
                .. config.ElementOffsets.Where(o => o.Id != transform.Id),
                transform with
                {
                    X = Math.Clamp(transform.X,
                        -MaxElementOffsetPermille, MaxElementOffsetPermille),
                    Y = Math.Clamp(transform.Y,
                        -MaxElementOffsetPermille, MaxElementOffsetPermille),
                    ScaleX = Math.Clamp(transform.ScaleX,
                        MinElementScalePermille, MaxElementScalePermille),
                    ScaleY = Math.Clamp(transform.ScaleY,
                        MinElementScalePermille, MaxElementScalePermille),
                    // A drag clamps to the stored bounds, as the axes
                    // do; typed input is refused out loud before it
                    // ever reaches here, never clamped. Half a size
                    // is no size, as a pair.
                    WidthCellsCenti = transform.WidthCellsCenti is { } width
                        && transform.HeightCellsCenti is not null
                            ? Math.Clamp(width, MinElementCellsCenti,
                                MaxElementWidthCellsCenti)
                            : null,
                    HeightCellsCenti = transform.HeightCellsCenti is { } height
                        && transform.WidthCellsCenti is not null
                            ? Math.Clamp(height, MinElementCellsCenti,
                                MaxElementHeightCellsCenti)
                            : null,
                },
            ]),
        };

    /// <summary>The size a tile asks for first when it is added.</summary>
    public static (int Width, int Height) DefaultSize(TileKind kind) => kind switch
    {
        TileKind.Clock => (14, 13),
        TileKind.Cpu or TileKind.Memory => (11, 13),
        TileKind.Network => (12, 13),
        TileKind.Media => (25, 11),
        TileKind.Shortcuts => (11, 11),
        TileKind.Volume => (12, 11),
        TileKind.CpuHistory => (32, 13),
        TileKind.SystemMemory or TileKind.Processes => (16, 11),
        TileKind.Storage => (18, 11),
        TileKind.SystemNetwork => (14, 11),
        TileKind.Gpu => (16, 11),
        TileKind.AppVolume => (20, 13),
        TileKind.Brightness => (16, 11),
        TileKind.BrightnessMixer => (20, 13),
        // A taskbar app asks for the PC app's size and a Windows
        // control the action's, which are the same size.
        TileKind.Action or TileKind.PcApp or TileKind.Command
            or TileKind.TaskbarApp or TileKind.WindowsControl => (12, 12),
        TileKind.Stat => (11, 11),
        _ => (12, 11),
    };

    /// <summary>A prebuilt card's name, the phone's wording.</summary>
    public static string PrebuiltLabel(TileKind kind) => kind switch
    {
        TileKind.Clock => "Clock",
        TileKind.Cpu => "CPU",
        TileKind.Memory or TileKind.SystemMemory => "Memory",
        TileKind.Network or TileKind.SystemNetwork => "Network",
        TileKind.Media => "Now playing",
        TileKind.Shortcuts => "Shortcuts",
        TileKind.Volume => "Volume",
        TileKind.CpuHistory => "CPU history",
        TileKind.Storage => "Storage",
        TileKind.Processes => "Top processes",
        TileKind.Gpu => "GPU",
        TileKind.AppVolume => "App volume",
        TileKind.Action => "Action",
        TileKind.Stat => "Stat",
        TileKind.Note => "Note",
        TileKind.Command => "Command",
        TileKind.Brightness => "Brightness",
        TileKind.BrightnessMixer => "Brightness mixer",
        TileKind.TaskbarApp => "Taskbar app",
        TileKind.WindowsControl => "Windows control",
        _ => "PC app",
    };

    /// <summary>A card's name where kinds are listed or named — a
    /// catalogue, the editor inspector's kind line — where the two
    /// pairs that share a tile title have to be told apart: the compact
    /// Memory and Network beside the detailed and large ones the shipped
    /// System page carries. Every other kind, custom kinds included,
    /// keeps <see cref="PrebuiltLabel"/>. Listing words only — a placed
    /// tile's title is unchanged, so no card on the panel is renamed
    /// by being offered or inspected next to its sibling.</summary>
    public static string CatalogueLabel(TileKind kind) => kind switch
    {
        TileKind.Cpu => "CPU · number + graph",
        TileKind.Memory => "Memory · number + bar",
        TileKind.Network => "Network · graph",
        TileKind.Shortcuts => "Shortcuts · 4 buttons",
        TileKind.Volume => "Master volume",
        TileKind.CpuHistory => "CPU history · wide graph",
        TileKind.SystemMemory => "Memory detailed · bar + totals",
        TileKind.Storage => "Storage · drive bars",
        TileKind.SystemNetwork => "Network large · number + graph",
        TileKind.Gpu => "GPU · graph + VRAM bar",
        TileKind.AppVolume => "App volume · mixer",
        TileKind.Brightness => "Display brightness · slider",
        TileKind.BrightnessMixer => "Brightness mixer · all displays",
        _ => PrebuiltLabel(kind),
    };

    /// <summary>What a built-in card actually shows, for the catalogue:
    /// named by its shapes, so a graph card says graph, a bar card says
    /// bar, and a button card never promises either. This is the
    /// v0.7.1 audit's answer to entries that looked alike.</summary>
    public static string CatalogueDetail(TileKind kind) => kind switch
    {
        TileKind.Clock => "Time and date, no graph",
        TileKind.Cpu => "Percent, small history graph and temperature when available",
        TileKind.Memory => "RAM percent with a usage bar",
        TileKind.Network => "Download graph, download and upload rates",
        TileKind.Media => "Artwork, track, progress and media controls",
        TileKind.Shortcuts => "Four action buttons you choose",
        TileKind.Volume => "Master volume slider, mute and sound device choice",
        TileKind.CpuHistory => "Large last-minute CPU graph",
        TileKind.SystemMemory => "RAM percent, usage bar and byte detail",
        TileKind.Storage => "Drive list with a usage bar per drive",
        TileKind.SystemNetwork => "Large download graph, rates and ping",
        TileKind.Processes => "Top apps list, sortable by CPU, RAM or GPU",
        TileKind.Gpu => "Percent, history graph, VRAM bar and temperature when available",
        TileKind.AppVolume => "Vertical per-app faders with master",
        TileKind.Action => "One button; actions have no graph",
        TileKind.Stat => "One number, meter or graph, as chosen",
        TileKind.Note => "Your own words",
        TileKind.PcApp => "One program button",
        TileKind.Brightness =>
            "A display's real brightness slider, where the display allows it",
        TileKind.BrightnessMixer =>
            "Every display's real brightness slider, unavailable ones said so",
        TileKind.TaskbarApp => "One pinned taskbar app, opened or closed",
        TileKind.WindowsControl => "One Windows panel control",
        _ => "One shortcut button",
    };

    public static string StatLabel(StatMetric? metric, string? drive = null) => metric switch
    {
        StatMetric.Cpu => "CPU",
        StatMetric.Gpu => "GPU",
        StatMetric.Memory => "Memory",
        StatMetric.Network => "Network",
        StatMetric.Ping => "Ping",
        StatMetric.Battery => "Phone battery",
        StatMetric.Uptime => "PC uptime",
        StatMetric.Drive => string.IsNullOrWhiteSpace(drive) ? "Drive" : $"Drive {drive}",
        _ => "Stat",
    };

    /// <summary>
    /// The styles a metric can honestly wear. A graph needs real history,
    /// which the PC sends for CPU, GPU and network download only; a meter
    /// needs a real whole, which ping and uptime do not have. GPU
    /// utilization is a percent of one engine type with a minute of real
    /// history behind it, so it wears all three, exactly as CPU does.
    /// </summary>
    public static IReadOnlyList<StatStyle> StatStyles(StatMetric metric) => metric switch
    {
        StatMetric.Cpu or StatMetric.Gpu =>
            [StatStyle.Number, StatStyle.Meter, StatStyle.Graph],
        StatMetric.Network => [StatStyle.Number, StatStyle.Graph],
        StatMetric.Memory or StatMetric.Battery or StatMetric.Drive =>
            [StatStyle.Number, StatStyle.Meter],
        _ => [StatStyle.Number],
    };

    /// <summary>A tile's default title, before any override.</summary>
    public static string DefaultTitle(PanelTile tile) => tile.Kind switch
    {
        TileKind.Action => tile.Config.Label
            ?? DeckActions.TileAction(tile.Config.ActionId)?.Title ?? "Action",
        TileKind.Stat => StatLabel(tile.Config.Stat, tile.Config.Drive),
        TileKind.Note => "Note",
        TileKind.PcApp => tile.Config.AppLabel ?? "PC app",
        TileKind.Command => tile.Config.CommandLabel ?? "Command",
        TileKind.TaskbarApp => tile.Config.TaskbarLabel ?? "Taskbar app",
        TileKind.WindowsControl =>
            WindowsControls.Find(tile.Config.ControlId)?.Label ?? "Windows control",
        _ => PrebuiltLabel(tile.Kind),
    };

    /// <summary>The title a tile shows: the user's words when they set any,
    /// the default otherwise.</summary>
    public static string Title(PanelTile tile) =>
        tile.Config.TitleOverride ?? DefaultTitle(tile);

    /// <summary>A tile's default second line. A note's is the note itself;
    /// the rest say what the card is, in the editor's preview words. The
    /// phone draws live values where this says "Processor", so these are
    /// labels for a shape, never numbers nobody measured.</summary>
    public static string DefaultSubtitle(PanelTile tile) => tile.Kind switch
    {
        TileKind.Action => DeckActions.TileAction(tile.Config.ActionId)?.Subtitle ?? string.Empty,
        TileKind.Stat => (tile.Config.Style ?? StatStyle.Number).ToString(),
        TileKind.Note => tile.Config.Note ?? string.Empty,
        TileKind.PcApp => "PC app",
        TileKind.Command => tile.Config.CommandDetail ?? "Windows shortcut",
        TileKind.Clock => "Time and date",
        TileKind.Cpu => "Processor",
        TileKind.Memory or TileKind.SystemMemory => "RAM",
        TileKind.Network or TileKind.SystemNetwork => "Download and upload",
        TileKind.Media => "Media controls",
        TileKind.Shortcuts => "Four shortcuts",
        TileKind.Volume => "PC sound",
        TileKind.CpuHistory => "Last minute",
        TileKind.Storage => "Drives",
        TileKind.Processes => "Top apps",
        TileKind.Gpu => "Graphics",
        TileKind.AppVolume => "Per-app mixer",
        TileKind.Brightness => tile.Config.DisplayLabel ?? "Display",
        TileKind.BrightnessMixer => "All displays",
        TileKind.TaskbarApp => "Taskbar app",
        TileKind.WindowsControl =>
            WindowsControls.Find(tile.Config.ControlId)?.Subtitle ?? string.Empty,
        _ => string.Empty,
    };

    public static string Subtitle(PanelTile tile) =>
        tile.Config.SubtitleOverride ?? DefaultSubtitle(tile);

    /// <summary>One Shortcuts button's words: the user's label for that
    /// place when they set one, the action's own title otherwise.</summary>
    public static string ShortcutLabel(PanelTile tile, int index)
    {
        var custom = index < tile.Config.ShortcutLabels.Count
            ? tile.Config.ShortcutLabels[index]
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            return custom;
        }

        return index < tile.Config.ShortcutIds.Count
            ? DeckActions.TileAction(tile.Config.ShortcutIds[index])?.Title ?? string.Empty
            : string.Empty;
    }

    /// <summary>An opaque id in the one shape either side issues: 32
    /// lowercase hex characters. A PC app id and a phone logo id share it,
    /// and anything else — a path, a traversal, a name with an extension —
    /// is not an id at all.</summary>
    public static bool IsOpaqueId(string? id) => CustomAppRules.IsValidId(id);

    /// <summary>
    /// One optional text field made safe. Null and blank both mean "not
    /// set" and come back null; anything else must be printable (newlines
    /// only where allowed) and within the limit once trimmed, or the whole
    /// document is refused. Length is UTF-16 units, as on the phone.
    /// </summary>
    public static bool TryCleanText(
        string? raw, int limit, out string? cleaned, bool allowNewlines = false)
    {
        cleaned = null;
        if (raw is null)
        {
            return true;
        }

        if (raw.Any(c => char.IsControl(c) && !(allowNewlines && c == '\n')))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        if (trimmed.Length > limit)
        {
            return false;
        }

        cleaned = trimmed;
        return true;
    }

    /// <summary>Exactly <paramref name="count"/> fixed catalogue ids, each
    /// once, in the order given — the shape the phone's pickers and layout
    /// always write. An unknown id, a media key, a duplicate or a short
    /// list is refused rather than padded with tiles nobody chose.</summary>
    public static bool IsFixedSelection(IReadOnlyList<string>? ids, int count) =>
        ids is not null
        && ids.Count == count
        && ids.All(DeckActions.IsTileAction)
        && ids.Distinct(StringComparer.Ordinal).Count() == count;

    /// <summary>
    /// One tile made safe, or null. Every kind belongs on every page,
    /// so no page is asked about; the rectangle must fit the grid and
    /// the kind's limits, and the config must be exactly what the kind
    /// uses: a fixed catalogue action, a stat
    /// style its metric can wear, bounded text, an opaque PC app id, and no
    /// field belonging to some other kind. Title and subtitle overrides
    /// belong to every kind. There is no shape here a chord, a path or a
    /// URL could arrive in.
    /// </summary>
    public static PanelTile? ValidTile(PanelTile tile)
    {
        if (string.IsNullOrWhiteSpace(tile.Id)
            || tile.Id.Length > MaxTileIdLength
            || tile.Id.Any(char.IsControl)
            || !Enum.IsDefined(tile.Kind)
            || !tile.Rect.InsideGrid
            || !Limits(tile.Kind).Allows(tile.Rect)
            || !TryCleanText(tile.Config.TitleOverride, MaxTitleOverrideLength, out var title)
            || !TryCleanText(tile.Config.SubtitleOverride, MaxSubtitleOverrideLength, out var subtitle)
            // A direction belongs to the four slider tiles alone, in
            // one of its two real values; a clock with one is a
            // document neither editor wrote.
            || (tile.Config.SliderOrientation is { } orientation
                && (!Enum.IsDefined(orientation)
                    || !SupportsSliderOrientation(tile.Kind))))
        {
            return null;
        }

        var config = tile.Config;
        var safe = tile.Kind switch
        {
            TileKind.Action => ValidAction(config),
            TileKind.Stat => ValidStat(config),
            TileKind.Note => Only(config, note: true)
                && TryCleanText(config.Note, MaxNoteLength, out var note, allowNewlines: true)
                && note is not null
                    ? new TileConfig { Note = note }
                    : null,
            TileKind.PcApp => Only(config, app: true)
                && IsOpaqueId(config.AppId)
                && TryCleanText(config.AppLabel, MaxPcAppLabelLength, out var appLabel)
                && appLabel is not null
                && (config.LogoId is null || IsOpaqueId(config.LogoId))
                    ? new TileConfig
                    {
                        AppId = config.AppId,
                        AppLabel = appLabel,
                        LogoId = config.LogoId,
                    }
                    : null,
            TileKind.Command => ValidCommand(config),
            TileKind.Shortcuts => ValidShortcuts(config),
            TileKind.Brightness => Only(config, brightness: true)
                && (config.DisplayId is null || IsOpaqueId(config.DisplayId))
                && TryCleanText(config.DisplayLabel, MaxDisplayLabelLength, out var display)
                    ? new TileConfig
                    {
                        DisplayId = config.DisplayId,
                        // A name without the display it named says
                        // nothing the first controllable display does not.
                        DisplayLabel = config.DisplayId is null ? null : display,
                    }
                    : null,
            TileKind.TaskbarApp => Only(config, taskbar: true)
                && IsOpaqueId(config.TaskbarId)
                && TryCleanText(config.TaskbarLabel, MaxTaskbarLabelLength, out var taskbar)
                && taskbar is not null
                && (config.Icon is null || IconNames.Contains(config.Icon))
                && (config.LogoId is null || IsOpaqueId(config.LogoId))
                    ? new TileConfig
                    {
                        TaskbarId = config.TaskbarId,
                        TaskbarLabel = taskbar,
                        Icon = config.Icon,
                        LogoId = config.LogoId,
                    }
                    : null,
            TileKind.WindowsControl => Only(config, control: true)
                && WindowsControls.IsKnown(config.ControlId)
                && (config.Icon is null || IconNames.Contains(config.Icon))
                && (config.LogoId is null || IsOpaqueId(config.LogoId))
                    ? new TileConfig
                    {
                        ControlId = config.ControlId,
                        Icon = config.Icon,
                        LogoId = config.LogoId,
                    }
                    : null,
            _ => Only(config) ? new TileConfig() : null,
        };
        return safe is null
            ? null
            : tile with
            {
                Config = safe with
                {
                    TitleOverride = title,
                    SubtitleOverride = subtitle,
                    // Invalid colours drop to the deck theme and stray
                    // offsets drop whole; neither costs the page.
                    ThemeAccent = PanelConfigRules.CleanColour(config.ThemeAccent),
                    ThemeBackground = PanelConfigRules.CleanColour(config.ThemeBackground),
                    ThemeText = PanelConfigRules.CleanColour(config.ThemeText),
                    IconThemed = config.IconThemed,
                    SliderOrientation = config.SliderOrientation,
                    ElementOffsets = CanonicalOffsets(tile.Kind, config.ElementOffsets),
                },
            };
    }

    private static TileConfig? ValidAction(TileConfig config) =>
        Only(config, action: true)
        && DeckActions.IsTileAction(config.ActionId)
        && TryCleanText(config.Label, MaxLabelLength, out var label)
        && (config.Icon is null || IconNames.Contains(config.Icon))
        && (config.LogoId is null || IsOpaqueId(config.LogoId))
            ? new TileConfig
            {
                ActionId = config.ActionId,
                Label = label,
                Icon = config.Icon,
                LogoId = config.LogoId,
            }
            : null;

    /// <summary>A command tile: the opaque id, the words it shows and
    /// nothing that could name a chord, a program or a shell. Whether
    /// the id still names a command on this PC is the run endpoint's
    /// honest 404, not the layout's business, exactly as a removed PC
    /// app keeps its tile.</summary>
    private static TileConfig? ValidCommand(TileConfig config) =>
        Only(config, command: true)
        && IsOpaqueId(config.CommandId)
        && TryCleanText(config.CommandLabel, MaxCommandLabelLength, out var label)
        && label is not null
        && TryCleanText(config.CommandDetail, MaxCommandDetailLength, out var detail)
        && (config.Icon is null || IconNames.Contains(config.Icon))
        && (config.LogoId is null || IsOpaqueId(config.LogoId))
            ? new TileConfig
            {
                CommandId = config.CommandId,
                CommandLabel = label,
                CommandDetail = detail,
                Icon = config.Icon,
                LogoId = config.LogoId,
            }
            : null;

    private static TileConfig? ValidStat(TileConfig config)
    {
        if (!Only(config, stat: true) || config.Stat is not { } metric)
        {
            return null;
        }

        var style = config.Style ?? StatStyle.Number;
        if (!StatStyles(metric).Contains(style))
        {
            return null;
        }

        if (metric != StatMetric.Drive)
        {
            return config.Drive is null
                ? new TileConfig { Stat = metric, Style = style }
                : null;
        }

        return TryCleanText(config.Drive, MaxDriveLength, out var drive) && drive is not null
            ? new TileConfig { Stat = metric, Style = style, Drive = drive }
            : null;
    }

    private static TileConfig? ValidShortcuts(TileConfig config)
    {
        if (!Only(config, shortcuts: true)
            || !IsFixedSelection(config.ShortcutIds, ShortcutCount)
            || config.ShortcutLabels.Count > ShortcutCount
            || config.ShortcutLogoIds.Count > ShortcutCount)
        {
            return null;
        }

        var labels = new List<string>();
        foreach (var raw in config.ShortcutLabels)
        {
            if (!TryCleanText(raw, MaxLabelLength, out var label))
            {
                return null;
            }

            // Blank is a real answer here — "the action's own title" — and
            // the list is parallel to the ids, so the place is kept.
            labels.Add(label ?? string.Empty);
        }

        // Trailing blanks say nothing the absence does not, and the phone
        // drops them when it canonicalises; the same shape here keeps a
        // round trip the same document.
        while (labels.Count > 0 && labels[^1].Length == 0)
        {
            labels.RemoveAt(labels.Count - 1);
        }

        var logos = CanonicalShortcutLogoIds(config.ShortcutLogoIds);

        return new TileConfig
        {
            ShortcutIds = [.. config.ShortcutIds],
            ShortcutLabels = labels,
            ShortcutLogoIds = logos,
        };
    }

    /// <summary>Whether a config carries nothing beyond one kind's fields
    /// and the two overrides every kind may wear. A note on a clock or a
    /// logo on a stat is a document neither editor wrote.</summary>
    private static bool Only(
        TileConfig config,
        bool action = false,
        bool stat = false,
        bool note = false,
        bool app = false,
        bool command = false,
        bool shortcuts = false,
        bool brightness = false,
        bool taskbar = false,
        bool control = false) =>
        (action || (config.ActionId is null && config.Label is null))
        && (action || command || taskbar || control || config.Icon is null)
        && (stat || (config.Stat is null && config.Style is null && config.Drive is null))
        && (note || config.Note is null)
        && (app || (config.AppId is null && config.AppLabel is null))
        && (command || (config.CommandId is null && config.CommandLabel is null
            && config.CommandDetail is null))
        && (brightness || (config.DisplayId is null && config.DisplayLabel is null))
        && (taskbar || (config.TaskbarId is null && config.TaskbarLabel is null))
        && (control || config.ControlId is null)
        && (action || app || command || taskbar || control || config.LogoId is null)
        && (shortcuts || (config.ShortcutIds.Count == 0 && config.ShortcutLabels.Count == 0
            && config.ShortcutLogoIds.Count == 0));

    /// <summary>
    /// A whole page made safe, or null: bounded, unique instance ids,
    /// every tile valid, no two overlapping. Duplicates of any kind are
    /// welcome — two Clocks, three Volumes, a Shortcuts card beside its
    /// twin — because the instance id, never the kind, is what tells
    /// tiles apart; only the grid says when a page is full.
    /// </summary>
    public static PageLayout? ValidPage(IReadOnlyList<PanelTile> tiles)
    {
        if (tiles.Count > MaxTilesPerPage)
        {
            return null;
        }

        var safe = new List<PanelTile>();
        foreach (var tile in tiles)
        {
            if (ValidTile(tile) is not { } valid)
            {
                return null;
            }

            safe.Add(valid);
        }

        if (safe.Select(tile => tile.Id).Distinct(StringComparer.Ordinal).Count() != safe.Count)
        {
            return null;
        }

        for (var i = 0; i < safe.Count; i++)
        {
            if (safe.Skip(i + 1).Any(tile => tile.Rect.Overlaps(safe[i].Rect)))
            {
                return null;
            }
        }

        return new PageLayout(safe);
    }

    /// <summary>
    /// The shipped panel on the grid, with the settings selections in their
    /// places: the eight Controls as eight action tiles in their order, and
    /// the four Home shortcuts in their card. The phone's defaults exactly,
    /// so a PC reset and a phone reset are the same panel. Selections that
    /// are not the fixed shape fall back to the shipped ones, as the phone's
    /// sanitiser does, because this builds a page rather than checking a
    /// document.
    /// </summary>
    public static PanelLayouts Defaults(
        IReadOnlyList<string>? controlIds = null,
        IReadOnlyList<string>? homeShortcutIds = null)
    {
        var controls = IsFixedSelection(controlIds, ControlCount)
            ? controlIds!
            : DeckActions.DefaultControlIds;
        var shortcuts = IsFixedSelection(homeShortcutIds, ShortcutCount)
            ? homeShortcutIds!
            : DeckActions.DefaultHomeShortcutIds;
        return new PanelLayouts(
            new PageLayout(
            [
                new("system.cpu-history", TileKind.CpuHistory, new(0, 0, 32, 13)),
                new("system.memory", TileKind.SystemMemory, new(32, 0, 16, 13)),
                new("system.storage", TileKind.Storage, new(0, 13, 18, 11)),
                new("system.network", TileKind.SystemNetwork, new(18, 13, 14, 11)),
                new("system.processes", TileKind.Processes, new(32, 13, 16, 11)),
            ]),
            new PageLayout(
            [
                new("home.clock", TileKind.Clock, new(0, 0, 14, 13)),
                new("home.cpu", TileKind.Cpu, new(14, 0, 11, 13)),
                new("home.memory", TileKind.Memory, new(25, 0, 11, 13)),
                new("home.network", TileKind.Network, new(36, 0, 12, 13)),
                new("home.media", TileKind.Media, new(0, 13, 25, 11)),
                new("home.shortcuts", TileKind.Shortcuts, new(25, 13, 11, 11),
                    new TileConfig { ShortcutIds = [.. shortcuts] }),
                new("home.volume", TileKind.Volume, new(36, 13, 12, 11)),
            ]),
            new PageLayout(controls.Select((actionId, index) => new PanelTile(
                $"controls.{index}",
                TileKind.Action,
                new GridRect(index % 4 * 12, index / 4 * 12, 12, 12),
                new TileConfig { ActionId = actionId })).ToList()));
    }
}
