using System.Text.Json;
using System.Text.Json.Nodes;

namespace RayedDeck.Core;

/// <summary>
/// Everything the phone's settings can change, as it syncs. The choice
/// fields keep the phone's enum names exactly ("SOFT_DARK", "NINETY_FIVE")
/// rather than growing a second set of C# enums to translate between: the
/// allowed names live in <see cref="PanelConfigRules"/>, validation is the
/// only way in, and a name this agent does not know is refused instead of
/// mapped to a guess. <see cref="GithubRepo"/> is blank when the optional
/// CI line is off; no repository is ever built in. Colours are opaque
/// "#RRGGBB"; <see cref="CustomAccent"/>, when set, is the accent instead
/// of the named preset.
/// </summary>
public sealed record PanelSettings
{
    /// <summary>Minutes untouched before dimming; 0 means never dim.</summary>
    public int IdleDimMinutes { get; init; } = 5;

    public bool Use24HourClock { get; init; }

    public bool ShowClockSeconds { get; init; }

    /// <summary>The eight Controls ids, in the user's order. The layout is
    /// what the page shows; this stays the reset's and the phone's record
    /// of the selection, so it syncs rather than being reinvented.</summary>
    public IReadOnlyList<string> ControlIds { get; init; } = DeckActions.DefaultControlIds;

    public IReadOnlyList<string> HomeShortcutIds { get; init; } = DeckActions.DefaultHomeShortcutIds;

    public string GithubRepo { get; init; } = string.Empty;

    public string Accent { get; init; } = "BLUE";

    public string? CustomAccent { get; init; }

    public string Theme { get; init; } = "BLACK";

    public string CardCorners { get; init; } = "DEFAULT";

    public string TextSize { get; init; } = "DEFAULT";

    public string StartPage { get; init; } = "HOME";

    public bool ShowHeaderBattery { get; init; } = true;

    public bool ShowHeaderPcName { get; init; } = true;

    public bool ShowHeaderConnection { get; init; } = true;

    public string IdleDimLevel { get; init; } = "DARK";

    public string AlertThreshold { get; init; } = "NINETY";

    public bool ShowClockDate { get; init; } = true;

    /// <summary>Hides the CI line without forgetting <see cref="GithubRepo"/>.</summary>
    public bool ShowGitHubCi { get; init; } = true;

    public string WarningColour { get; init; } = "#FF9F0A";

    public string CriticalColour { get; init; } = "#FF453A";
}

/// <summary>One phone's whole panel as a document: the name in its header,
/// the three pages and the settings. This is the unit the phone and the PC
/// editor trade, whole and revisioned (see <see cref="PanelConfigStore"/>),
/// never a field at a time — so there is no state in which half an edit
/// landed.</summary>
public sealed record PanelConfigDocument(
    string Name, PanelLayouts Layout, PanelSettings Settings);

/// <summary>The synced document's bounds and choices: the phone's settings
/// and customization rules, mirrored so the agent refuses exactly what the
/// phone would never write.</summary>
public static class PanelConfigRules
{
    public const int Version = 1;

    /// <summary>A config body past this is not read, and the bound both
    /// sides share. It is sized from the largest real document, not a
    /// typical one: three physically full pages — 18 minimum tiles
    /// each, the most the grid can hold — every bounded text at its
    /// limit in characters the default JSON encoder must escape as
    /// \uXXXX, the longest settings, and that document twice over,
    /// synced beside pending, as the GET carries it. Duplicates and
    /// cross-page cards cannot make it larger, because minimum notes
    /// already pack a page tightest and carry the most text. That
    /// worst case is tested to fit; 256 KiB is that room and still a
    /// hard bound, counted as a body is read.</summary>
    public const int MaxPayloadBytes = 256 * 1024;

    public const int MaxNameLength = 30;

    /// <summary>The dim choices settings offers: off, then 1/5/10/15.</summary>
    public static IReadOnlyList<int> IdleDimChoices { get; } = [0, 1, 5, 10, 15];

    public static IReadOnlyList<string> Accents { get; } =
        ["BLUE", "GREEN", "PINK", "PURPLE", "ORANGE", "WHITE"];

    /// <summary>The accent presets' colours, the phone's values, so the PC
    /// preview is the panel's blue rather than a blue.</summary>
    public static IReadOnlyDictionary<string, string> AccentColours { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BLUE"] = "#2997FF",
            ["GREEN"] = "#30D158",
            ["PINK"] = "#FF6482",
            ["PURPLE"] = "#BF5AF2",
            ["ORANGE"] = "#FF9F0A",
            ["WHITE"] = "#FFFFFF",
        };

    public static IReadOnlyList<string> Themes { get; } = ["BLACK", "SOFT_DARK", "OLED_MINIMAL"];

    public static IReadOnlyList<string> CardCorners { get; } = ["SHARP", "DEFAULT", "ROUND"];

    public static IReadOnlyList<string> TextSizes { get; } = ["SMALL", "DEFAULT", "LARGE"];

    public static IReadOnlyList<string> StartPages { get; } = ["SYSTEM", "HOME", "CONTROLS"];

    public static IReadOnlyList<string> IdleDimLevels { get; } =
        ["VERY_DARK", "DARK", "MEDIUM", "LIGHT"];

    public static IReadOnlyList<string> AlertThresholds { get; } =
        ["EIGHTY", "NINETY", "NINETY_FIVE", "OFF"];

    /// <summary>The accent a settings actually wears: the custom colour
    /// when one is set, the preset otherwise.</summary>
    public static string EffectiveAccent(PanelSettings settings) =>
        settings.CustomAccent
        ?? (AccentColours.TryGetValue(settings.Accent, out var colour) ? colour : "#2997FF");

    /// <summary>
    /// The first name shown in the header ("&lt;name&gt;. deck"), the phone's
    /// rule: surrounding whitespace trimmed, the name itself kept exactly,
    /// any script welcome, but it has to contain a letter, fit the header
    /// and carry no control characters.
    /// </summary>
    public static string? CleanName(string? raw)
    {
        var name = raw?.Trim();
        return name is { Length: > 0 and <= MaxNameLength }
            && name.Any(char.IsLetter)
            && !name.Any(char.IsControl)
                ? name
                : null;
    }

    /// <summary>One opaque colour as "#RRGGBB", normalised to the uppercase
    /// spelling storage shares, or null. Six hex digits and the hash,
    /// exactly: no alpha to make a warning invisible and no shorthand to
    /// guess at. The editor's hex box accepts a missing hash before this,
    /// the way the phone's does; the wire never does.</summary>
    public static string? CleanColour(string? raw) =>
        raw is { Length: 7 } && raw[0] == '#'
        && raw[1..].All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F')
            ? "#" + raw[1..].ToUpperInvariant()
            : null;

    /// <summary>A colour as typed into the editor, hash optional, or null.</summary>
    public static string? ParseTypedColour(string? raw)
    {
        var text = raw?.Trim();
        return CleanColour(text is null || text.StartsWith('#') ? text : "#" + text);
    }

    /// <summary>One clean colour's channels, or null. The editor's
    /// swatches and the canvas come through here rather than slicing hex
    /// themselves, so a colour the rules refused can never reach a
    /// parser that throws.</summary>
    public static (int R, int G, int B)? Rgb(string? raw) =>
        CleanColour(raw) is { } clean
            ? (Convert.ToInt32(clean[1..3], 16),
                Convert.ToInt32(clean[3..5], 16),
                Convert.ToInt32(clean[5..7], 16))
            : null;

    /// <summary>A preset chosen: the preset in force and any custom
    /// accent cleared, in one step. A name the panel does not offer
    /// changes nothing.</summary>
    public static PanelSettings WithAccentPreset(PanelSettings settings, string? preset) =>
        preset is not null && Accents.Contains(preset)
            ? settings with { Accent = preset, CustomAccent = null }
            : settings;

    /// <summary>A custom accent typed or picked. An unusable colour
    /// changes nothing at all — the panel keeps the accent it had, and
    /// the editor's box goes back to showing it.</summary>
    public static PanelSettings WithCustomAccent(PanelSettings settings, string? typed) =>
        ParseTypedColour(typed) is { } colour
            ? settings with { CustomAccent = colour }
            : settings;

    /// <summary>
    /// The optional CI repository: blank, or a plain "owner/repo" in
    /// GitHub's own shapes. A pasted URL, a path, spaces or a query are
    /// refused rather than guessed at, exactly as on the phone — and this
    /// is the only string in the document that names anything off the LAN,
    /// fetched by the phone from GitHub alone.
    /// </summary>
    public static string? CleanGithubRepo(string? raw)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var parts = text.Split('/');
        if (parts.Length != 2)
        {
            return null;
        }

        var (owner, repo) = (parts[0], parts[1]);
        var ownerOk = owner.Length is >= 1 and <= 39
            && owner.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            && char.IsAsciiLetterOrDigit(owner[0])
            && char.IsAsciiLetterOrDigit(owner[^1]);
        var repoOk = repo.Length is >= 1 and <= 100
            && repo.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
            && repo is not ("." or "..")
            && !repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
        return ownerOk && repoOk ? $"{owner}/{repo}" : null;
    }

    /// <summary>
    /// A whole document made safe, or the reason it is not one. The reason
    /// names the field, never the value: it goes back over the wire and
    /// into the editor's status line, and neither needs the document quoted
    /// at them. This is the one gate — the codec, the store and the editor's
    /// save all come through here, so nothing invalid is stored however it
    /// arrived.
    /// </summary>
    public static bool TryValidate(
        PanelConfigDocument? document, out PanelConfigDocument? safe, out string? error)
    {
        safe = null;
        error = null;
        if (document is null)
        {
            error = "There is no panel config in that document.";
            return false;
        }

        if (CleanName(document.Name) is not { } name)
        {
            error = "The deck name must be a first name of at most 30 characters.";
            return false;
        }

        var pages = new List<PageLayout>();
        foreach (var page in new[] { PanelPage.System, PanelPage.Home, PanelPage.Controls })
        {
            if (PanelLayoutRules.ValidPage(document.Layout.Page(page).Tiles) is not { } valid)
            {
                error = $"The {page} page is not a layout this panel can show.";
                return false;
            }

            pages.Add(valid);
        }

        if (ValidSettings(document.Settings) is not { } settings)
        {
            error = "The settings are not choices this panel offers.";
            return false;
        }

        safe = new PanelConfigDocument(
            name, new PanelLayouts(pages[0], pages[1], pages[2]), settings);
        return true;
    }

    private static PanelSettings? ValidSettings(PanelSettings settings)
    {
        var custom = settings.CustomAccent is null ? null : CleanColour(settings.CustomAccent);
        if (!IdleDimChoices.Contains(settings.IdleDimMinutes)
            || !PanelLayoutRules.IsFixedSelection(settings.ControlIds, PanelLayoutRules.ControlCount)
            || !PanelLayoutRules.IsFixedSelection(settings.HomeShortcutIds, PanelLayoutRules.ShortcutCount)
            || CleanGithubRepo(settings.GithubRepo) is not { } repo
            || !Accents.Contains(settings.Accent)
            || (settings.CustomAccent is not null && custom is null)
            || !Themes.Contains(settings.Theme)
            || !CardCorners.Contains(settings.CardCorners)
            || !TextSizes.Contains(settings.TextSize)
            || !StartPages.Contains(settings.StartPage)
            || !IdleDimLevels.Contains(settings.IdleDimLevel)
            || !AlertThresholds.Contains(settings.AlertThreshold)
            || CleanColour(settings.WarningColour) is not { } warning
            || CleanColour(settings.CriticalColour) is not { } critical)
        {
            return null;
        }

        return settings with
        {
            ControlIds = [.. settings.ControlIds],
            HomeShortcutIds = [.. settings.HomeShortcutIds],
            GithubRepo = repo,
            CustomAccent = custom,
            WarningColour = warning,
            CriticalColour = critical,
        };
    }
}

/// <summary>
/// The synced document as JSON, strictly. Unknown fields are refused at
/// every level, duplicates too, and every value must be the type the
/// protocol says — a string where a number belongs, a fraction where a
/// cell belongs, a number where a boolean belongs are all a 400 rather
/// than a coercion. Refusing the unknown rather than ignoring it is what
/// keeps an edit honest: a field this agent does not understand is never
/// silently dropped by a round trip through the PC, and a newer phone
/// learns at once that this agent is older than its document.
///
/// Optional tile fields may be absent or null, which mean the same "not
/// set"; <c>customAccent</c> likewise. Everything else is required. The
/// shape is checked here and the meaning in
/// <see cref="PanelConfigRules.TryValidate"/>, so the editor's own document
/// and the phone's pass the same gate.
/// </summary>
public static class PanelConfigCodec
{
    private static readonly IReadOnlyDictionary<TileKind, string> KindNames =
        new Dictionary<TileKind, string>
        {
            [TileKind.Clock] = "CLOCK",
            [TileKind.Cpu] = "CPU",
            [TileKind.Memory] = "MEMORY",
            [TileKind.Network] = "NETWORK",
            [TileKind.Media] = "MEDIA",
            [TileKind.Shortcuts] = "SHORTCUTS",
            [TileKind.Volume] = "VOLUME",
            [TileKind.CpuHistory] = "CPU_HISTORY",
            [TileKind.SystemMemory] = "SYSTEM_MEMORY",
            [TileKind.Storage] = "STORAGE",
            [TileKind.SystemNetwork] = "SYSTEM_NETWORK",
            [TileKind.Processes] = "PROCESSES",
            [TileKind.Action] = "ACTION",
            [TileKind.Stat] = "STAT",
            [TileKind.Note] = "NOTE",
            [TileKind.PcApp] = "PC_APP",
            [TileKind.Command] = "COMMAND",
        };

    private static readonly IReadOnlyDictionary<StatMetric, string> MetricNames =
        new Dictionary<StatMetric, string>
        {
            [StatMetric.Cpu] = "CPU",
            [StatMetric.Memory] = "MEMORY",
            [StatMetric.Network] = "NETWORK",
            [StatMetric.Ping] = "PING",
            [StatMetric.Battery] = "BATTERY",
            [StatMetric.Uptime] = "UPTIME",
            [StatMetric.Drive] = "DRIVE",
        };

    private static readonly IReadOnlyDictionary<StatStyle, string> StyleNames =
        new Dictionary<StatStyle, string>
        {
            [StatStyle.Number] = "NUMBER",
            [StatStyle.Meter] = "METER",
            [StatStyle.Graph] = "GRAPH",
        };

    private sealed class Invalid(string message) : Exception(message);

    /// <summary>One document from its JSON, validated whole, or the reason
    /// it was refused.</summary>
    public static bool TryParse(
        JsonElement element, out PanelConfigDocument? document, out string? error)
    {
        document = null;
        try
        {
            var parsed = ParseDocument(element);
            return PanelConfigRules.TryValidate(parsed, out document, out error);
        }
        catch (Invalid ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>A <c>PUT /api/v1/panel-config</c> body: the revision the
    /// phone based its document on, and the document, nothing else.</summary>
    public static bool TryParsePut(
        JsonElement element, out long baseRevision, out PanelConfigDocument? document,
        out string? error)
    {
        baseRevision = 0;
        document = null;
        try
        {
            var body = Fields(element, "The request", "baseRevision", "config");
            baseRevision = Revision(Required(body, "baseRevision", "The request"));
            return TryParse(Required(body, "config", "The request"), out document, out error);
        }
        catch (Invalid ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>A <c>POST /api/v1/panel-config/ack</c> body: one revision,
    /// the pending one the phone applied.</summary>
    public static bool TryParseAck(JsonElement element, out long revision, out string? error)
    {
        revision = 0;
        error = null;
        try
        {
            var body = Fields(element, "The request", "revision");
            revision = Revision(Required(body, "revision", "The request"));
            return true;
        }
        catch (Invalid ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static JsonObject ToJson(PanelConfigDocument document) => new()
    {
        ["version"] = PanelConfigRules.Version,
        ["name"] = document.Name,
        ["layout"] = new JsonObject
        {
            ["version"] = PanelLayoutRules.Version,
            ["pages"] = new JsonObject
            {
                ["system"] = PageJson(document.Layout.System),
                ["home"] = PageJson(document.Layout.Home),
                ["controls"] = PageJson(document.Layout.Controls),
            },
        },
        ["settings"] = SettingsJson(document.Settings),
    };

    private static JsonArray PageJson(PageLayout layout)
    {
        var tiles = new JsonArray();
        foreach (var tile in layout.Tiles)
        {
            var config = tile.Config;
            var item = new JsonObject
            {
                ["id"] = tile.Id,
                ["kind"] = KindNames[tile.Kind],
                ["column"] = tile.Rect.Column,
                ["row"] = tile.Rect.Row,
                ["width"] = tile.Rect.Width,
                ["height"] = tile.Rect.Height,
            };
            void Put(string name, string? value)
            {
                if (value is not null)
                {
                    item[name] = value;
                }
            }

            Put("actionId", config.ActionId);
            Put("label", config.Label);
            Put("icon", config.Icon);
            Put("logoId", config.LogoId);
            Put("stat", config.Stat is { } metric ? MetricNames[metric] : null);
            Put("style", config.Style is { } style ? StyleNames[style] : null);
            Put("drive", config.Drive);
            Put("note", config.Note);
            Put("appId", config.AppId);
            Put("appLabel", config.AppLabel);
            Put("commandId", config.CommandId);
            Put("commandLabel", config.CommandLabel);
            Put("commandDetail", config.CommandDetail);
            if (config.ShortcutIds.Count > 0)
            {
                item["shortcutIds"] = Strings(config.ShortcutIds);
            }

            Put("titleOverride", config.TitleOverride);
            Put("subtitleOverride", config.SubtitleOverride);
            if (config.ShortcutLabels.Count > 0)
            {
                item["shortcutLabels"] = Strings(config.ShortcutLabels);
            }

            tiles.Add(item);
        }

        return tiles;
    }

    private static JsonObject SettingsJson(PanelSettings settings) => new()
    {
        ["idleDimMinutes"] = settings.IdleDimMinutes,
        ["use24HourClock"] = settings.Use24HourClock,
        ["showClockSeconds"] = settings.ShowClockSeconds,
        ["controlIds"] = Strings(settings.ControlIds),
        ["homeShortcutIds"] = Strings(settings.HomeShortcutIds),
        ["githubRepo"] = settings.GithubRepo,
        ["accent"] = settings.Accent,
        ["customAccent"] = settings.CustomAccent,
        ["theme"] = settings.Theme,
        ["cardCorners"] = settings.CardCorners,
        ["textSize"] = settings.TextSize,
        ["startPage"] = settings.StartPage,
        ["showHeaderBattery"] = settings.ShowHeaderBattery,
        ["showHeaderPcName"] = settings.ShowHeaderPcName,
        ["showHeaderConnection"] = settings.ShowHeaderConnection,
        ["idleDimLevel"] = settings.IdleDimLevel,
        ["alertThreshold"] = settings.AlertThreshold,
        ["showClockDate"] = settings.ShowClockDate,
        ["showGitHubCi"] = settings.ShowGitHubCi,
        ["warningColour"] = settings.WarningColour,
        ["criticalColour"] = settings.CriticalColour,
    };

    private static JsonArray Strings(IReadOnlyList<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(value);
        }

        return array;
    }

    private static PanelConfigDocument ParseDocument(JsonElement element)
    {
        var root = Fields(element, "The panel config", "version", "name", "layout", "settings");
        if (Int(Required(root, "version", "The panel config"), "version")
            != PanelConfigRules.Version)
        {
            throw new Invalid("That panel config version is not one this agent knows.");
        }

        var layout = Fields(
            Required(root, "layout", "The panel config"), "The layout", "version", "pages");
        if (Int(Required(layout, "version", "The layout"), "layout.version")
            != PanelLayoutRules.Version)
        {
            throw new Invalid("That layout version is not one this agent knows.");
        }

        var pages = Fields(
            Required(layout, "pages", "The layout"), "The layout pages",
            "system", "home", "controls");
        return new PanelConfigDocument(
            Text(Required(root, "name", "The panel config"), "name"),
            new PanelLayouts(
                ParsePage(Required(pages, "system", "The layout pages"), "system"),
                ParsePage(Required(pages, "home", "The layout pages"), "home"),
                ParsePage(Required(pages, "controls", "The layout pages"), "controls")),
            ParseSettings(Required(root, "settings", "The panel config")));
    }

    private static PageLayout ParsePage(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > PanelLayoutRules.MaxTilesPerPage)
        {
            throw new Invalid($"The {name} page must be a list of at most 32 tiles.");
        }

        return new PageLayout(element.EnumerateArray().Select(ParseTile).ToList());
    }

    private static PanelTile ParseTile(JsonElement element)
    {
        var tile = Fields(
            element, "A tile",
            "id", "kind", "column", "row", "width", "height", "actionId", "label",
            "icon", "logoId", "stat", "style", "drive", "note", "appId", "appLabel",
            "commandId", "commandLabel", "commandDetail",
            "shortcutIds", "titleOverride", "subtitleOverride", "shortcutLabels");
        return new PanelTile(
            Text(Required(tile, "id", "A tile"), "id"),
            Choice(KindNames, Text(Required(tile, "kind", "A tile"), "kind"), "kind"),
            new GridRect(
                Int(Required(tile, "column", "A tile"), "column"),
                Int(Required(tile, "row", "A tile"), "row"),
                Int(Required(tile, "width", "A tile"), "width"),
                Int(Required(tile, "height", "A tile"), "height")),
            new TileConfig
            {
                ActionId = OptionalText(tile, "actionId"),
                Label = OptionalText(tile, "label"),
                Icon = OptionalText(tile, "icon"),
                LogoId = OptionalText(tile, "logoId"),
                Stat = OptionalText(tile, "stat") is { } metric
                    ? Choice(MetricNames, metric, "stat")
                    : null,
                Style = OptionalText(tile, "style") is { } style
                    ? Choice(StyleNames, style, "style")
                    : null,
                Drive = OptionalText(tile, "drive"),
                Note = OptionalText(tile, "note"),
                AppId = OptionalText(tile, "appId"),
                AppLabel = OptionalText(tile, "appLabel"),
                CommandId = OptionalText(tile, "commandId"),
                CommandLabel = OptionalText(tile, "commandLabel"),
                CommandDetail = OptionalText(tile, "commandDetail"),
                ShortcutIds = OptionalStrings(tile, "shortcutIds"),
                TitleOverride = OptionalText(tile, "titleOverride"),
                SubtitleOverride = OptionalText(tile, "subtitleOverride"),
                ShortcutLabels = OptionalStrings(tile, "shortcutLabels"),
            });
    }

    private static PanelSettings ParseSettings(JsonElement element)
    {
        var s = Fields(
            element, "The settings",
            "idleDimMinutes", "use24HourClock", "showClockSeconds", "controlIds",
            "homeShortcutIds", "githubRepo", "accent", "customAccent", "theme",
            "cardCorners", "textSize", "startPage", "showHeaderBattery",
            "showHeaderPcName", "showHeaderConnection", "idleDimLevel",
            "alertThreshold", "showClockDate", "showGitHubCi", "warningColour",
            "criticalColour");
        string Word(string name) => Text(Required(s, name, "The settings"), name);
        bool Flag(string name) => Bool(Required(s, name, "The settings"), name);
        return new PanelSettings
        {
            IdleDimMinutes = Int(Required(s, "idleDimMinutes", "The settings"), "idleDimMinutes"),
            Use24HourClock = Flag("use24HourClock"),
            ShowClockSeconds = Flag("showClockSeconds"),
            ControlIds = StringList(Required(s, "controlIds", "The settings"), "controlIds"),
            HomeShortcutIds = StringList(
                Required(s, "homeShortcutIds", "The settings"), "homeShortcutIds"),
            GithubRepo = Word("githubRepo"),
            Accent = Word("accent"),
            CustomAccent = OptionalText(s, "customAccent"),
            Theme = Word("theme"),
            CardCorners = Word("cardCorners"),
            TextSize = Word("textSize"),
            StartPage = Word("startPage"),
            ShowHeaderBattery = Flag("showHeaderBattery"),
            ShowHeaderPcName = Flag("showHeaderPcName"),
            ShowHeaderConnection = Flag("showHeaderConnection"),
            IdleDimLevel = Word("idleDimLevel"),
            AlertThreshold = Word("alertThreshold"),
            ShowClockDate = Flag("showClockDate"),
            ShowGitHubCi = Flag("showGitHubCi"),
            WarningColour = Word("warningColour"),
            CriticalColour = Word("criticalColour"),
        };
    }

    /// <summary>An object's fields, when it is an object carrying only the
    /// allowed names, each once.</summary>
    private static Dictionary<string, JsonElement> Fields(
        JsonElement element, string what, params string[] allowed)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new Invalid($"{what} must be an object.");
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
            {
                throw new Invalid($"{what} carries a field this agent does not know.");
            }

            if (!fields.TryAdd(property.Name, property.Value))
            {
                throw new Invalid($"{what} carries the same field twice.");
            }
        }

        return fields;
    }

    private static JsonElement Required(
        Dictionary<string, JsonElement> fields, string name, string what) =>
        fields.TryGetValue(name, out var value)
            ? value
            : throw new Invalid($"{what} is missing {name}.");

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.String
            ? element.GetString()!
            : throw new Invalid($"{name} must be text.");

    private static string? OptionalText(Dictionary<string, JsonElement> fields, string name) =>
        !fields.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null
            ? null
            : Text(value, name);

    private static bool Bool(JsonElement element, string name) => element.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new Invalid($"{name} must be true or false."),
    };

    private static int Int(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value)
            ? value
            : throw new Invalid($"{name} must be a whole number.");

    private static long Revision(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number
        && element.TryGetInt64(out var value) && value >= 0
            ? value
            : throw new Invalid("A revision must be a whole number, 0 or more.");

    private static IReadOnlyList<string> StringList(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > 32)
        {
            throw new Invalid($"{name} must be a short list of text.");
        }

        return element.EnumerateArray().Select(item => Text(item, name)).ToList();
    }

    private static IReadOnlyList<string> OptionalStrings(
        Dictionary<string, JsonElement> fields, string name) =>
        !fields.TryGetValue(name, out var value) || value.ValueKind == JsonValueKind.Null
            ? []
            : StringList(value, name);

    private static T Choice<T>(IReadOnlyDictionary<T, string> names, string raw, string name)
        where T : notnull
    {
        foreach (var (key, value) in names)
        {
            if (value == raw)
            {
                return key;
            }
        }

        throw new Invalid($"{name} is not a choice this panel offers.");
    }
}
