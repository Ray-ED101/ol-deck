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
    Action,
    Stat,
    Note,
    PcApp,
    Command,
}

/// <summary>What a stat tile may show. Every one is a number the panel
/// really has.</summary>
public enum StatMetric
{
    Cpu,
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
/// a logo picked on the phone, whose image never leaves the phone; the PC
/// editor shows a labelled placeholder for it and carries the id through
/// edits untouched. <see cref="TitleOverride"/> and
/// <see cref="SubtitleOverride"/> replace a tile's default words when set;
/// <see cref="ShortcutLabels"/> does the same for the Shortcuts card's four
/// buttons, parallel to <see cref="ShortcutIds"/>, blank meaning default.
/// </summary>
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

    /// <summary>The Shortcuts card's four fixed actions, in the user's order.</summary>
    public IReadOnlyList<string> ShortcutIds { get; init; } = [];

    public string? TitleOverride { get; init; }

    public string? SubtitleOverride { get; init; }

    public IReadOnlyList<string> ShortcutLabels { get; init; } = [];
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

public sealed record PanelLayouts(PageLayout System, PageLayout Home, PageLayout Controls)
{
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
    ];

    public static IReadOnlyList<TileKind> CustomKinds { get; } =
        [TileKind.Action, TileKind.Stat, TileKind.Note, TileKind.PcApp, TileKind.Command];

    /// <summary>Drawn icons a custom action may wear; names, so this file
    /// stays pure. The PC editor does not draw them and does not need to:
    /// it carries the name through.</summary>
    public static IReadOnlyList<string> IconNames { get; } =
    [
        "BROWSER", "CODE", "FOLDER", "FILM", "IMAGE", "NOTE", "CALCULATOR",
        "ACTIVITY", "GEAR", "MUSIC", "LOCK", "MOON", "DISPLAY_OFF", "SPEAKER",
        "CAMERA", "RECORD", "KEYBOARD", "CLIPBOARD", "DESKTOP", "SEARCH",
    ];

    public static TileLimits Limits(TileKind kind) => kind switch
    {
        TileKind.Clock => new(10, 8, 28, 18),
        TileKind.Cpu => new(8, 8, 24, 18),
        TileKind.Memory => new(8, 8, 20, 16),
        TileKind.Network => new(9, 8, 28, 18),
        TileKind.Media => new(19, 10, 40, 18),
        TileKind.Shortcuts => new(10, 10, 20, 16),
        TileKind.Volume => new(10, 9, 24, 14),
        TileKind.CpuHistory => new(16, 8, 48, 18),
        TileKind.SystemMemory => new(10, 8, 24, 18),
        TileKind.Storage => new(13, 9, 32, 18),
        TileKind.SystemNetwork => new(10, 8, 28, 18),
        TileKind.Processes => new(13, 9, 32, 20),
        TileKind.Action or TileKind.PcApp or TileKind.Command => new(8, 8, 24, 16),
        TileKind.Stat => new(8, 8, 24, 16),
        _ => new(8, 8, 32, 18),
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
        TileKind.Action or TileKind.PcApp or TileKind.Command => (12, 12),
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
        TileKind.Action => "Action",
        TileKind.Stat => "Stat",
        TileKind.Note => "Note",
        TileKind.Command => "Command",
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
        TileKind.SystemMemory => "Memory (detailed)",
        TileKind.SystemNetwork => "Network (large)",
        _ => PrebuiltLabel(kind),
    };

    public static string StatLabel(StatMetric? metric, string? drive = null) => metric switch
    {
        StatMetric.Cpu => "CPU",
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
    /// which the PC sends for CPU and network download only; a meter needs
    /// a real whole, which ping and uptime do not have.
    /// </summary>
    public static IReadOnlyList<StatStyle> StatStyles(StatMetric metric) => metric switch
    {
        StatMetric.Cpu => [StatStyle.Number, StatStyle.Meter, StatStyle.Graph],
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
            || !TryCleanText(tile.Config.SubtitleOverride, MaxSubtitleOverrideLength, out var subtitle))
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
            _ => Only(config) ? new TileConfig() : null,
        };
        return safe is null
            ? null
            : tile with
            {
                Config = safe with { TitleOverride = title, SubtitleOverride = subtitle },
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
            || config.ShortcutLabels.Count > ShortcutCount)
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

        return new TileConfig { ShortcutIds = [.. config.ShortcutIds], ShortcutLabels = labels };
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
        bool shortcuts = false) =>
        (action || (config.ActionId is null && config.Label is null))
        && (action || command || config.Icon is null)
        && (stat || (config.Stat is null && config.Style is null && config.Drive is null))
        && (note || config.Note is null)
        && (app || (config.AppId is null && config.AppLabel is null))
        && (command || (config.CommandId is null && config.CommandLabel is null
            && config.CommandDetail is null))
        && (action || app || command || config.LogoId is null)
        && (shortcuts || (config.ShortcutIds.Count == 0 && config.ShortcutLabels.Count == 0));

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
