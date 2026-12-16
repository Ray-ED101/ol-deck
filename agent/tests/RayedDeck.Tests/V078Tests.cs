using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.8 on the agent side, where it is pure: absolute
/// element cells and their migration, slider directions, the
/// brightness mixer, focus assist's cycle, cloaked windows, the
/// window a launch pops up, hardware names, recording evidence, and
/// the two executables' modes. The Windows calls themselves — DWM,
/// COM, tokens, the Restart Manager, DDC/CI, WPF — are not proven by
/// any of this; Linux is not Windows runtime proof, and the real PC
/// is.</summary>
public class V078Tests
{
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
    public void CellsAreTypedShownAndRefusedExactly()
    {
        Assert.Equal("6.25", ElementSize.CellsText(625));
        Assert.Equal("2.5", ElementSize.CellsText(250));
        Assert.Equal("6", ElementSize.CellsText(600));
        Assert.Equal("Graph · size 6.25 × 2.5 cells",
            ElementSize.CellsText("Graph", 625, 250));
        Assert.Equal(625, ElementSize.ParseWidthCells("6.25"));
        Assert.Equal(625, ElementSize.ParseWidthCells(" 6,25 cells "));
        Assert.Equal(600, ElementSize.ParseWidthCells("6"));
        Assert.Equal(10, ElementSize.ParseWidthCells("0.10"));
        Assert.Equal(4800, ElementSize.ParseWidthCells("48"));
        Assert.Equal(2400, ElementSize.ParseHeightCells("24.00"));
        // Never clamped, never rounded, never signed.
        foreach (var bad in new[]
                 {
                     "48.01", "0.09", "0", "-6", "+6", "6.251", "6..2", "six",
                     "", " ", "6%", ".5", "9999999",
                 })
        {
            Assert.Null(ElementSize.ParseWidthCells(bad));
        }

        Assert.Null(ElementSize.ParseHeightCells("24.01"));
        Assert.Null(ElementSize.ParseWidthCells(null));
    }

    [Fact]
    public void MeasuredBoundsBecomeTheSameCellsInAnyTile()
    {
        // Half of a 12-cell tile and a quarter of a 24-cell tile are
        // the same box on the grid.
        Assert.Equal(600, ElementSize.CellsCentiFromTilePermille(500, 12, 4800));
        Assert.Equal(600, ElementSize.CellsCentiFromTilePermille(250, 24, 4800));
        Assert.Equal(625, ElementSize.CellsCentiFromDrawn(125, 240, 12, 4800));
        Assert.Equal(10, ElementSize.CellsCentiFromDrawn(10, 0, 12, 4800));
        Assert.Equal(4800, ElementSize.CellsCentiFromDrawn(9999, 100, 12, 4800));
    }

    [Fact]
    public void AbsoluteSizesAreBothAxesOrNeitherAndLegacySurvives()
    {
        var offsets = PanelLayoutRules.CanonicalOffsets(TileKind.Cpu,
        [
            new("graph", 0, 0, 1000, 1000, 625, 250), // size alone is stored
            new("value", 10, 10, 1500, 1000),          // legacy, untouched
            new("title", 5, 5, 1000, 1000, 625, null), // half a size: dropped
            new("detail", 5, 5, 1000, 1000, 4801, 250),
            new("temperature", 5, 5, 1000, 1000, 625, 9),
        ]);
        Assert.Equal(
            [new ElementOffset("graph", 0, 0, 1000, 1000, 625, 250),
             new ElementOffset("value", 10, 10, 1500, 1000)],
            offsets);

        // A move keeps the absolute size; a drag clamps to the page;
        // half a size in a transform is no size, as a pair.
        var config = new TileConfig
        {
            ElementOffsets = [new("graph", 0, 0, 1000, 1000, 625, 250)],
        };
        var moved = PanelLayoutRules.WithOffset(TileKind.Cpu, config, "graph", 40, -20);
        Assert.Equal([new ElementOffset("graph", 40, -20, 1000, 1000, 625, 250)],
            moved.ElementOffsets);
        var dragged = PanelLayoutRules.WithTransform(TileKind.Cpu, config,
            new ElementOffset("graph", 0, 0, 1000, 1000, 9999, 1));
        Assert.Equal((4800, 10),
            (dragged.ElementOffsets[0].WidthCellsCenti,
             dragged.ElementOffsets[0].HeightCellsCenti));
        var half = PanelLayoutRules.WithTransform(TileKind.Cpu, config,
            new ElementOffset("graph", 10, 10, 1000, 1000, 625, null));
        Assert.Null(half.ElementOffsets[0].WidthCellsCenti);
        // Reset removes the offset whole.
        Assert.Empty(PanelLayoutRules.WithTransform(
            TileKind.Cpu, config, new ElementOffset("graph", 0, 0)).ElementOffsets);
    }

    [Fact]
    public void AbsoluteCellsAndDirectionsRoundTripByTheirWireNames()
    {
        var tile = new PanelTile("v", TileKind.Volume, new(0, 0, 16, 13), new TileConfig
        {
            SliderOrientation = SliderOrientation.Vertical,
            ElementOffsets =
            [
                new("slider", 10, 10, 1000, 1000, 625, 250),
                new("value", 5, 5, 1500, 1000),
            ],
        });
        var json = PanelConfigCodec.ToJson(Document(tile));
        var written = json["layout"]!["pages"]!["home"]![0]!;
        Assert.Equal("VERTICAL", written["sliderOrientation"]!.GetValue<string>());
        var offsets = written["elementOffsets"]!.AsArray();
        Assert.Equal(625, offsets[0]!["widthCellsCenti"]!.GetValue<int>());
        Assert.Equal(250, offsets[0]!["heightCellsCenti"]!.GetValue<int>());
        Assert.False(offsets[1]!.AsObject().ContainsKey("widthCellsCenti"));
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());

        // Mistyped refuses the document; half a size drops its entry;
        // an unknown direction refuses whole.
        var mistyped = PanelConfigCodec.ToJson(Document(tile));
        mistyped["layout"]!["pages"]!["home"]![0]!["elementOffsets"]![0]!["widthCellsCenti"] = "6.25";
        Assert.False(Parse(mistyped, out _));
        var half = PanelConfigCodec.ToJson(Document(tile));
        half["layout"]!["pages"]!["home"]![0]!["elementOffsets"]![0]!.AsObject()
            .Remove("heightCellsCenti");
        Assert.True(Parse(half, out var dropped));
        Assert.Equal(["value"],
            dropped!.Layout.Home.Tiles[0].Config.ElementOffsets.Select(o => o.Id));
        var diagonal = PanelConfigCodec.ToJson(Document(tile));
        diagonal["layout"]!["pages"]!["home"]![0]!["sliderOrientation"] = "DIAGONAL";
        Assert.False(Parse(diagonal, out _));
    }

    [Fact]
    public void DirectionsBelongToTheFourSliderTilesAlone()
    {
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            Assert.Equal(
                kind is TileKind.Volume or TileKind.AppVolume
                    or TileKind.Brightness or TileKind.BrightnessMixer,
                PanelLayoutRules.SupportsSliderOrientation(kind));
        }

        // Absence is each kind's shipped direction; the media card's
        // seek bar has none to have.
        Assert.Equal(SliderOrientation.Horizontal,
            PanelLayoutRules.EffectiveSliderOrientation(
                new PanelTile("v", TileKind.Volume, new(0, 0, 16, 13))));
        Assert.Equal(SliderOrientation.Horizontal,
            PanelLayoutRules.EffectiveSliderOrientation(
                new PanelTile("b", TileKind.Brightness, new(0, 0, 16, 11))));
        Assert.Equal(SliderOrientation.Vertical,
            PanelLayoutRules.EffectiveSliderOrientation(
                new PanelTile("a", TileKind.AppVolume, new(0, 0, 20, 13))));
        Assert.Equal(SliderOrientation.Vertical,
            PanelLayoutRules.EffectiveSliderOrientation(
                new PanelTile("m", TileKind.BrightnessMixer, new(0, 0, 20, 13))));
        Assert.Null(PanelLayoutRules.EffectiveSliderOrientation(
            new PanelTile("m", TileKind.Media, new(0, 0, 20, 13))));

        // A clock with a direction is a document neither editor wrote.
        Assert.Null(PanelLayoutRules.ValidTile(new PanelTile(
            "c", TileKind.Clock, new(0, 0, 16, 13),
            new TileConfig { SliderOrientation = SliderOrientation.Vertical })));
        Assert.NotNull(PanelLayoutRules.ValidTile(new PanelTile(
            "v", TileKind.Volume, new(0, 0, 16, 13),
            new TileConfig { SliderOrientation = SliderOrientation.Vertical })));
    }

    [Fact]
    public void TheBrightnessMixerIsTheContractExactly()
    {
        Assert.Equal(
            ["title", "display1", "display2", "display3", "display4", "display5",
             "display6", "display7", "display8", "paging", "detail"],
            PanelLayoutRules.ElementsFor(TileKind.BrightnessMixer));
        Assert.Equal((14, 10, 20, 13),
            (PanelLayoutRules.Limits(TileKind.BrightnessMixer).MinWidth,
             PanelLayoutRules.Limits(TileKind.BrightnessMixer).MinHeight,
             PanelLayoutRules.DefaultSize(TileKind.BrightnessMixer).Width,
             PanelLayoutRules.DefaultSize(TileKind.BrightnessMixer).Height));
        Assert.Contains(TileCatalogue.Cards(DeckActions.DefaultHomeShortcutIds),
            entry => entry.Kind == TileKind.BrightnessMixer);

        var tile = new PanelTile("m", TileKind.BrightnessMixer, new(0, 0, 20, 13),
            new TileConfig { SliderOrientation = SliderOrientation.Horizontal });
        var json = PanelConfigCodec.ToJson(Document(tile));
        Assert.Equal("BRIGHTNESS_MIXER",
            json["layout"]!["pages"]!["home"]![0]!["kind"]!.GetValue<string>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());

        var sample = StaticTilePreview.For(tile, new PanelSettings());
        Assert.Equal(8, sample.Faders.Count);
        Assert.All(sample.Faders, fader => Assert.StartsWith("Sample", fader.Label));
        Assert.Contains(sample.Faders, fader => fader.Muted); // the unavailable one
        Assert.Equal(PanelLayoutRules.ElementsFor(TileKind.BrightnessMixer), sample.Elements);
        // Another kind's field on the mixer refuses whole.
        Assert.Null(PanelLayoutRules.ValidTile(tile with
        {
            Config = tile.Config with { DisplayId = "0123456789abcdef0123456789abcdef" },
        }));
    }

    [Fact]
    public void FocusAssistCyclesAllThreeModesNamed()
    {
        Assert.Equal(new ToggleReading(true, false, "Off"),
            FocusAssistRules.Evaluate(FocusAssistRules.Unrestricted));
        Assert.Equal(FocusAssistRules.PriorityOnly,
            FocusAssistRules.NextProfile(FocusAssistRules.Unrestricted));
        Assert.Equal(FocusAssistRules.AlarmsOnly,
            FocusAssistRules.NextProfile(FocusAssistRules.PriorityOnly));
        Assert.Equal(FocusAssistRules.Unrestricted,
            FocusAssistRules.NextProfile(FocusAssistRules.AlarmsOnly));
        Assert.Null(FocusAssistRules.NextProfile("Microsoft.QuietHoursProfile.Other"));
        Assert.Null(FocusAssistRules.NextProfile(null));
        Assert.Equal("alarms only", FocusAssistRules.ModeName(FocusAssistRules.AlarmsOnly));
    }

    [Fact]
    public void ACloakedFrameIsNotAnOpenApp()
    {
        static WindowFacts Facts(
            bool visible = true, uint cloaked = 0, uint style = 0,
            bool owned = false, string cls = "ApplicationFrameWindow") =>
            new(visible, cloaked, style, owned, cls);

        // The Settings bug: every visible style set, cloaked by the
        // shell, nothing presented.
        Assert.False(WindowEligibility.IsPresented(Facts(cloaked: 2)));
        Assert.False(WindowEligibility.IsTaskbarWindow(Facts(cloaked: 2)));
        Assert.False(WindowEligibility.IsTaskbarWindow(Facts(cloaked: 1)));
        Assert.False(WindowEligibility.IsTaskbarWindow(Facts(cloaked: 4)));
        Assert.True(WindowEligibility.IsTaskbarWindow(Facts()));
        // Minimised is visible and uncloaked here: still open.
        Assert.False(WindowEligibility.IsTaskbarWindow(Facts(visible: false)));
        Assert.False(WindowEligibility.IsTaskbarWindow(
            Facts(style: WindowEligibility.ToolWindow)));
        Assert.False(WindowEligibility.IsTaskbarWindow(
            Facts(style: WindowEligibility.NoActivate)));
        Assert.False(WindowEligibility.IsTaskbarWindow(Facts(owned: true)));
        // WS_EX_APPWINDOW forces a taskbar button, owned or not.
        Assert.True(WindowEligibility.IsTaskbarWindow(
            Facts(style: WindowEligibility.AppWindow, owned: true)));
        // A dialog is presented, for an ordinary program's close,
        // without being a taskbar window.
        Assert.True(WindowEligibility.IsPresented(Facts(owned: true, cls: "#32770")));
        foreach (var shell in new[] { "Shell_TrayWnd", "Progman", "WorkerW" })
        {
            Assert.False(WindowEligibility.IsPresented(Facts(cls: shell)));
        }
    }

    [Fact]
    public void ALaunchPopsUpTheNewTaskbarWindow()
    {
        var chosen = WindowActivationRules.Select(
        [
            new(1, TaskbarWindow: true, ExistedBeforeLaunch: true, ZOrder: 0),
            new(2, TaskbarWindow: false, ExistedBeforeLaunch: false, ZOrder: 1),
            new(3, TaskbarWindow: true, ExistedBeforeLaunch: false, ZOrder: 5),
            new(4, TaskbarWindow: true, ExistedBeforeLaunch: false, ZOrder: 3),
        ]);
        Assert.Equal(4, chosen!.Handle);
        // Nothing new: the existing single instance.
        Assert.Equal(1, WindowActivationRules.Select(
            [new(2, false, false, 0), new(1, true, true, 4)])!.Handle);
        Assert.Null(WindowActivationRules.Select([]));
        Assert.True(WindowActivationRules.ShouldRestore(minimised: true));
        Assert.False(WindowActivationRules.ShouldRestore(minimised: false));
        // Attaching input queues never risks a hung thread.
        Assert.True(WindowActivationRules.MayAttachInput(1, 2, false, false));
        Assert.False(WindowActivationRules.MayAttachInput(1, 2, true, false));
        Assert.False(WindowActivationRules.MayAttachInput(1, 2, false, true));
        Assert.False(WindowActivationRules.MayAttachInput(1, 1, false, false));
        Assert.False(WindowActivationRules.MayAttachInput(1, 0, false, false));
    }

    [Fact]
    public void HardwareNamesAreRealCleanedAndSampleInPreviews()
    {
        Assert.Equal("12th Gen Intel Core i5-12400F",
            HardwareNames.CleanCpuName("12th Gen Intel(R) Core(TM) i5-12400F"));
        Assert.Equal("AMD Ryzen 5 5600 6-Core Processor",
            HardwareNames.CleanCpuName("  AMD Ryzen 5 5600  6-Core Processor  "));
        Assert.Null(HardwareNames.CleanCpuName(null));
        Assert.Null(HardwareNames.CleanCpuName("   "));
        Assert.Null(HardwareNames.CleanCpuName(""));
        Assert.True(HardwareNames.CleanCpuName(new string('x', 300))!.Length
            <= HardwareNames.MaxCpuNameLength);

        var settings = new PanelSettings();
        // The sample name is the title now, once, not repeated in
        // the detail line under it.
        Assert.Equal("Sample CPU", StaticTilePreview.HardwareTitle(
            new PanelTile("c", TileKind.Cpu, new(0, 0, 16, 13))));
        Assert.Equal("Sample GPU", StaticTilePreview.HardwareTitle(
            new PanelTile("g", TileKind.Gpu, new(0, 0, 16, 13))));
        _ = settings;
    }

    [Fact]
    public void RecordingIsProvenOrUnknownNeverATap()
    {
        // The decision table itself is the backend tests'; here the
        // contract's shapes: a real no, a proven yes, and an unknown
        // that is null rather than a guessed highlight.
        Assert.Equal(new RecordingReading(false, "no-capture-process"),
            ScreenRecordingRules.Evaluate(
                new RecordingEvidence(false, null, null, null, null)));
        Assert.Equal(new RecordingReading(true, "recording-encoding"),
            ScreenRecordingRules.Evaluate(new RecordingEvidence(
                true, false, 4.0, 2 * 1024 * 1024, false)));
        Assert.Equal(new RecordingReading(null, "signals-unavailable"),
            ScreenRecordingRules.Evaluate(
                new RecordingEvidence(true, false, null, null, false)));
        // The built-in command's own id, the one a tile already names.
        Assert.Equal(CommandRules.BuiltinId("start-stop-recording"),
            CommandRules.RecordingCommandId);
        Assert.Contains(CommandRules.Builtins,
            command => command.Id == CommandRules.RecordingCommandId);

        var clips = Enumerable.Range(0, 200)
            .Select(i => ($"clip{i}.mp4", (long)i)).ToList();
        var measured = ScreenRecordingRules.ClipsToMeasure(clips);
        Assert.Equal(ScreenRecordingRules.MaxClipsMeasured, measured.Count);
        Assert.Equal("clip199.mp4", measured[0]);
    }

    [Fact]
    public void TheNewStateFieldsSerializeByTheirContractNames()
    {
        var state = new StateResponse(
            "PC", 1, 1, [], new MemoryState(1, 1),
            new NetworkState(0, 0, [], null), [], [],
            new VolumeState(false, 0, false, null),
            new MediaState(false, null, null, false, null, null, null, false),
            [], null, null, null, null,
            CpuName: "Sample CPU",
            ScreenRecording: new ScreenRecordingState(
                CommandRules.RecordingCommandId, null),
            AgentAdmin: true);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(state,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var root = doc.RootElement;
        Assert.Equal("Sample CPU", root.GetProperty("cpuName").GetString());
        Assert.Equal(CommandRules.RecordingCommandId,
            root.GetProperty("screenRecording").GetProperty("commandId").GetString());
        // Unknown is null, never a guessed false.
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("screenRecording").GetProperty("active").ValueKind);
        Assert.True(root.GetProperty("agentAdmin").GetBoolean());
    }

    [Fact]
    public void AdminModeLendsNoRightsToOrdinaryPrograms()
    {
        Assert.Equal(AppLaunchRoute.Direct,
            AgentModeRules.InitialRoute(admin: false, realExecutable: true));
        Assert.Equal(AppLaunchRoute.DeElevated,
            AgentModeRules.InitialRoute(admin: true, realExecutable: true));
        // A scheme is the shell's to route in either mode.
        Assert.Equal(AppLaunchRoute.Direct,
            AgentModeRules.InitialRoute(admin: true, realExecutable: false));
        // Only the program's own manifest demanding rights goes
        // elevated; a failed token call refuses whole.
        Assert.Equal(AppLaunchRoute.Elevated, AgentModeRules.AfterDeElevationFailure(740));
        Assert.Equal(AppLaunchRoute.Refuse, AgentModeRules.AfterDeElevationFailure(5));
        Assert.Equal(AppLaunchRoute.Refuse, AgentModeRules.AfterDeElevationFailure(1314));
        Assert.Equal("Admin", AgentModeRules.ModeName(true));
        Assert.Equal("Non-admin", AgentModeRules.ModeName(false));
        Assert.Contains("Admin mode", AgentModeRules.AlreadyRunningMessage(true));
        Assert.Contains("Non-admin mode", AgentModeRules.AlreadyRunningMessage(false));
        Assert.Contains("already running", AgentModeRules.AlreadyRunningMessage(null));
    }

    [Fact]
    public void OnlyTheFixedTaskManagerStartsWithTheAdminAgentsRights()
    {
        // Windows auto-elevates its own Task Manager from either
        // mode; the Admin agent starts that fixed shortcut with its
        // own rights so it can also close it gracefully.
        Assert.Equal(AppLaunchRoute.Elevated,
            AgentModeRules.FixedShortcutRoute(
                admin: true, DeckActions.TaskManager, realExecutable: true));
        // Non-admin is unchanged, and a Task Manager that is not a
        // real executable file gets no elevated route.
        Assert.Equal(AppLaunchRoute.Direct,
            AgentModeRules.FixedShortcutRoute(
                admin: false, DeckActions.TaskManager, realExecutable: true));
        Assert.Equal(AppLaunchRoute.Direct,
            AgentModeRules.FixedShortcutRoute(
                admin: true, DeckActions.TaskManager, realExecutable: false));
        // Every other fixed executable stays de-elevated in admin
        // mode, Explorer above all; the schemes stay the shell's.
        foreach (var id in DeckActions.AppIds.Where(
                     id => id != DeckActions.TaskManager))
        {
            Assert.Equal(AppLaunchRoute.DeElevated,
                AgentModeRules.FixedShortcutRoute(admin: true, id, realExecutable: true));
            Assert.Equal(AppLaunchRoute.Direct,
                AgentModeRules.FixedShortcutRoute(admin: true, id, realExecutable: false));
        }

        // No id outside the fixed catalogue is an exception either.
        Assert.Equal(AppLaunchRoute.DeElevated,
            AgentModeRules.FixedShortcutRoute(admin: true, "custom", realExecutable: true));
    }

    [Fact]
    public void TheLocationDeviceSwitchIsTheAdminAgentsAlone()
    {
        // Device off: unavailable without rights, a real tap with
        // them, off either way until Windows says otherwise.
        Assert.Equal(new ToggleReading(false, false, "Device off", "device-off"),
            LocationRules.Evaluate(null, null, "Deny", "Allow"));
        Assert.Equal(new ToggleReading(true, false, "Device off", "device-off"),
            LocationRules.Evaluate(null, null, "Deny", "Allow", admin: true));
        // A policy lock outranks administrator rights.
        Assert.False(LocationRules.Evaluate(1, null, "Deny", "Allow", admin: true).Available);
        Assert.False(LocationRules.Evaluate(null, 2, "Deny", "Allow", admin: true).Available);
        // An unknown device state is still unknown elevated.
        Assert.False(LocationRules.Evaluate(null, null, "Maybe", "Allow", admin: true).Available);
    }
}
