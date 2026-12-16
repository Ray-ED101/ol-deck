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

    /// <summary>An extra page to start on, by id. Null, or an id no
    /// extra page has any more, is <see cref="StartPage"/> — validation
    /// clears a start page that was deleted rather than refusing the
    /// panel it was deleted from.</summary>
    public string? StartPageId { get; init; }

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

    /// <summary>Whether swiping past the last page wraps to the
    /// first (and back). Absent in an old document is true, the
    /// behaviour that document was written under.</summary>
    public bool PageCycleEnabled { get; init; } = true;
}

/// <summary>One phone's whole panel as a document: the name in its header,
/// the three pages and the settings. This is the unit the phone and the PC
/// editor trade, whole and revisioned (see <see cref="PanelConfigStore"/>),
/// never a field at a time — so there is no state in which half an edit
/// landed.</summary>
/// <summary>The phone's actual landscape panel viewport, as it reports
/// it, so the PC editor canvas can be that phone's shape rather than a
/// generic one. Absent is unknown, and an invalid present object is
/// treated as absent rather than refusing a whole document.</summary>
public sealed record PhoneDimensions(int WidthPx, int HeightPx, int DensityDpi);

public sealed record PanelConfigDocument(
    string Name, PanelLayouts Layout, PanelSettings Settings)
{
    public PhoneDimensions? Phone { get; init; }
}

/// <summary>The synced document's bounds and choices: the phone's settings
/// and customization rules, mirrored so the agent refuses exactly what the
/// phone would never write.</summary>
public static class PanelConfigRules
{
    public const int Version = 1;

    /// <summary>A config body past this is not read, and the bound both
    /// sides share. It is sized from the largest real document, not a
    /// typical one: eight physically full visible pages, whichever
    /// core and extra pages they are, 18 minimum tiles each
    /// — every bounded text at its limit in characters the default
    /// JSON encoder must escape as \uXXXX, every element moved and
    /// resized, the longest settings, and that document twice over,
    /// synced beside pending, as the GET carries it. That worst case
    /// is tested to fit; 1 MiB is that room and still a hard bound,
    /// counted as a body is read.</summary>
    public const int MaxPayloadBytes = 1024 * 1024;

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

        var deleted = document.Layout.DeletedCorePages;
        if (deleted.Any(key => !PanelLayoutRules.IsCorePageKey(key))
            || deleted.Distinct(StringComparer.Ordinal).Count() != deleted.Count)
        {
            error = "Deleted core pages must be distinct System, Home or Controls keys.";
            return false;
        }

        var coreNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, raw) in document.Layout.CorePageNames)
        {
            if (!PanelLayoutRules.IsCorePageKey(key)
                || !PanelLayoutRules.TryCleanText(
                    raw, PanelLayoutRules.MaxPageNameLength, out var clean)
                || clean is null)
            {
                error = "A core page name is not a name this panel can show.";
                return false;
            }

            coreNames[key] = clean;
        }

        if (document.Layout.ExtraPages.Count > PanelLayoutRules.MaxExtraPages
            || document.Layout.ExtraPages.Select(page => page.Id)
                .Distinct(StringComparer.Ordinal).Count()
                != document.Layout.ExtraPages.Count)
        {
            error = "A panel has at most eight extra pages, each its own.";
            return false;
        }

        var visible = PanelLayoutRules.CorePageKeys.Count - deleted.Count
            + document.Layout.ExtraPages.Count;
        if (visible < PanelLayoutRules.MinPages || visible > PanelLayoutRules.MaxPages)
        {
            error = "A panel has between one and eight visible pages.";
            return false;
        }

        var extras = new List<ExtraPanelPage>();
        foreach (var extra in document.Layout.ExtraPages)
        {
            if (!PanelLayoutRules.IsExtraPageId(extra.Id)
                || !PanelLayoutRules.TryCleanText(
                    extra.Name, PanelLayoutRules.MaxPageNameLength, out var pageName)
                || pageName is null
                || PanelLayoutRules.ValidPage(extra.Layout.Tiles) is not { } valid)
            {
                error = "An extra page is not a page this panel can show.";
                return false;
            }

            extras.Add(new ExtraPanelPage(extra.Id, pageName, valid));
        }

        if (ValidSettings(document.Settings) is not { } settings)
        {
            error = "The settings are not choices this panel offers.";
            return false;
        }

        safe = new PanelConfigDocument(
            name,
            new PanelLayouts(
                deleted.Contains("system") ? new PageLayout([]) : pages[0],
                deleted.Contains("home") ? new PageLayout([]) : pages[1],
                deleted.Contains("controls") ? new PageLayout([]) : pages[2])
            {
                ExtraPages = extras,
                DeletedCorePages = PanelLayoutRules.CorePageKeys
                    .Where(deleted.Contains).ToList(),
                CorePageNames = coreNames,
            },
            // A start page that was deleted falls back to the core
            // start page, cleared here so no side has to remember to.
            settings with
            {
                StartPageId = extras.Any(page => page.Id == settings.StartPageId)
                    ? settings.StartPageId
                    : null,
            })
        {
            Phone = ValidPhone(document.Phone),
        };
        return true;
    }

    /// <summary>Phone dimensions inside the contract's bounds, or null:
    /// width and height 320..6000 px, density 72..900 dpi. Invalid is
    /// absent, never a refused document.</summary>
    public static PhoneDimensions? ValidPhone(PhoneDimensions? phone) =>
        phone is
        {
            WidthPx: >= 320 and <= 6000, HeightPx: >= 320 and <= 6000,
            DensityDpi: >= 72 and <= 900
        }
            ? phone
            : null;

    /// <summary>The dimensions as the editor labels them, "2400x1080 ·
    /// 440dpi", or the honest fallback words.</summary>
    public static string PhoneLabel(PhoneDimensions? phone) =>
        ValidPhone(phone) is { } valid
            ? $"{valid.WidthPx}x{valid.HeightPx} \u00b7 {valid.DensityDpi}dpi"
            : "Phone size unknown \u2014 generic landscape";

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
            [TileKind.Gpu] = "GPU",
            [TileKind.AppVolume] = "APP_VOLUME",
            [TileKind.Action] = "ACTION",
            [TileKind.Stat] = "STAT",
            [TileKind.Note] = "NOTE",
            [TileKind.PcApp] = "PC_APP",
            [TileKind.Command] = "COMMAND",
            [TileKind.Brightness] = "BRIGHTNESS",
            [TileKind.TaskbarApp] = "TASKBAR_APP",
            [TileKind.WindowsControl] = "WINDOWS_CONTROL",
            [TileKind.BrightnessMixer] = "BRIGHTNESS_MIXER",
        };

    private static readonly IReadOnlyDictionary<SliderOrientation, string> OrientationNames =
        new Dictionary<SliderOrientation, string>
        {
            [SliderOrientation.Horizontal] = "HORIZONTAL",
            [SliderOrientation.Vertical] = "VERTICAL",
        };

    private static readonly IReadOnlyDictionary<StatMetric, string> MetricNames =
        new Dictionary<StatMetric, string>
        {
            [StatMetric.Cpu] = "CPU",
            [StatMetric.Gpu] = "GPU",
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

    public static JsonObject ToJson(PanelConfigDocument document)
    {
        var json = new JsonObject
        {
            ["version"] = PanelConfigRules.Version,
            ["name"] = document.Name,
            ["layout"] = LayoutJson(document.Layout),
            ["settings"] = SettingsJson(document.Settings),
        };
        if (PanelConfigRules.ValidPhone(document.Phone) is { } phone)
        {
            json["phone"] = new JsonObject
            {
                ["widthPx"] = phone.WidthPx,
                ["heightPx"] = phone.HeightPx,
                ["densityDpi"] = phone.DensityDpi,
            };
        }

        return json;
    }

    private static JsonObject LayoutJson(PanelLayouts layout)
    {
        var json = new JsonObject
        {
            ["version"] = PanelLayoutRules.Version,
            ["pages"] = new JsonObject
            {
                ["system"] = PageJson(layout.System),
                ["home"] = PageJson(layout.Home),
                ["controls"] = PageJson(layout.Controls),
            },
        };
        if (layout.ExtraPages.Count > 0)
        {
            var extras = new JsonArray();
            foreach (var page in layout.ExtraPages)
            {
                extras.Add(new JsonObject
                {
                    ["id"] = page.Id,
                    ["name"] = page.Name,
                    ["tiles"] = PageJson(page.Layout),
                });
            }

            json["extraPages"] = extras;
        }

        if (layout.DeletedCorePages.Count > 0)
        {
            json["deletedCorePages"] = new JsonArray(
                PanelLayoutRules.CorePageKeys
                    .Where(layout.DeletedCorePages.Contains)
                    .Select(key => (JsonNode)JsonValue.Create(key)).ToArray());
        }

        if (layout.CorePageNames.Count > 0)
        {
            var names = new JsonObject();
            foreach (var key in PanelLayoutRules.CorePageKeys)
            {
                if (layout.CorePageNames.TryGetValue(key, out var name))
                {
                    names[key] = name;
                }
            }

            if (names.Count > 0)
            {
                json["corePageNames"] = names;
            }
        }

        return json;
    }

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
            Put("displayId", config.DisplayId);
            Put("displayLabel", config.DisplayLabel);
            Put("taskbarId", config.TaskbarId);
            Put("taskbarLabel", config.TaskbarLabel);
            Put("controlId", config.ControlId);
            Put("sliderOrientation", config.SliderOrientation is { } orientation
                ? OrientationNames[orientation]
                : null);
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

            Put("themeAccent", PanelConfigRules.CleanColour(config.ThemeAccent));
            Put("themeBackground", PanelConfigRules.CleanColour(config.ThemeBackground));
            Put("themeText", PanelConfigRules.CleanColour(config.ThemeText));
            if (!config.IconThemed)
            {
                item["iconThemed"] = false;
            }

            var shortcutLogos =
                PanelLayoutRules.CanonicalShortcutLogoIds(config.ShortcutLogoIds);
            if (shortcutLogos.Count > 0)
            {
                item["shortcutLogoIds"] = Strings(shortcutLogos);
            }

            var offsets = PanelLayoutRules.CanonicalOffsets(tile.Kind, config.ElementOffsets);
            if (offsets.Count > 0)
            {
                var array = new JsonArray();
                foreach (var offset in offsets)
                {
                    var entry = new JsonObject
                    {
                        ["id"] = offset.Id,
                        ["x"] = offset.X,
                        ["y"] = offset.Y,
                    };
                    // A default scale is absent, as the contract writes
                    // it, so a tile only moved is the document it was.
                    if (offset.ScaleX != PanelLayoutRules.DefaultElementScalePermille)
                    {
                        entry["scaleX"] = offset.ScaleX;
                    }

                    if (offset.ScaleY != PanelLayoutRules.DefaultElementScalePermille)
                    {
                        entry["scaleY"] = offset.ScaleY;
                    }

                    // The absolute pair whole or not at all; the
                    // canonical form above has already said which.
                    if (offset.WidthCellsCenti is { } widthCenti
                        && offset.HeightCellsCenti is { } heightCenti)
                    {
                        entry["widthCellsCenti"] = widthCenti;
                        entry["heightCellsCenti"] = heightCenti;
                    }

                    array.Add(entry);
                }

                item["elementOffsets"] = array;
            }

            tiles.Add(item);
        }

        return tiles;
    }

    private static JsonObject SettingsJson(PanelSettings settings)
    {
        var json = new JsonObject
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
            ["pageCycleEnabled"] = settings.PageCycleEnabled,
        };
        if (settings.StartPageId is not null)
        {
            json["startPageId"] = settings.StartPageId;
        }

        return json;
    }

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
        var root = Fields(
            element, "The panel config", "version", "name", "layout", "settings", "phone");
        if (Int(Required(root, "version", "The panel config"), "version")
            != PanelConfigRules.Version)
        {
            throw new Invalid("That panel config version is not one this agent knows.");
        }

        var layout = Fields(
            Required(root, "layout", "The panel config"), "The layout",
            "version", "pages", "extraPages", "deletedCorePages", "corePageNames");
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
                ParsePage(Required(pages, "controls", "The layout pages"), "controls"))
            {
                ExtraPages = layout.TryGetValue("extraPages", out var extras)
                    ? ParseExtraPages(extras)
                    : [],
                DeletedCorePages = layout.TryGetValue("deletedCorePages", out var deleted)
                    ? ParseDeletedCorePages(deleted)
                    : [],
                CorePageNames = layout.TryGetValue("corePageNames", out var names)
                    ? ParseCorePageNames(names)
                    : new Dictionary<string, string>(StringComparer.Ordinal),
            },
            ParseSettings(Required(root, "settings", "The panel config")))
        {
            Phone = root.TryGetValue("phone", out var phone) ? ParsePhone(phone) : null,
        };
    }

    /// <summary>The optional phone object, tolerant by contract: any
    /// invalid present value — wrong shape, unknown or duplicate field,
    /// mistyped or out-of-bounds number — is absent, never a refused
    /// document.</summary>
    private static PhoneDimensions? ParsePhone(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name is not ("widthPx" or "heightPx" or "densityDpi")
                || !fields.TryAdd(property.Name, property.Value))
            {
                return null;
            }
        }

        static bool Whole(
            Dictionary<string, JsonElement> fields, string name, out int value)
        {
            value = 0;
            return fields.TryGetValue(name, out var element)
                && element.ValueKind == JsonValueKind.Number
                && element.TryGetInt32(out value);
        }

        return Whole(fields, "widthPx", out var width)
            && Whole(fields, "heightPx", out var height)
            && Whole(fields, "densityDpi", out var density)
                ? PanelConfigRules.ValidPhone(new PhoneDimensions(width, height, density))
                : null;
    }

    /// <summary>Deleted core keys, strictly a list of strings;
    /// which keys and duplicates are validation's refusal.</summary>
    private static IReadOnlyList<string> ParseDeletedCorePages(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > PanelLayoutRules.CorePageKeys.Count)
        {
            throw new Invalid("deletedCorePages must be a list of at most three pages.");
        }

        return element.EnumerateArray()
            .Select(item => Text(item, "deletedCorePages")).ToList();
    }

    /// <summary>Core page names, strictly an object whose only keys
    /// are the core pages; Fields refuses an unknown or duplicate
    /// key, and validation applies the extra pages' name rules.</summary>
    private static IReadOnlyDictionary<string, string> ParseCorePageNames(
        JsonElement element)
    {
        var fields = Fields(
            element, "The core page names", "system", "home", "controls");
        return fields.ToDictionary(
            pair => pair.Key,
            pair => Text(pair.Value, $"corePageNames.{pair.Key}"),
            StringComparer.Ordinal);
    }

    /// <summary>The optional extra pages, strictly: at most eight, each
    /// exactly an id, a name and its tiles. Whether the id is an extra
    /// page's, the name fits and the tiles are a page is validation's,
    /// as everywhere.</summary>
    private static IReadOnlyList<ExtraPanelPage> ParseExtraPages(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > PanelLayoutRules.MaxExtraPages)
        {
            throw new Invalid("extraPages must be a list of at most eight pages.");
        }

        return element.EnumerateArray().Select(item =>
        {
            var fields = Fields(item, "An extra page", "id", "name", "tiles");
            return new ExtraPanelPage(
                Text(Required(fields, "id", "An extra page"), "id"),
                Text(Required(fields, "name", "An extra page"), "name"),
                ParsePage(Required(fields, "tiles", "An extra page"), "extra"));
        }).ToList();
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
            "commandId", "commandLabel", "commandDetail", "displayId", "displayLabel",
            "taskbarId", "taskbarLabel", "controlId", "sliderOrientation",
            "shortcutIds", "titleOverride", "subtitleOverride", "shortcutLabels",
            "themeAccent", "themeBackground", "themeText", "iconThemed",
            "shortcutLogoIds", "elementOffsets");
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
                DisplayId = OptionalText(tile, "displayId"),
                DisplayLabel = OptionalText(tile, "displayLabel"),
                TaskbarId = OptionalText(tile, "taskbarId"),
                TaskbarLabel = OptionalText(tile, "taskbarLabel"),
                ControlId = OptionalText(tile, "controlId"),
                SliderOrientation = OptionalText(tile, "sliderOrientation") is { } orientation
                    ? Choice(OrientationNames, orientation, "sliderOrientation")
                    : null,
                ShortcutIds = OptionalStrings(tile, "shortcutIds"),
                TitleOverride = OptionalText(tile, "titleOverride"),
                SubtitleOverride = OptionalText(tile, "subtitleOverride"),
                ShortcutLabels = OptionalStrings(tile, "shortcutLabels"),
                ThemeAccent = OptionalColour(tile, "themeAccent"),
                ThemeBackground = OptionalColour(tile, "themeBackground"),
                ThemeText = OptionalColour(tile, "themeText"),
                IconThemed = !tile.TryGetValue("iconThemed", out var themed)
                    || themed.ValueKind == JsonValueKind.Null
                    || Bool(themed, "iconThemed"),
                ShortcutLogoIds = ParseShortcutLogoIds(tile),
                ElementOffsets = ParseOffsets(tile),
            });
    }

    /// <summary>A tile colour by contract: an invalid present value,
    /// mistyped included, drops to the deck theme and never costs the
    /// page. Validation cleans the string form.</summary>
    private static string? OptionalColour(
        Dictionary<string, JsonElement> fields, string name) =>
        fields.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>At most four written places; an invalid entry is blank
    /// in validation, a mistyped entry included. A longer list or a
    /// non-list is not a document either editor wrote.</summary>
    private static IReadOnlyList<string> ParseShortcutLogoIds(
        Dictionary<string, JsonElement> tile)
    {
        if (!tile.TryGetValue("shortcutLogoIds", out var element)
            || element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > PanelLayoutRules.ShortcutCount)
        {
            throw new Invalid("shortcutLogoIds must be a list of at most four ids.");
        }

        return element.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String
                ? item.GetString()!
                : string.Empty)
            .ToList();
    }

    /// <summary>Element offsets as written: the shape is strict (an
    /// unknown field, a mistyped axis or scale or more than the
    /// contract's twenty-four entries refuses, as everywhere), the
    /// meaning is tolerant in validation (unknown, duplicate,
    /// out-of-range and default entries drop, and a grouped move from
    /// before v0.7.5 expands). An absent or null scale is the default
    /// size.</summary>
    private static IReadOnlyList<ElementOffset> ParseOffsets(
        Dictionary<string, JsonElement> tile)
    {
        if (!tile.TryGetValue("elementOffsets", out var element)
            || element.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (element.ValueKind != JsonValueKind.Array
            || element.GetArrayLength() > PanelLayoutRules.MaxElementOffsets)
        {
            throw new Invalid(
                "elementOffsets must be a list of at most twenty-four offsets.");
        }

        return element.EnumerateArray().Select(item =>
        {
            var fields = Fields(item, "An element offset", "id", "x", "y", "scaleX", "scaleY",
                "widthCellsCenti", "heightCellsCenti");
            int Scale(string name) =>
                !fields.TryGetValue(name, out var value)
                || value.ValueKind == JsonValueKind.Null
                    ? PanelLayoutRules.DefaultElementScalePermille
                    : Int(value, name);
            int? Centi(string name) =>
                !fields.TryGetValue(name, out var value)
                || value.ValueKind == JsonValueKind.Null
                    ? null
                    : Int(value, name);
            return new ElementOffset(
                Text(Required(fields, "id", "An element offset"), "id"),
                Int(Required(fields, "x", "An element offset"), "x"),
                Int(Required(fields, "y", "An element offset"), "y"),
                Scale("scaleX"),
                Scale("scaleY"),
                // Both or neither, inside the page, is validation's
                // tolerant answer: half a size drops the offset whole
                // there, as an out-of-range scale always has.
                Centi("widthCellsCenti"),
                Centi("heightCellsCenti"));
        }).ToList();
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
            "criticalColour", "startPageId", "pageCycleEnabled");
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
            StartPageId = OptionalText(s, "startPageId"),
            ShowHeaderBattery = Flag("showHeaderBattery"),
            ShowHeaderPcName = Flag("showHeaderPcName"),
            ShowHeaderConnection = Flag("showHeaderConnection"),
            IdleDimLevel = Word("idleDimLevel"),
            AlertThreshold = Word("alertThreshold"),
            ShowClockDate = Flag("showClockDate"),
            ShowGitHubCi = Flag("showGitHubCi"),
            WarningColour = Word("warningColour"),
            CriticalColour = Word("criticalColour"),
            // The one optional flag: absent is the old behaviour,
            // present must be a real bool like every other flag.
            PageCycleEnabled = !s.TryGetValue("pageCycleEnabled", out var cycle)
                || Bool(cycle, "pageCycleEnabled"),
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
