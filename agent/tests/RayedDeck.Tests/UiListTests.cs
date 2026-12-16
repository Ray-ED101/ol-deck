using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The 2026-12-16 UI list's pure rules: rounded rectangles
/// rather than WinUI ellipses, a phone that uses its canvas, readable
/// words on the deck's own accent, no sample subtitle nobody set, an
/// editable hardware name, and the page-cycle flag on the wire.</summary>
public class UiListTests
{
    private static bool Parse(JsonNode node, out PanelConfigDocument? document)
    {
        using var json = JsonDocument.Parse(node.ToJsonString());
        return PanelConfigCodec.TryParse(json.RootElement, out document, out _);
    }

    [Fact]
    public void PageCycleDefaultsTrueRoundTripsAndRefusesNonBools()
    {
        Assert.True(new PanelSettings().PageCycleEnabled);
        foreach (var enabled in new[] { true, false })
        {
            var document = PanelConfigTests.Rich() with
            {
                Settings = PanelConfigTests.Rich().Settings with
                {
                    PageCycleEnabled = enabled,
                },
            };
            var json = PanelConfigCodec.ToJson(document);
            Assert.Equal(enabled, json["settings"]!["pageCycleEnabled"]!.GetValue<bool>());
            Assert.True(Parse(json, out var parsed));
            Assert.Equal(enabled, parsed!.Settings.PageCycleEnabled);
            Assert.True(PanelConfigRules.TryValidate(parsed, out var safe, out _));
            Assert.Equal(enabled, safe!.Settings.PageCycleEnabled);
        }

        // An old document without the key is the old behaviour.
        var old = PanelConfigCodec.ToJson(PanelConfigTests.Rich());
        old["settings"]!.AsObject().Remove("pageCycleEnabled");
        Assert.True(Parse(old, out var legacy));
        Assert.True(legacy!.Settings.PageCycleEnabled);

        foreach (var bad in new JsonNode?[] { "yes", 1, null })
        {
            var json = PanelConfigCodec.ToJson(PanelConfigTests.Rich());
            json["settings"]!["pageCycleEnabled"] = bad?.DeepClone();
            Assert.False(Parse(json, out _));
        }
    }

    [Fact]
    public void RadiiAreRoundedRectanglesAndNestedCurvesStayParallel()
    {
        foreach (var radius in new[]
                 {
                     EditorDesign.ControlRadius, EditorDesign.ChipRadius,
                     EditorDesign.SegmentedRadius, EditorDesign.SegmentedItemRadius,
                     EditorDesign.CardRadius, EditorDesign.DialogRadius,
                 })
        {
            Assert.InRange(radius, 8, 12);
        }

        Assert.Equal(EditorDesign.SegmentedRadius - EditorDesign.SegmentedPadding,
            EditorDesign.SegmentedItemRadius);
        Assert.Equal(0, EditorDesign.NestedRadius(8, 20));
        Assert.Equal(8, EditorDesign.NestedRadius(12, 4));
    }

    [Fact]
    public void WordsOnAnyDeckAccentStayReadable()
    {
        foreach (var accent in PanelConfigRules.AccentColours.Values
                     .Concat(["#000000", "#123456", "#FFEE00", "#777777"]))
        {
            var words = EditorDesign.OnAccent(accent);
            Assert.True(EditorDesign.Contrast(accent, words) >= 4.5,
                $"{words} on {accent} is {EditorDesign.Contrast(accent, words):0.0}:1");
        }

        // The screenshot's purple takes near-black, a white deck too,
        // the shipped blue keeps white.
        Assert.Equal("#000000", EditorDesign.OnAccent("#BF5AF2"));
        Assert.Equal("#000000", EditorDesign.OnAccent("#FFFFFF"));
        Assert.Equal("#FFFFFF", EditorDesign.OnAccent("#0A4D8C"));
    }

    [Theory]
    // The screenshot's canvas, the minimum window's, a roomy one, a
    // short wide one where height binds, and a sliver.
    [InlineData(880, 650)]
    [InlineData(496, 500)]
    [InlineData(1300, 800)]
    [InlineData(1000, 300)]
    [InlineData(180, 140)]
    public void ThePhoneUsesItsCanvasAndNothingIsCutOff(double width, double height)
    {
        var phone = new PhoneDimensions(2520, 1080, 420);
        var (x, y, w, h, header) = WindowLayout.PhonePlacement(width, height, phone);
        Assert.Equal(2520.0 / 1080, w / h, 6);
        // Bezel and the size label under it, all inside the canvas.
        Assert.True(x - WindowLayout.PhoneBezel >= 0);
        Assert.True(y - WindowLayout.PhoneBezel >= 0);
        Assert.True(x + w + WindowLayout.PhoneBezel <= width + 0.001);
        Assert.True(y + h + WindowLayout.PhoneLabelHeight <= height + 0.001);
        Assert.True(header > 0 && header < h);
        // As large as it fits: one side binds, within the margins.
        var widthBound = w >= width - (WindowLayout.PhoneCanvasMargin
            + WindowLayout.PhoneBezel) * 2 - 0.001;
        var heightBound = h >= height - WindowLayout.PhoneLabelHeight
            - (WindowLayout.PhoneCanvasMargin + WindowLayout.PhoneBezel) * 2 - 0.001;
        Assert.True(widthBound || heightBound, $"{w}x{h} in {width}x{height}");
    }

    [Fact]
    public void ThePhoneKeepsTheSizeTheUserCalledPerfect()
    {
        // The 2026-12-16 screenshot measured: a 1408x853 window,
        // 1406 of client, an 85 rail leaving a 1321 grid, 232 + 280
        // + 16 of splitters, a 793 canvas column, 773 inside its
        // 10-unit padding, a 755x324 phone. The user said that ratio
        // is perfect even with the top and bottom gap, so this holds
        // the size exactly against any later "hero phone" idea.
        var (library, canvas, inspector) = WindowLayout.EditorColumns(1406 - 85);
        Assert.Equal(232, library);
        Assert.Equal(280, inspector);
        Assert.Equal(793, canvas);
        var (_, _, w, h, _) = WindowLayout.PhonePlacement(
            canvas - WindowLayout.EditorCanvasPadding * 2, 700,
            new PhoneDimensions(2520, 1080, 420));
        Assert.Equal(755, w, 3);
        Assert.Equal(755 * 1080.0 / 2520, h, 3);
        // The minimum window's grid, rail and all.
        var (minLibrary, minCanvas, minInspector) =
            WindowLayout.EditorColumns(WindowLayout.MinimumEditorWidth - 85);
        Assert.Equal(232, minLibrary);
        Assert.Equal(280, minInspector);
        Assert.Equal(411, minCanvas);
    }

    [Fact]
    public void EveryInspectorRowFitsItsContentScrollbarIncluded()
    {
        // Content is the panel less 12+4 padding and a 14 scrollbar
        // lane. The colour row's pieces are fixed but the wheel, so
        // they add up to the content exactly -- the screenshot's
        // 42+Auto+92 ran its hex box off the window.
        foreach (var inspector in new[]
                 { WindowLayout.EditorInspectorWidth, WindowLayout.EditorInspectorFloor })
        {
            var content = WindowLayout.EditorInspectorContent(inspector);
            Assert.Equal(content, WindowLayout.EditorSwatchWidth
                + WindowLayout.EditorWheelWidth(inspector)
                + WindowLayout.EditorHexWidth + WindowLayout.EditorRowGap * 2, 6);
            Assert.True(WindowLayout.EditorWheelWidth(inspector) >= 80,
                $"wheel {WindowLayout.EditorWheelWidth(inspector)} at {inspector}");
            Assert.Equal(content,
                WindowLayout.EditorRectFieldWidth(inspector) * 4
                + WindowLayout.EditorRowGap * 3, 6);
            Assert.True(WindowLayout.EditorRectFieldWidth(inspector) >= 44);
        }

        Assert.Equal(250, WindowLayout.EditorInspectorContent(280));
        Assert.Equal(210, WindowLayout.EditorInspectorContent(240));
    }

    [Fact]
    public void ALibraryPreviewKeepsTheTilesRealAspect()
    {
        var phone = new PhoneDimensions(2520, 1080, 420);
        // Now playing 25x11 and Storage 18x11, the screenshot's
        // squished strips (248x70 and 248x98 through a 1.55 factor):
        // the whole 250 content, cells 1.29 wider than tall.
        var media = WindowLayout.TilePreviewSize(250, 25, 11, phone);
        Assert.Equal(250, media.Width, 3);
        Assert.InRange(media.Height, 84, 87);
        var storage = WindowLayout.TilePreviewSize(250, 18, 11, phone);
        Assert.InRange(storage.Height, 116, 120);
        var clock = WindowLayout.TilePreviewSize(250, 14, 13, phone);
        Assert.InRange(clock.Height, 177, 182);
        // Every kind's default: inside the content, never a sliver,
        // never taller than the cap, aspect kept.
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            var (cellsWide, cellsTall) = PanelLayoutRules.DefaultSize(kind);
            var (w, h) = WindowLayout.TilePreviewSize(250, cellsWide, cellsTall, phone);
            Assert.True(w <= 250.001 && h <= 260.001 && h >= 60, $"{kind} {w}x{h}");
        }
    }

    [Fact]
    public void TheOwnColourWheelArithmeticRoundTrips()
    {
        Assert.Equal((255, 0, 0), EditorDesign.HsvToRgb(0, 1, 1));
        Assert.Equal((0, 255, 0), EditorDesign.HsvToRgb(120, 1, 1));
        Assert.Equal((0, 0, 255), EditorDesign.HsvToRgb(240, 1, 1));
        Assert.Equal((255, 255, 255), EditorDesign.HsvToRgb(200, 0, 1));
        Assert.Equal((0, 0, 0), EditorDesign.HsvToRgb(200, 1, 0));
        // A pointer past the wheel is clamped, a hue past a turn wraps.
        Assert.Equal(EditorDesign.HsvToRgb(10, 1, 1), EditorDesign.HsvToRgb(370, 4, 2));
        foreach (var (r, g, b) in new[]
                 { (191, 90, 242), (41, 151, 255), (255, 179, 64), (128, 128, 128), (0, 0, 0) })
        {
            var (hue, saturation, value) = EditorDesign.RgbToHsv(r, g, b);
            var back = EditorDesign.HsvToRgb(hue, saturation, value);
            Assert.True(Math.Abs(back.R - r) <= 1 && Math.Abs(back.G - g) <= 1
                && Math.Abs(back.B - b) <= 1, $"{r},{g},{b} came back {back}");
        }
    }

    [Fact]
    public void NoSampleSubtitleWhereTheUserSetNone()
    {
        var settings = new PanelSettings();
        foreach (var kind in new[]
                 {
                     TileKind.Storage, TileKind.Processes,
                     TileKind.Shortcuts, TileKind.Media,
                 })
        {
            var tile = PanelLayoutTests.Sample(kind, "t");
            Assert.Equal(string.Empty,
                StaticTilePreview.For(tile, settings).Texts["subtitle"]);
            var own = tile with
            {
                Config = tile.Config with { SubtitleOverride = "Mine" },
            };
            Assert.Equal("Mine",
                StaticTilePreview.For(own, settings).Texts["subtitle"]);
        }
    }

    [Fact]
    public void HardwareNamesAreTheUsersOrTheSampleNeverAnOrphanEngine()
    {
        var settings = new PanelSettings();
        var tiles = new[]
        {
            new PanelTile("c", TileKind.Cpu, new(0, 0, 16, 13)),
            new PanelTile("h", TileKind.CpuHistory, new(0, 0, 16, 13)),
            new PanelTile("g", TileKind.Gpu, new(0, 0, 16, 13)),
            new PanelTile("s", TileKind.Stat, new(0, 0, 11, 11),
                new TileConfig { Stat = StatMetric.Cpu }),
            new PanelTile("t", TileKind.Stat, new(0, 0, 11, 11),
                new TileConfig { Stat = StatMetric.Gpu }),
        };
        foreach (var tile in tiles)
        {
            var hardware = StaticTilePreview.HardwareOf(tile);
            Assert.NotNull(hardware);
            Assert.Equal($"Sample {hardware}", StaticTilePreview.HardwareTitle(tile));
            var named = tile with
            {
                Config = tile.Config with { TitleOverride = "My chip" },
            };
            Assert.Equal("My chip", StaticTilePreview.HardwareTitle(named));
            var detail = StaticTilePreview.For(tile, settings).Detail;
            // The phone's wording names the engine with what it
            // belongs to ("VRAM · 3D engine", "GPU · 3D · 62°C"),
            // never an orphan "3D" floating alone.
            Assert.NotEqual("3D", detail);
            Assert.True(!detail.Contains("3D")
                || detail.Contains("VRAM") || detail.Contains("GPU"));
            Assert.DoesNotContain("Sample", detail);
        }

        Assert.Null(StaticTilePreview.HardwareOf(
            new PanelTile("m", TileKind.Memory, new(0, 0, 11, 11))));
        Assert.Null(StaticTilePreview.HardwareOf(new PanelTile(
            "p", TileKind.Stat, new(0, 0, 11, 11),
            new TileConfig { Stat = StatMetric.Ping })));
        // The graphs use their room: a real swing on the 0-100 scale,
        // not the screenshot's low flat line.
        Assert.True(StaticTilePreview.CpuSeries.Max()
            - StaticTilePreview.CpuSeries.Min() >= 50);
        Assert.True(StaticTilePreview.GpuSeries.Max()
            - StaticTilePreview.GpuSeries.Min() >= 50);
    }
}
