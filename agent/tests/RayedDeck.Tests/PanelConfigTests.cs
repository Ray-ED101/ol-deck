using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The synced document at the boundary: one rich real document
/// round trips whole, and everything a phone running these rules would
/// never send is refused rather than coerced, dropped or guessed at.</summary>
public class PanelConfigTests
{
    internal const string LogoId = "0123456789abcdef0123456789abcdef";
    internal const string AppId = "fedcba9876543210fedcba9876543210";

    /// <summary>Every tile kind of config, overrides, a phone logo, blank
    /// shortcut labels and non-default settings, valid whole.</summary>
    internal static PanelConfigDocument Rich() => new(
        "Rayed",
        new PanelLayouts(
            new PageLayout(
            [
                new("system.cpu-history", TileKind.CpuHistory, new(0, 0, 32, 13)),
                new("system.storage", TileKind.Storage, new(0, 13, 18, 11),
                    new TileConfig { TitleOverride = "Disks" }),
            ]),
            new PageLayout(
            [
                new("home.clock", TileKind.Clock, new(0, 0, 14, 13),
                    new TileConfig { TitleOverride = "Dhaka", SubtitleOverride = "Home" }),
                new("home.shortcuts", TileKind.Shortcuts, new(14, 0, 11, 11),
                    new TileConfig
                    {
                        ShortcutIds = ["chrome", "vscode", "files", "lock-pc"],
                        ShortcutLabels = ["Web", "", "Docs"],
                    }),
                new("home.action", TileKind.Action, new(25, 0, 12, 12),
                    new TileConfig
                    {
                        ActionId = "premiere",
                        Label = "Edit",
                        Icon = "FILM",
                        LogoId = LogoId,
                    }),
                new("home.app", TileKind.PcApp, new(37, 0, 11, 12),
                    new TileConfig { AppId = AppId, AppLabel = "OBS Studio", LogoId = LogoId }),
                new("home.note", TileKind.Note, new(0, 13, 12, 11),
                    new TileConfig { Note = "one\ntwo" }),
                new("home.stat", TileKind.Stat, new(12, 13, 11, 11),
                    new TileConfig
                    {
                        Stat = StatMetric.Drive,
                        Style = StatStyle.Meter,
                        Drive = "C:",
                    }),
            ]),
            new PageLayout(
            [
                new("controls.0", TileKind.Action, new(0, 0, 12, 12),
                    new TileConfig { ActionId = "chrome" }),
                new("controls.ping", TileKind.Stat, new(12, 0, 11, 11),
                    new TileConfig { Stat = StatMetric.Ping, Style = StatStyle.Number }),
            ])),
        new PanelSettings
        {
            IdleDimMinutes = 10,
            Use24HourClock = true,
            GithubRepo = "Ray-ED101/ol-deck",
            Accent = "PINK",
            CustomAccent = "#12ABEF",
            Theme = "SOFT_DARK",
            CardCorners = "ROUND",
            TextSize = "LARGE",
            StartPage = "SYSTEM",
            ShowHeaderBattery = false,
            IdleDimLevel = "VERY_DARK",
            AlertThreshold = "NINETY_FIVE",
            WarningColour = "#FFAA00",
            CriticalColour = "#FF0000",
        });

    private static bool Parse(JsonNode node, out PanelConfigDocument? document)
    {
        using var json = JsonDocument.Parse(node.ToJsonString());
        return PanelConfigCodec.TryParse(json.RootElement, out document, out _);
    }

    private static JsonObject RichJson() => PanelConfigCodec.ToJson(Rich());

    private static JsonObject Tile(JsonObject root, string page, int index) =>
        root["layout"]!["pages"]![page]![index]!.AsObject();

    [Fact]
    public void ARichDocumentRoundTripsWhole()
    {
        Assert.True(Parse(RichJson(), out var parsed));
        // Compared as JSON, so lists and every optional field count: the
        // phone logo ids, the icon name, the blank shortcut labels and the
        // custom accent all survive a PC round trip untouched.
        Assert.Equal(RichJson().ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal(LogoId, parsed!.Layout.Home.Tile("home.app")!.Config.LogoId);
        Assert.Equal(["Web", "", "Docs"],
            parsed.Layout.Home.Tile("home.shortcuts")!.Config.ShortcutLabels);
    }

    [Fact]
    public void TheWireShapeIsTheSharedProtocol()
    {
        var json = PanelConfigCodec.ToJson(
            Rich() with { Settings = Rich().Settings with { CustomAccent = null } });
        Assert.Equal(1, json["version"]!.GetValue<int>());
        Assert.Equal("Rayed", json["name"]!.GetValue<string>());
        Assert.Equal(1, json["layout"]!["version"]!.GetValue<int>());
        Assert.NotNull(json["layout"]!["pages"]!["system"]);
        // customAccent is present and null, not missing; a tile carries
        // only the fields its kind uses.
        Assert.True(json["settings"]!.AsObject().ContainsKey("customAccent"));
        Assert.Null(json["settings"]!["customAccent"]);
        Assert.Equal("CLOCK", Tile(json, "home", 0)["kind"]!.GetValue<string>());
        Assert.False(Tile(json, "home", 0).ContainsKey("actionId"));
        Assert.Equal("PC_APP", Tile(json, "home", 3)["kind"]!.GetValue<string>());
        // An absent customAccent reads as null too, for a writer whose
        // JSON drops nulls.
        json["settings"]!.AsObject().Remove("customAccent");
        Assert.True(Parse(json, out var parsed));
        Assert.Null(parsed!.Settings.CustomAccent);
    }

    [Fact]
    public void UnknownDuplicateAndMistypedFieldsAreRefused()
    {
        var unknown = RichJson();
        unknown["wallpaper"] = "pretty";
        Assert.False(Parse(unknown, out _));

        var unknownTile = RichJson();
        Tile(unknownTile, "home", 0)["command"] = "calc";
        Assert.False(Parse(unknownTile, out _));

        var unknownSetting = RichJson();
        unknownSetting["settings"]!["gpu"] = true;
        Assert.False(Parse(unknownSetting, out _));

        // A duplicate needs raw text; a node cannot hold one.
        var raw = RichJson().ToJsonString().Replace(
            "\"name\":\"Rayed\"", "\"name\":\"Rayed\",\"name\":\"Other\"");
        using (var json = JsonDocument.Parse(raw))
        {
            Assert.False(PanelConfigCodec.TryParse(json.RootElement, out _, out _));
        }

        var stringCell = RichJson();
        Tile(stringCell, "home", 0)["column"] = "0";
        Assert.False(Parse(stringCell, out _));

        var fraction = RichJson();
        Tile(fraction, "home", 0)["width"] = 14.5;
        Assert.False(Parse(fraction, out _));

        var numericFlag = RichJson();
        numericFlag["settings"]!["showClockDate"] = 1;
        Assert.False(Parse(numericFlag, out _));

        var missing = RichJson();
        missing["settings"]!.AsObject().Remove("theme");
        Assert.False(Parse(missing, out _));

        var future = RichJson();
        future["version"] = 2;
        Assert.False(Parse(future, out _));
    }

    [Theory]
    [InlineData("accent", "TEAL")]
    [InlineData("theme", "soft_dark")]
    [InlineData("startPage", "SETTINGS")]
    [InlineData("alertThreshold", "NINETY_NINE")]
    [InlineData("warningColour", "orange")]
    [InlineData("warningColour", "#FFF")]
    [InlineData("criticalColour", "#80FF0000")]
    [InlineData("customAccent", "12ABEF")]
    [InlineData("githubRepo", "https://github.com/Ray-ED101/ol-deck")]
    [InlineData("githubRepo", "Ray-ED101/ol-deck.git")]
    [InlineData("githubRepo", "-bad/repo")]
    public void SettingsOutsideThePhonesChoicesAreRefused(string field, string value)
    {
        var json = RichJson();
        json["settings"]![field] = value;
        Assert.False(Parse(json, out _));
    }

    [Fact]
    public void SettingsSelectionsAndBoundsAreExact()
    {
        var dim = RichJson();
        dim["settings"]!["idleDimMinutes"] = 7;
        Assert.False(Parse(dim, out _));

        var shortControls = RichJson();
        shortControls["settings"]!["controlIds"] = new JsonArray("chrome", "files");
        Assert.False(Parse(shortControls, out _));

        var repeated = RichJson();
        repeated["settings"]!["homeShortcutIds"] =
            new JsonArray("chrome", "chrome", "files", "lock-pc");
        Assert.False(Parse(repeated, out _));

        var mediaKey = RichJson();
        mediaKey["settings"]!["homeShortcutIds"] =
            new JsonArray("chrome", "media-next", "files", "lock-pc");
        Assert.False(Parse(mediaKey, out _));

        // Colours normalise to the one spelling; a blank repo is the CI
        // line off, which is how the panel ships.
        var lower = RichJson();
        lower["settings"]!["warningColour"] = "#ffaa00";
        lower["settings"]!["githubRepo"] = "";
        Assert.True(Parse(lower, out var parsed));
        Assert.Equal("#FFAA00", parsed!.Settings.WarningColour);
    }

    [Fact]
    public void TileDocumentsAreRefusedForThePhoneReasons()
    {
        void Refused(Action<JsonObject> change)
        {
            var json = RichJson();
            change(json);
            Assert.False(Parse(json, out _));
        }

        Refused(j => Tile(j, "home", 0)["kind"] = "FAN_SPEED");
        Refused(j => Tile(j, "controls", 0)["actionId"] = @"C:\Windows\cmd.exe");
        Refused(j => Tile(j, "controls", 0)["actionId"] = "shutdown");
        Refused(j => Tile(j, "home", 3)["appId"] = AppId.ToUpperInvariant());
        Refused(j => Tile(j, "home", 2)["icon"] = "SKULL");
        Refused(j => Tile(j, "home", 0)["titleOverride"] = new string('x', 33));
        Refused(j => Tile(j, "home", 0)["subtitleOverride"] = new string('x', 49));
        Refused(j => Tile(j, "home", 4)["note"] = new string('x', 141));
        Refused(j => Tile(j, "home", 1)["shortcutLabels"] =
            new JsonArray("a", "b", "c", "d", "e"));
        Refused(j => Tile(j, "home", 1)["shortcutLabels"] =
            new JsonArray(new string('x', 25)));
        Refused(j => Tile(j, "home", 1)["shortcutIds"] = new JsonArray("chrome", "files"));
        Refused(j => Tile(j, "home", 0)["column"] = 40); // off the grid
        Refused(j => Tile(j, "home", 5)["style"] = "GRAPH"); // a drive has no history
        Refused(j => j["name"] = "12345");
        Refused(j => j["name"] = new string('n', 31));
    }

    [Fact]
    public void RequestBodiesAreStrictAndSmall()
    {
        var put = new JsonObject
        {
            ["baseRevision"] = 3,
            ["config"] = RichJson(),
        };
        using (var json = JsonDocument.Parse(put.ToJsonString()))
        {
            Assert.True(PanelConfigCodec.TryParsePut(
                json.RootElement, out var revision, out var document, out _));
            Assert.Equal(3, revision);
            Assert.Equal("Rayed", document!.Name);
        }

        put["deviceId"] = "whatever-the-phone-claims";
        using (var json = JsonDocument.Parse(put.ToJsonString()))
        {
            // Identity comes from the token; a body naming a device is not
            // a body this protocol has.
            Assert.False(PanelConfigCodec.TryParsePut(json.RootElement, out _, out _, out _));
        }

        foreach (var raw in new[]
        {
            """{"revision":"2"}""", """{"revision":2.5}""", """{"revision":-1}""",
            """{"revision":2,"extra":true}""", "{}", "[]",
        })
        {
            using var json = JsonDocument.Parse(raw);
            Assert.False(PanelConfigCodec.TryParseAck(json.RootElement, out _, out _));
        }

        using var good = JsonDocument.Parse("""{"revision":2}""");
        Assert.True(PanelConfigCodec.TryParseAck(good.RootElement, out var ack, out _));
        Assert.Equal(2, ack);
        Assert.Equal(1024 * 1024, PanelConfigRules.MaxPayloadBytes);
    }

    [Fact]
    public void NamesColoursAndReposFollowThePhone()
    {
        Assert.Equal("Rayed", PanelConfigRules.CleanName("  Rayed "));
        Assert.Equal("রায়েদ", PanelConfigRules.CleanName("রায়েদ"));
        Assert.Null(PanelConfigRules.CleanName("123"));
        Assert.Null(PanelConfigRules.CleanName("a\u0001b"));
        Assert.Equal("#12ABEF", PanelConfigRules.ParseTypedColour("12abef"));
        Assert.Equal("#12ABEF", PanelConfigRules.ParseTypedColour(" #12ABEF "));
        Assert.Null(PanelConfigRules.ParseTypedColour("#12AB"));
        Assert.Equal("", PanelConfigRules.CleanGithubRepo("  "));
        Assert.Equal("Ray-ED101/ol-deck", PanelConfigRules.CleanGithubRepo("Ray-ED101/ol-deck"));
        Assert.Null(PanelConfigRules.CleanGithubRepo("owner/repo/extra"));
        Assert.Equal("#2997FF", PanelConfigRules.EffectiveAccent(new PanelSettings()));
        Assert.Equal("#12ABEF", PanelConfigRules.EffectiveAccent(Rich().Settings));
    }

    /// <summary>Cards roaming and repeating, as the editors now write
    /// them: Clocks and a Volume on System, both Memory and both Network
    /// cards and two Shortcuts cards on Home, System cards and the same
    /// PC app and command twice on Controls, and a note whose raw
    /// markers must survive.</summary>
    internal static PanelConfigDocument Duplicates()
    {
        static PanelTile At(TileKind kind, string id, int column, int row) =>
            PanelLayoutTests.Sample(kind, id, column, row);
        return new PanelConfigDocument(
            "Rayed",
            new PanelLayouts(
                new PageLayout(
                [
                    At(TileKind.Clock, "clock.one", 0, 0) with
                    {
                        Config = new TileConfig { TitleOverride = "Desk" },
                    },
                    At(TileKind.Clock, "clock.two", 10, 0),
                    At(TileKind.Volume, "volume", 20, 0),
                    At(TileKind.Note, "note", 30, 0) with
                    {
                        Config = new TileConfig { Note = "- water\n- stretch\nplain\n\n-x" },
                    },
                ]),
                new PageLayout(
                [
                    At(TileKind.SystemMemory, "memory.detailed", 0, 0),
                    At(TileKind.Memory, "memory", 10, 0),
                    At(TileKind.SystemNetwork, "network.large", 18, 0),
                    At(TileKind.Network, "network", 28, 0),
                    At(TileKind.Shortcuts, "shortcuts.one", 0, 10),
                    At(TileKind.Shortcuts, "shortcuts.two", 10, 10) with
                    {
                        Config = new TileConfig
                        {
                            ShortcutIds = ["brave", "notepad", "calculator", "sleep-pc"],
                            ShortcutLabels = ["Web"],
                        },
                    },
                ]),
                new PageLayout(
                [
                    At(TileKind.CpuHistory, "history", 0, 0),
                    At(TileKind.Processes, "processes", 16, 0),
                    At(TileKind.Storage, "storage", 29, 0),
                    At(TileKind.PcApp, "app.one", 0, 10),
                    At(TileKind.PcApp, "app.two", 8, 10),
                    At(TileKind.Command, "command.one", 16, 10),
                    At(TileKind.Command, "command.two", 24, 10),
                ])),
            new PanelSettings());
    }

    [Fact]
    public void DuplicatesAndCrossPageCardsRoundTripWhole()
    {
        var json = PanelConfigCodec.ToJson(Duplicates());
        // The shape and versions are the ones already on the wire: a
        // duplicate is one more ordinary tile, not a new protocol.
        Assert.Equal(1, json["version"]!.GetValue<int>());
        Assert.Equal(1, json["layout"]!["version"]!.GetValue<int>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal(2, parsed!.Layout.System.Tiles.Count(t => t.Kind == TileKind.Clock));
        Assert.Equal("Desk", PanelLayoutRules.Title(parsed.Layout.System.Tile("clock.one")!));
        Assert.Equal("Clock", PanelLayoutRules.Title(parsed.Layout.System.Tile("clock.two")!));
        Assert.Equal("- water\n- stretch\nplain\n\n-x",
            parsed.Layout.System.Tile("note")!.Config.Note);
        Assert.Equal("brave",
            parsed.Layout.Home.Tile("shortcuts.two")!.Config.ShortcutIds[0]);
        Assert.Equal(2, parsed.Layout.Controls.Tiles.Count(t => t.Config.AppId == AppId));

        // The boundary did not loosen with the pages: an unknown field
        // beside a duplicate, a repeated instance id and two tiles in
        // one place are refused whole.
        var unknown = PanelConfigCodec.ToJson(Duplicates());
        Tile(unknown, "system", 1)["shell"] = "calc";
        Assert.False(Parse(unknown, out _));
        var repeated = PanelConfigCodec.ToJson(Duplicates());
        Tile(repeated, "system", 1)["id"] = "clock.one";
        Assert.False(Parse(repeated, out _));
        var overlapping = PanelConfigCodec.ToJson(Duplicates());
        Tile(overlapping, "system", 1)["column"] = 0;
        Assert.False(Parse(overlapping, out _));
        var smuggled = PanelConfigCodec.ToJson(Duplicates());
        Tile(smuggled, "controls", 5)["commandId"] = "Win+Shift+S";
        Assert.False(Parse(smuggled, out _));
    }

    [Fact]
    public void EightPhysicallyFullPagesAtEveryLimitFitThePayload()
    {
        // The largest document the rules allow, not a typical panel.
        // 18 minimum 8 by 8 tiles a page is the most the 48 by 24 grid
        // holds, and a note carries the most bounded text of any kind
        // that packs that tight, so notes are the worst case; commands,
        // the heaviest other minimum tile (opaque ids, label, detail,
        // icon and logo), are measured beside them so that stays a
        // measured fact rather than an assumption. Every id and text is
        // at its limit in non-ASCII characters the default JSON encoder
        // writes as six-byte \uXXXX — the most any UTF-16 unit can cost,
        // a quote included — the name and repository are at theirs, the
        // settings take their longest choices (false included, a byte
        // longer than true), and the revisions are the longest the store
        // can hold. Both wire sizes are measured: the PUT body this
        // agent caps as it reads, and the GET state carrying the
        // document twice, synced beside pending, under the same bound.
        static string AtLimit(int limit) => new('漢', limit);
        static PanelConfigDocument Document(TileKind kind, Func<TileConfig> config)
        {
            PageLayout Full(int first) => new(Enumerable.Range(0, 18).Select(i =>
                new PanelTile(
                    // A different escaped character per tile, so all 144
                    // ids are unique at the full 64 characters.
                    new string((char)(0x4E00 + first + i), PanelLayoutRules.MaxTileIdLength),
                    kind,
                    new GridRect(i % 6 * 8, i / 6 * 8, 8, 8),
                    config() with
                    {
                        TitleOverride = AtLimit(PanelLayoutRules.MaxTitleOverrideLength),
                        SubtitleOverride = AtLimit(PanelLayoutRules.MaxSubtitleOverrideLength),
                        // The v0.7.1 fields at their fullest too: three
                        // colours, original icon colours, every element
                        // moved as far as the contract allows.
                        ThemeAccent = "#12ABEF",
                        ThemeBackground = "#101820",
                        ThemeText = "#F0F0F0",
                        IconThemed = false,
                        ElementOffsets = PanelLayoutRules.ElementsFor(kind)
                            .Select(id => new ElementOffset(id, -900, 900, 3000, 3000)).ToList(),
                    })).ToList());
            return new PanelConfigDocument(
                AtLimit(PanelConfigRules.MaxNameLength),
                new PanelLayouts(Full(0), Full(18), Full(36))
                {
                    // Five extra pages, longest ids and names, as full
                    // as the core three.
                    ExtraPages = Enumerable.Range(0, 5).Select(i => new ExtraPanelPage(
                        $"page-{new string((char)('a' + i), 24)}",
                        AtLimit(PanelLayoutRules.MaxPageNameLength),
                        Full(54 + i * 18))).ToList(),
                },
                new PanelSettings
                {
                    IdleDimMinutes = 15,
                    Use24HourClock = false,
                    ShowClockSeconds = false,
                    ControlIds =
                    [
                        "task-manager", "mute-volume", "display-off", "calculator",
                        "photoshop", "premiere", "settings", "sleep-pc",
                    ],
                    HomeShortcutIds =
                        ["task-manager", "mute-volume", "display-off", "calculator"],
                    GithubRepo = $"{new string('a', 39)}/{new string('b', 100)}",
                    Accent = "PURPLE",
                    CustomAccent = "#12ABEF",
                    Theme = "OLED_MINIMAL",
                    CardCorners = "DEFAULT",
                    TextSize = "DEFAULT",
                    StartPage = "CONTROLS",
                    StartPageId = $"page-{new string('a', 24)}",
                    ShowHeaderBattery = false,
                    ShowHeaderPcName = false,
                    ShowHeaderConnection = false,
                    IdleDimLevel = "VERY_DARK",
                    AlertThreshold = "NINETY_FIVE",
                    ShowClockDate = false,
                    ShowGitHubCi = false,
                    PageCycleEnabled = false,
                })
            {
                Phone = new PhoneDimensions(6000, 6000, 900),
            };
        }

        static (int Put, int Get) Sizes(PanelConfigDocument document)
        {
            Assert.True(PanelConfigRules.TryValidate(document, out var safe, out var error),
                error ?? string.Empty);
            var pages = safe!.Layout.PageKeys
                .Select(key => safe.Layout.Page(key)).ToList();
            Assert.Equal(8, pages.Count);
            Assert.All(pages, page => Assert.Equal(18, page.Tiles.Count));
            Assert.Equal(144, pages.SelectMany(page => page.Tiles)
                .Select(tile => tile.Id).Distinct().Count());
            var put = new JsonObject
            {
                ["baseRevision"] = long.MaxValue - 1,
                ["config"] = PanelConfigCodec.ToJson(safe),
            }.ToJsonString();
            // The escaping this test exists for, not a relaxed encoder
            // quietly writing three UTF-8 bytes a character.
            Assert.Contains("\\u6F22", put, StringComparison.OrdinalIgnoreCase);
            var get = PanelConfigStore.StateJson(new PanelConfigState(
                long.MaxValue - 1, long.MaxValue, safe, safe)).ToJsonString();
            return (Encoding.UTF8.GetByteCount(put), Encoding.UTF8.GetByteCount(get));
        }

        var notes = Sizes(Document(TileKind.Note, () => new TileConfig
        {
            Note = AtLimit(PanelLayoutRules.MaxNoteLength),
        }));
        var commands = Sizes(Document(TileKind.Command, () => new TileConfig
        {
            CommandId = new string('a', 32),
            CommandLabel = AtLimit(PanelLayoutRules.MaxCommandLabelLength),
            CommandDetail = AtLimit(PanelLayoutRules.MaxCommandDetailLength),
            Icon = "DISPLAY_OFF",
            LogoId = LogoId,
        }));
        Assert.True(notes.Put <= PanelConfigRules.MaxPayloadBytes,
            $"a physically full PUT body is {notes.Put} bytes");
        Assert.True(notes.Get <= PanelConfigRules.MaxPayloadBytes,
            $"a physically full synced-plus-pending GET is {notes.Get} bytes");
        Assert.True(commands.Put <= PanelConfigRules.MaxPayloadBytes,
            $"a physically full command PUT body is {commands.Put} bytes");
        Assert.True(commands.Get <= PanelConfigRules.MaxPayloadBytes,
            $"a physically full command synced-plus-pending GET is {commands.Get} bytes");
        Assert.True(notes.Get > commands.Get,
            $"notes {notes.Get} bytes, commands {commands.Get}: "
            + "notes are no longer the worst case");
    }

    [Fact]
    public void GpuAppVolumeAndTheGpuStatRoundTripByTheirWireNames()
    {
        var document = new PanelConfigDocument(
            "Rayed",
            PanelLayoutRules.Defaults().WithPage(PanelPage.System, new PageLayout(
            [
                new("system.gpu", TileKind.Gpu, new(0, 0, 16, 11),
                    new TileConfig { TitleOverride = "RTX" }),
                new("system.gpu-2", TileKind.Gpu, new(0, 13, 16, 11)),
                new("system.mixer", TileKind.AppVolume, new(16, 0, 20, 13)),
                new("system.gpu-stat", TileKind.Stat, new(36, 0, 11, 11),
                    new TileConfig { Stat = StatMetric.Gpu, Style = StatStyle.Graph }),
            ])),
            new PanelSettings());
        var json = PanelConfigCodec.ToJson(document);
        Assert.Equal("GPU", Tile(json, "system", 0)["kind"]!.GetValue<string>());
        Assert.Equal("GPU", Tile(json, "system", 1)["kind"]!.GetValue<string>());
        Assert.Equal("APP_VOLUME", Tile(json, "system", 2)["kind"]!.GetValue<string>());
        Assert.Equal("GPU", Tile(json, "system", 3)["stat"]!.GetValue<string>());
        Assert.Equal("GRAPH", Tile(json, "system", 3)["style"]!.GetValue<string>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal("RTX",
            PanelLayoutRules.Title(parsed!.Layout.System.Tile("system.gpu")!));

        // An unknown kind or metric refuses the whole document, never
        // the tile alone. That is the codec an older agent already runs,
        // which is why a layout carrying these cards needs v0.7 on both
        // sides: the older side says no to the document instead of
        // silently dropping the new cards from it.
        var futureKind = PanelConfigCodec.ToJson(document);
        Tile(futureKind, "system", 0)["kind"] = "FAN_SPEED";
        Assert.False(Parse(futureKind, out _));
        var futureMetric = PanelConfigCodec.ToJson(document);
        Tile(futureMetric, "system", 3)["stat"] = "TEMPERATURE";
        Assert.False(Parse(futureMetric, out _));
        var lower = PanelConfigCodec.ToJson(document);
        Tile(lower, "system", 2)["kind"] = "app_volume";
        Assert.False(Parse(lower, out _));
    }
}
