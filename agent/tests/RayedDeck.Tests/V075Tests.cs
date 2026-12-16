using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The v0.7.5 shared contract on the agent side, where it is
/// pure: element transforms and the grouped-move migration, the three
/// new kinds, the fixed Windows controls, the strict endpoint bodies,
/// the state additions' wire shape, brightness and temperature rules,
/// and extra pages whole. The Windows calls themselves — WMI, DDC/CI,
/// WASAPI, pinned shortcuts — are not proven by any of this; Linux is
/// not Windows runtime proof, and the real PC is.</summary>
public class V075Tests
{
    private const string Opaque = "0123456789abcdef0123456789abcdef";

    private static bool Parse(JsonNode node, out PanelConfigDocument? document)
    {
        using var json = JsonDocument.Parse(node.ToJsonString());
        return PanelConfigCodec.TryParse(json.RootElement, out document, out _);
    }

    private static PanelConfigDocument Document(PanelTile tile) => new(
        "Rayed",
        PanelLayoutRules.Defaults().WithPage(PanelPage.Home, new PageLayout([tile])),
        new PanelSettings());

    [Fact]
    public void ElementIdsAreTheContractExactlyPerKind()
    {
        Assert.Equal(["title", "value", "date", "detail", "ci"],
            PanelLayoutRules.ElementsFor(TileKind.Clock));
        Assert.Equal(["title", "value", "temperature", "graph", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.Cpu));
        Assert.Equal(["title", "value", "bar", "detail", "extra"],
            PanelLayoutRules.ElementsFor(TileKind.Memory));
        Assert.Equal(["title", "ping", "graph", "down", "up", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.Network));
        Assert.Equal(
            ["title", "artwork", "track", "artist", "subtitle", "progress",
             "previous", "play", "next", "switch"],
            PanelLayoutRules.ElementsFor(TileKind.Media));
        Assert.Equal(["title", "subtitle", "button1", "button2", "button3", "button4"],
            PanelLayoutRules.ElementsFor(TileKind.Shortcuts));
        Assert.Equal(["title", "value", "mute", "detail", "slider", "output", "input"],
            PanelLayoutRules.ElementsFor(TileKind.Volume));
        Assert.Equal(["title", "value", "temperature", "graph"],
            PanelLayoutRules.ElementsFor(TileKind.CpuHistory));
        Assert.Equal(["title", "value", "bar", "detail", "extra"],
            PanelLayoutRules.ElementsFor(TileKind.SystemMemory));
        Assert.Equal(["title", "subtitle", "row1", "row2", "row3", "row4", "more"],
            PanelLayoutRules.ElementsFor(TileKind.Storage));
        Assert.Equal(["title", "ping", "value", "graph", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.SystemNetwork));
        Assert.Equal(
            ["title", "subtitle", "sort", "row1", "row2", "row3", "row4", "row5", "row6"],
            PanelLayoutRules.ElementsFor(TileKind.Processes));
        Assert.Equal(
            ["title", "value", "temperature", "graph", "bar", "barValue", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.Gpu));
        Assert.Equal(
            ["title", "master", "channel1", "channel2", "channel3", "channel4",
             "channel5", "channel6", "channel7", "channel8", "channel9", "paging"],
            PanelLayoutRules.ElementsFor(TileKind.AppVolume));
        foreach (var kind in new[]
                 {
                     TileKind.Action, TileKind.PcApp, TileKind.Command,
                     TileKind.TaskbarApp, TileKind.WindowsControl,
                 })
        {
            Assert.Equal(["icon", "title", "subtitle"], PanelLayoutRules.ElementsFor(kind));
        }

        Assert.Equal(["title", "value", "graph", "bar", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.Stat));
        Assert.Equal(["title", "body"], PanelLayoutRules.ElementsFor(TileKind.Note));
        Assert.Equal(["title", "value", "slider", "detail", "selector"],
            PanelLayoutRules.ElementsFor(TileKind.Brightness));
        Assert.Equal(24, PanelLayoutRules.MaxElementOffsets);
    }

    [Fact]
    public void ScalesCanonicaliseAndAStoredEntryNeedsAMoveOrASize()
    {
        var offsets = PanelLayoutRules.CanonicalOffsets(TileKind.Cpu,
        [
            new("graph", 0, 0, 2000, 1000),       // size alone is stored
            new("value", 10, 10, 399, 1000),      // under the floor: dropped
            new("value", 10, 10, 400, 3000),      // the bounds themselves
            new("title", 0, 0, 1000, 3001),       // past the cap
            new("detail", 0, 0),                  // the default says nothing
            new("temperature", 5, -5, 1000, 500),
        ]);
        Assert.Equal(
            [new ElementOffset("graph", 0, 0, 2000, 1000),
             new("value", 10, 10, 400, 3000),
             new("temperature", 5, -5, 1000, 500)],
            offsets);

        // A move keeps the size and a resize keeps the place; both
        // clamp rather than refuse, because a drag past a bound means
        // the bound.
        var config = PanelLayoutRules.WithTransform(TileKind.Cpu, new TileConfig(),
            new ElementOffset("graph", 100, -50, 9999, 10));
        Assert.Equal([new ElementOffset("graph", 100, -50, 3000, 400)],
            config.ElementOffsets);
        config = PanelLayoutRules.WithOffset(TileKind.Cpu, config, "graph", 0, 0);
        Assert.Equal([new ElementOffset("graph", 0, 0, 3000, 400)], config.ElementOffsets);
        Assert.Empty(PanelLayoutRules.WithTransform(
            TileKind.Cpu, config, new ElementOffset("graph", 0, 0)).ElementOffsets);
    }

    [Fact]
    public void AGroupedMoveFromBeforeExpandsOnlyWithNoIndividualEntry()
    {
        var media = PanelLayoutRules.CanonicalOffsets(TileKind.Media,
            [new("body", 40, -20), new("controls", -10, 30, 2000, 2000)]);
        Assert.Equal(
            ["track", "artist", "subtitle", "previous", "play", "next"],
            media.Select(o => o.Id));
        Assert.All(media.Take(3), o => Assert.Equal((40, -20, 1000), (o.X, o.Y, o.ScaleX)));
        // Only the move expands, never a grouped scale.
        Assert.All(media.Skip(3), o => Assert.Equal((-10, 30, 1000, 1000),
            (o.X, o.Y, o.ScaleX, o.ScaleY)));

        Assert.Equal(10, PanelLayoutRules.CanonicalOffsets(TileKind.AppVolume,
            [new("list", 5, 5)]).Count);
        Assert.Equal(["master"], PanelLayoutRules.CanonicalOffsets(
            TileKind.AppVolume, [new("controls", 5, 5)]).Select(o => o.Id));
        Assert.Equal(["sort", "row1", "row2", "row3", "row4", "row5", "row6"],
            PanelLayoutRules.CanonicalOffsets(TileKind.Processes,
                [new("controls", 1, 1), new("list", 2, 2)]).Select(o => o.Id));
        Assert.Equal(["row1", "row2", "row3", "row4", "more"],
            PanelLayoutRules.CanonicalOffsets(TileKind.Storage,
                [new("list", 1, 1)]).Select(o => o.Id));
        Assert.Equal(["slider"], PanelLayoutRules.CanonicalOffsets(
            TileKind.Volume, [new("controls", 1, 1)]).Select(o => o.Id));

        // One individual entry and the grouped move is history, not a
        // second opinion about the other three.
        var mixed = PanelLayoutRules.CanonicalOffsets(TileKind.Shortcuts,
            [new("controls", 90, 90), new("button2", 5, 5)]);
        Assert.Equal([new ElementOffset("button2", 5, 5)], mixed);
        // A grouped id on a kind that never had one is unknown.
        Assert.Empty(PanelLayoutRules.CanonicalOffsets(
            TileKind.Clock, [new("list", 5, 5)]));
    }

    [Fact]
    public void TransformsRoundTripWithADefaultScaleAbsent()
    {
        var tile = new PanelTile("c", TileKind.Cpu, new(0, 0, 16, 13), new TileConfig
        {
            ElementOffsets =
            [
                new("graph", 100, -50, 1500, 1000),
                new("value", 10, 10),
            ],
        });
        var json = PanelConfigCodec.ToJson(Document(tile));
        var written = json["layout"]!["pages"]!["home"]![0]!["elementOffsets"]!.AsArray();
        Assert.Equal(1500, written[0]!["scaleX"]!.GetValue<int>());
        Assert.False(written[0]!.AsObject().ContainsKey("scaleY"));
        Assert.False(written[1]!.AsObject().ContainsKey("scaleX"));
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());

        // A mistyped scale refuses the document; an out-of-range one
        // drops its entry alone.
        var mistyped = PanelConfigCodec.ToJson(Document(tile));
        mistyped["layout"]!["pages"]!["home"]![0]!["elementOffsets"]![0]!["scaleX"] = "big";
        Assert.False(Parse(mistyped, out _));
        var wild = PanelConfigCodec.ToJson(Document(tile));
        wild["layout"]!["pages"]!["home"]![0]!["elementOffsets"]![0]!["scaleX"] = 9000;
        Assert.True(Parse(wild, out var dropped));
        Assert.Equal(["value"],
            dropped!.Layout.Home.Tiles[0].Config.ElementOffsets.Select(o => o.Id));
    }

    [Fact]
    public void TheNewKindsValidateAndRoundTripByTheirWireNames()
    {
        var document = new PanelConfigDocument(
            "Rayed",
            PanelLayoutRules.Defaults().WithPage(PanelPage.Home, new PageLayout(
            [
                new("b", TileKind.Brightness, new(0, 0, 16, 11),
                    new TileConfig { DisplayId = Opaque, DisplayLabel = "LG HDR" }),
                new("b2", TileKind.Brightness, new(16, 0, 16, 11)),
                new("t", TileKind.TaskbarApp, new(32, 0, 12, 12), new TileConfig
                {
                    TaskbarId = Opaque,
                    TaskbarLabel = "Chrome",
                    LogoId = Opaque,
                }),
                new("w", TileKind.WindowsControl, new(0, 12, 12, 12), new TileConfig
                {
                    ControlId = "night-light",
                    Icon = "MOON",
                }),
            ])),
            new PanelSettings());
        var json = PanelConfigCodec.ToJson(document);
        var tiles = json["layout"]!["pages"]!["home"]!.AsArray();
        Assert.Equal(["BRIGHTNESS", "BRIGHTNESS", "TASKBAR_APP", "WINDOWS_CONTROL"],
            tiles.Select(t => t!["kind"]!.GetValue<string>()));
        Assert.Equal(Opaque, tiles[0]!["displayId"]!.GetValue<string>());
        Assert.Equal("LG HDR", tiles[0]!["displayLabel"]!.GetValue<string>());
        Assert.False(tiles[1]!.AsObject().ContainsKey("displayId"));
        Assert.Equal("Chrome", tiles[2]!["taskbarLabel"]!.GetValue<string>());
        Assert.Equal("night-light", tiles[3]!["controlId"]!.GetValue<string>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal("Night light", PanelLayoutRules.Title(parsed!.Layout.Home.Tile("w")!));
        Assert.Equal((10, 8, 16, 11),
            (PanelLayoutRules.Limits(TileKind.Brightness).MinWidth,
             PanelLayoutRules.Limits(TileKind.Brightness).MinHeight,
             PanelLayoutRules.DefaultSize(TileKind.Brightness).Width,
             PanelLayoutRules.DefaultSize(TileKind.Brightness).Height));
        // The buttons keep the sizes code already had.
        Assert.Equal(PanelLayoutRules.Limits(TileKind.PcApp),
            PanelLayoutRules.Limits(TileKind.TaskbarApp));
        Assert.Equal(PanelLayoutRules.DefaultSize(TileKind.Action),
            PanelLayoutRules.DefaultSize(TileKind.WindowsControl));

        // Refused whole: a path where an id belongs, an unknown
        // control, a label past its limit, another kind's field.
        foreach (var mutate in new Action<JsonObject>[]
                 {
                     j => j["layout"]!["pages"]!["home"]![0]!["displayId"] = @"\\.\DISPLAY1",
                     j => j["layout"]!["pages"]!["home"]![3]!["controlId"] = "shutdown",
                     j => j["layout"]!["pages"]!["home"]![2]!["taskbarLabel"] =
                         new string('x', 41),
                     j => j["layout"]!["pages"]!["home"]![0]!["taskbarId"] = Opaque,
                     j => j["layout"]!["pages"]!["home"]![2]!.AsObject().Remove("taskbarLabel"),
                 })
        {
            var bad = PanelConfigCodec.ToJson(document);
            mutate(bad);
            Assert.False(Parse(bad, out _));
        }
    }

    [Fact]
    public void WindowsControlsAreTheFixedNineAndSayWhatTheyDo()
    {
        Assert.Equal(
            ["location", "night-light", "all-settings", "network", "connect",
             "project", "vpn", "focus-assist", "screen-snip"],
            WindowsControls.All.Select(c => c.Id));
        // The three real chords, exactly.
        var chords = WindowsControls.All.Where(c => c.KeyId is not null).ToList();
        Assert.Equal(["connect", "project", "screen-snip"], chords.Select(c => c.Id));
        Assert.Equal((HotkeyModifiers.Win, "K"),
            (WindowsControls.Find("connect")!.Modifiers, WindowsControls.Find("connect")!.KeyId));
        Assert.Equal((HotkeyModifiers.Win, "P"),
            (WindowsControls.Find("project")!.Modifiers, WindowsControls.Find("project")!.KeyId));
        Assert.Equal((HotkeyModifiers.Win | HotkeyModifiers.Shift, "S"),
            (WindowsControls.Find("screen-snip")!.Modifiers,
             WindowsControls.Find("screen-snip")!.KeyId));
        Assert.All(chords, c => Assert.NotNull(CommandRules.Key(c.KeyId)));
        // Since v0.7.7 the switches are toggles, not Settings pages:
        // the one page left is All settings, an action by nature, and
        // Network is unavailable plainly.
        Assert.Equal(["location", "night-light", "vpn", "focus-assist"],
            WindowsControls.All.Where(c => c.Kind == WindowsControlKind.Toggle)
                .Select(c => c.Id));
        Assert.Equal(["all-settings", "connect", "project", "screen-snip"],
            WindowsControls.All.Where(c => c.Kind == WindowsControlKind.Action)
                .Select(c => c.Id));
        Assert.Equal(["network"],
            WindowsControls.All.Where(c => c.Kind == WindowsControlKind.Unavailable)
                .Select(c => c.Id));
        Assert.Equal("ms-settings:", WindowsControls.Find("all-settings")!.SettingsPage);
        Assert.All(WindowsControls.All.Where(c => c.Id != "all-settings"),
            c => Assert.Null(c.SettingsPage));
        Assert.Contains("shortcut sent",
            WindowsControls.RanMessage(WindowsControls.Find("project")!));
        Assert.All(WindowsControls.All,
            c => Assert.Contains(c.Icon, PanelLayoutRules.IconNames));
        Assert.Null(WindowsControls.Find("shutdown"));
        Assert.Null(WindowsControls.Find(null));

        // The catalogue offers each once, as a button that says which
        // of the three it is before the tile is added.
        var entries = TileCatalogue.Actions()
            .Where(e => e.Kind == TileKind.WindowsControl).ToList();
        Assert.Equal(9, entries.Count);
        Assert.All(entries, e => Assert.Contains("button", e.Detail));
        Assert.Contains(entries, e => e.Detail.Contains("Real on/off toggle"));
    }

    [Fact]
    public void EndpointBodiesAreStrictWhole()
    {
        static bool Brightness(string body, out string? id, out int level)
        {
            using var json = JsonDocument.Parse(body);
            return Validation.TryParseBrightness(json.RootElement, out id, out level);
        }

        Assert.True(Brightness($$"""{"id":"{{Opaque}}","level":72}""", out var id, out var level));
        Assert.Equal((Opaque, 72), (id, level));
        foreach (var bad in new[]
                 {
                     $$"""{"id":"{{Opaque}}","level":101}""",
                     $$"""{"id":"{{Opaque}}","level":-1}""",
                     $$"""{"id":"{{Opaque}}","level":50.5}""",
                     $$"""{"id":"{{Opaque}}","level":"50"}""",
                     $$"""{"id":"{{Opaque}}"}""",
                     $$"""{"id":"{{Opaque}}","level":50,"gamma":true}""",
                     """{"id":"\\\\.\\DISPLAY1","level":50}""",
                     $$"""{"id":"{{Opaque}}","id":"{{Opaque}}","level":50}""",
                     "[]",
                 })
        {
            Assert.False(Brightness(bad, out _, out _), bad);
        }

        static bool Audio(string body, out string? id, out string? kind)
        {
            using var json = JsonDocument.Parse(body);
            return Validation.TryParseAudioDefault(json.RootElement, out id, out kind);
        }

        Assert.True(Audio($$"""{"id":"{{Opaque}}","kind":"input"}""", out _, out var kind));
        Assert.Equal("input", kind);
        foreach (var bad in new[]
                 {
                     $$"""{"id":"{{Opaque}}","kind":"microphone"}""",
                     $$"""{"id":"{{Opaque}}","kind":"OUTPUT"}""",
                     $$"""{"id":"{{Opaque}}","kind":"output","role":0}""",
                     """{"id":"{0.0.0.00000000}.{guid}","kind":"output"}""",
                     $$"""{"kind":"output"}""",
                 })
        {
            Assert.False(Audio(bad, out _, out _), bad);
        }
    }

    [Fact]
    public void OpaqueIdsAreStableNamespacedAndCarryNothing()
    {
        var id = OpaqueIds.For("display-internal", @"DISPLAY\AUO1234\5&abc_0");
        Assert.Equal(id, OpaqueIds.For("display-internal", @"DISPLAY\AUO1234\5&abc_0"));
        Assert.True(CustomAppRules.IsValidId(id));
        Assert.NotEqual(id, OpaqueIds.For("audio-output", @"DISPLAY\AUO1234\5&abc_0"));
        Assert.DoesNotContain("AUO", id, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((8, 48, 32),
            (DeviceControlRules.MaxDisplays, DeviceControlRules.MaxTaskbarApps,
             DeviceControlRules.MaxAudioDevicesEach));
    }

    [Fact]
    public void BrightnessRangesAndPanelLevelsAreHonest()
    {
        Assert.Equal(72, DeviceControlRules.BrightnessPercent(0, 72, 100));
        Assert.Equal(50, DeviceControlRules.BrightnessPercent(10, 30, 50));
        Assert.Equal(0, DeviceControlRules.BrightnessPercent(0, 0, 255));
        Assert.Equal(100, DeviceControlRules.BrightnessPercent(0, 999, 255));
        Assert.Null(DeviceControlRules.BrightnessPercent(50, 50, 50));
        Assert.Equal(30, DeviceControlRules.BrightnessRaw(10, 50, 50));
        Assert.Equal(255, DeviceControlRules.BrightnessRaw(0, 255, 100));
        // A panel offering a handful of levels gets the nearest one.
        Assert.Equal(60, DeviceControlRules.NearestLevel([0, 20, 40, 60, 80, 100], 68));
        Assert.Equal(80, DeviceControlRules.NearestLevel([0, 20, 40, 60, 80, 100], 71));
        Assert.Equal(72, DeviceControlRules.NearestLevel([], 72));
        Assert.Equal(72, DeviceControlRules.NearestLevel(null, 72));
        // A wild offered level is ignored, never sent to the panel.
        Assert.Equal(0, DeviceControlRules.NearestLevel([0, 500], 100));
    }

    [Fact]
    public void CpuTemperatureComesOnlyFromACpuSensor()
    {
        static HardwareTemperatureSensor Sensor(
            string name, string identifier, double value, string parent = "") =>
            new(name, identifier, parent, value);

        Assert.Null(CpuTemperatureSelection.Select([]));
        // A warm GPU, board and drive never speak for the CPU.
        Assert.Null(CpuTemperatureSelection.Select(
        [
            Sensor("GPU Core", "/gpu-nvidia/0/temperature/0", 71),
            Sensor("Motherboard", "/lpc/nct6798d/temperature/0", 40),
            Sensor("Temperature", "/hdd/0/temperature/0", 38),
        ]));
        // The package wins over the cores, AMD's spelling included.
        Assert.Equal(64.0, CpuTemperatureSelection.Select(
        [
            Sensor("CPU Core #1", "/intelcpu/0/temperature/0", 70),
            Sensor("CPU Package", "/intelcpu/0/temperature/4", 64),
        ]));
        Assert.Equal(58.5, CpuTemperatureSelection.Select(
            [Sensor("Core (Tctl/Tdie)", "/amdcpu/0/temperature/2", 58.5)]));
        // No package: the hottest core. Zero and wild values are no sensor.
        Assert.Equal(70.0, CpuTemperatureSelection.Select(
        [
            Sensor("CPU Core #1", "/intelcpu/0/temperature/0", 66),
            Sensor("CPU Core #2", "/intelcpu/0/temperature/1", 70),
        ]));
        Assert.Null(CpuTemperatureSelection.Select(
            [Sensor("CPU Package", "/intelcpu/0/temperature/4", 0)]));
        Assert.Null(CpuTemperatureSelection.Select(
            [Sensor("CPU Package", "/intelcpu/0/temperature/4", 999)]));
        Assert.Null(CpuTemperatureSelection.Select(
            [Sensor("CPU Package", "/intelcpu/0/temperature/4", double.NaN)]));
    }

    [Fact]
    public void TheStateAdditionsSerializeByTheirContractNames()
    {
        var state = new StateResponse(
            "PC", 1, 1, [], new MemoryState(1, 1),
            new NetworkState(0, 0, [], null), [], [],
            new VolumeState(false, 0, false, null),
            new MediaState(false, null, null, false, null, null, null, false),
            [], null, null, null, null,
            CpuTemperatureCelsius: 64.0,
            Displays:
            [
                new DisplayState(Opaque, "Internal display", 72, true, "internal"),
                new DisplayState(Opaque, "LG HDR", null, false, "external"),
            ],
            TaskbarApps: [new TaskbarAppState(Opaque, "Chrome", true)],
            WindowsControls: WindowsControls.All
                .Select(c => new WindowsControlState(c.Id, true, null)).ToList(),
            AudioDevices: new AudioDevicesState(
                [new AudioDeviceState(Opaque, "Speakers", true)],
                [new AudioDeviceState(Opaque, "Microphone", true)]));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(state,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var root = doc.RootElement;
        Assert.Equal(["id", "name", "brightness", "available", "kind"],
            root.GetProperty("displays")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("displays")[1].GetProperty("brightness").ValueKind);
        Assert.Equal(["id", "label", "running"],
            root.GetProperty("taskbarApps")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(9, root.GetProperty("windowsControls").GetArrayLength());
        Assert.Equal(["id", "available", "active", "detail"],
            root.GetProperty("windowsControls")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("windowsControls")[0].GetProperty("active").ValueKind);
        Assert.Equal(["outputs", "inputs"],
            root.GetProperty("audioDevices").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "name", "current"],
            root.GetProperty("audioDevices").GetProperty("outputs")[0]
                .EnumerateObject().Select(p => p.Name));
        Assert.Equal(64.0, root.GetProperty("cpuTemperatureCelsius").GetDouble());

        // The endpoint answers, exact fields and nothing beside them.
        static List<string> Names<T>(T value)
        {
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(value,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                }));
            return json.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        }

        Assert.Equal(["ok", "id", "level"], Names(new BrightnessResponse(true, Opaque, 72)));
        Assert.Equal(["ok", "id", "running", "message"],
            Names(new TaskbarToggleResponse(false, Opaque, true, "still running")));
        Assert.Equal(["ok", "message", "running"], Names(new ActionResponse(true, "sent")));
        Assert.Equal(["ok", "id", "kind"],
            Names(new AudioDefaultResponse(true, Opaque, "output")));
    }

    [Fact]
    public void ExtraPagesRoundTripAndTheCoreThreeStay()
    {
        var layout = PanelLayoutRules.Defaults();
        layout = ExtraPageRules.Add(layout, "Stream", "page-stream01");
        layout = ExtraPageRules.Add(layout, "Desk", "page-desk0002");
        layout = layout.WithPage("page-stream01", new PageLayout(
            [new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))]));
        var document = new PanelConfigDocument("Rayed", layout,
            new PanelSettings { StartPageId = "page-desk0002" });
        var json = PanelConfigCodec.ToJson(document);
        var extras = json["layout"]!["extraPages"]!.AsArray();
        Assert.Equal(2, extras.Count);
        Assert.Equal(["id", "name", "tiles"],
            extras[0]!.AsObject().Select(p => p.Key));
        Assert.Equal("page-desk0002", json["settings"]!["startPageId"]!.GetValue<string>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal(["system", "home", "controls", "page-stream01", "page-desk0002"],
            parsed!.Layout.PageKeys);
        Assert.Equal("page-desk0002", ExtraPageRules.StartPageKey(parsed));
        Assert.Equal("Stream", parsed.Layout.PageName("page-stream01"));
        Assert.Equal("Controls", parsed.Layout.PageName("controls"));

        // No extras, no field: the shipped document is the document it was.
        var plain = PanelConfigCodec.ToJson(new PanelConfigDocument(
            "Rayed", PanelLayoutRules.Defaults(), new PanelSettings()));
        Assert.False(plain["layout"]!.AsObject().ContainsKey("extraPages"));
        Assert.False(plain["settings"]!.AsObject().ContainsKey("startPageId"));
    }

    [Fact]
    public void ExtraPageRulesRefuseWhatTheContractRefuses()
    {
        var layout = PanelLayoutRules.Defaults();
        for (var i = 0; i < 5; i++)
        {
            layout = ExtraPageRules.Add(layout, $"Page {i}", $"page-extra00{i}");
        }

        Assert.Equal(5, layout.ExtraPages.Count);
        Assert.Equal(layout, ExtraPageRules.Add(layout, "Sixth", "page-sixth001"));
        Assert.Equal(layout, ExtraPageRules.Rename(layout, "page-extra000", "  "));
        Assert.Equal(layout,
            ExtraPageRules.Rename(layout, "page-extra000", new string('x', 25)));
        Assert.Equal(layout, ExtraPageRules.Delete(layout, "home"));
        Assert.Equal(layout, ExtraPageRules.Move(layout, "page-extra000", -1));
        Assert.Equal(layout, ExtraPageRules.Move(layout, "controls", 1));

        layout = ExtraPageRules.Move(layout, "page-extra000", 1);
        Assert.Equal("page-extra001", layout.ExtraPages[0].Id);
        layout = ExtraPageRules.Rename(layout, "page-extra000", "  Stream  ");
        Assert.Equal("Stream", layout.ExtraPage("page-extra000")!.Name);
        Assert.True(PanelLayoutRules.IsExtraPageId(PanelLayoutRules.NewExtraPageId()));
        foreach (var bad in new[]
                 { "home", "page-Short", "page-has space", "page-", "page-abcdefg",
                   $"page-{new string('a', 25)}", "PAGE-abcdefgh" })
        {
            Assert.False(PanelLayoutRules.IsExtraPageId(bad), bad);
        }

        // A document past the rules is refused whole; a deleted start
        // page falls back instead of costing the panel.
        var document = new PanelConfigDocument("Rayed", layout,
            new PanelSettings { StartPage = "SYSTEM", StartPageId = "page-gone0000" });
        Assert.True(PanelConfigRules.TryValidate(document, out var safe, out _));
        Assert.Null(safe!.Settings.StartPageId);
        Assert.Equal("system", ExtraPageRules.StartPageKey(safe));
        var duplicated = document with
        {
            Layout = layout with
            {
                ExtraPages = [layout.ExtraPages[0], layout.ExtraPages[0]],
            },
        };
        Assert.False(PanelConfigRules.TryValidate(duplicated, out _, out _));
        var json = PanelConfigCodec.ToJson(new PanelConfigDocument(
            "Rayed", layout, new PanelSettings()));
        json["layout"]!["extraPages"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "page-sixth001",
            ["name"] = "Sixth",
            ["tiles"] = new JsonArray(),
        });
        Assert.False(Parse(json, out _));
        var unknown = PanelConfigCodec.ToJson(new PanelConfigDocument(
            "Rayed", layout, new PanelSettings()));
        unknown["layout"]!["extraPages"]![0]!["wallpaper"] = "x";
        Assert.False(Parse(unknown, out _));
    }

    [Fact]
    public void TheEditorRendersAnExtraPageByItsId()
    {
        var service = new EditorRenderService();
        var device = Guid.NewGuid();
        var layout = ExtraPageRules.Add(
            PanelLayoutRules.Defaults(), "Stream", "page-stream01");
        layout = layout.WithPage("page-stream01", new PageLayout(
            [new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))]));
        var document = new PanelConfigDocument("Rayed", layout, new PanelSettings());
        var id = service.SetRequest(device, "page-stream01", document);
        Assert.NotNull(id);
        var pending = service.PendingRequest(device)!;
        Assert.Equal("page-stream01", pending.ToJson()["page"]!.GetValue<string>());
        Assert.Equal(["c"], pending.TileIds);
        Assert.Equal(EditorRenderService.RequestId("page-stream01", pending.ConfigJson), id);
        // A page the draft does not have is no request, and the current
        // one stands.
        Assert.Null(service.SetRequest(device, "page-gone0000", document));
        Assert.Equal(id, service.PendingRequest(device)!.Id);
    }

    [Fact]
    public void TheCatalogueTellsTheNewTilesApart()
    {
        var dynamic = new[]
        {
            TileCatalogue.PcApp(Opaque, "Chrome", "chrome.exe"),
            TileCatalogue.PcApp("fedcba9876543210fedcba9876543210", "Chrome", "chrome.exe"),
        };
        var all = TileCatalogue.All(DeckActions.DefaultHomeShortcutIds, ["C:"], dynamic);
        Assert.Equal(all.Count, all.Select(TileCatalogue.Fingerprint).Distinct().Count());
        Assert.Contains(all, e => e.Kind == TileKind.Brightness
            && e.Category == TileLibraryCategory.Cards);
        // No taskbar entry is offered any more; the kind stays for a
        // tile already saved.
        Assert.DoesNotContain(all, e => e.Kind == TileKind.TaskbarApp);
        Assert.Equal(TileLibraryCategory.PcApps,
            TileLibrary.CategoryFor(TileKind.TaskbarApp));
        Assert.Equal(TileLibraryCategory.Actions,
            TileLibrary.CategoryFor(TileKind.WindowsControl));
        // Every catalogue config is a tile validation accepts.
        Assert.All(all, entry => Assert.NotNull(PanelLayoutRules.ValidTile(new PanelTile(
            "t", entry.Kind,
            new GridRect(0, 0, PanelLayoutRules.Limits(entry.Kind).MinWidth,
                PanelLayoutRules.Limits(entry.Kind).MinHeight),
            entry.Config))));
    }
}
