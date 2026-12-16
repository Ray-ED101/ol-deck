using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.2: sampling continuous again exactly as v0.7.0 ran it,
/// the GPU counters never discarded for a LUID disagreement, the GPU
/// diagnostic carrying counts and status codes and nothing personal,
/// the state contract populated, and the PC editor's static sample
/// complete for every element of every tile.</summary>
public class V072Tests
{
    [Fact]
    public void SamplingIsContinuousWithNoWatcherToConsult()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), SamplingCadence.Tick);
        Assert.Equal(2, SamplingCadence.ProcessesEveryTicks);
        for (long tick = 1; tick <= 120; tick++)
        {
            // CPU, network and GPU on every tick, first to last: a
            // phone connecting at tick 120 finds a filled history.
            Assert.True(SamplingCadence.SystemOnTick(tick));
            Assert.Equal(tick % 2 == 0, SamplingCadence.ProcessesOnTick(tick));
        }

        Assert.False(SamplingCadence.SystemOnTick(0));
        Assert.False(SamplingCadence.ProcessesOnTick(0));
    }

    [Fact]
    public void CounterEnginesStandWhenNoDescribedLuidMatches()
    {
        var described = new GpuAdapterKey(0, 0x1111, 0);
        var counter = new GpuAdapterKey(0, 0x2222, 0);
        var adapters = GpuAggregation.Adapters(
            [new GpuEngineReading(10, counter, 0, "3D", 57)],
            [new GpuMemoryReading(counter, 3_500_000_000)],
            [],
            [new GpuAdapterDescription(
                described.LuidHigh, described.LuidLow, "Sample GPU",
                8_000_000_000, 16_000_000_000)]);

        // The measured load is not discarded for a named zero: it
        // stands unnamed, with its measured bytes and no invented
        // total, and the selector shows it because it is the busy one.
        var measured = Assert.Single(adapters, a => a.Key == counter);
        Assert.Null(measured.Name);
        Assert.Equal(57.0, measured.UtilizationPercent);
        Assert.Equal("3D", measured.EngineName);
        Assert.Equal(3_500_000_000, measured.DedicatedUsedBytes);
        Assert.Null(measured.DedicatedTotalBytes);
        Assert.Equal(counter, new GpuAdapterSelector().Select(adapters).Selected!.Key);
    }

    [Fact]
    public void ADescribedMatchStillKeepsSoftwareLuidsOut()
    {
        var real = new GpuAdapterKey(0, 0x1111, 0);
        var warp = new GpuAdapterKey(0, 0x9999, 0);
        var adapters = GpuAggregation.Adapters(
            [
                new GpuEngineReading(10, real, 0, "3D", 8),
                new GpuEngineReading(11, warp, 0, "3D", 100),
            ],
            [], [],
            [new GpuAdapterDescription(0, 0x1111, "GPU", 8_000_000_000, null)]);
        Assert.Equal([real], adapters.Select(a => a.Key));
    }

    [Theory]
    [InlineData("  pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D  ")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_1_engtype_Video-Decode")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_2_engtype_New Engine")]
    public void EngineNameVariantsDriversWriteStillParse(string instance) =>
        Assert.True(GpuCounterNames.TryParseEngine(instance, 10, out _));

    [Fact]
    public void TheGpuDiagnosticIsFixedWordsStatusCodesAndCountsOnly()
    {
        var line = new GpuDiagnostic(
            GpuDiagnostic.NoValidEngines, 0, 0x800007D5, 312, 0, 0, 2).Format();
        Assert.Equal(
            "reason=no-valid-engines collect=0x00000000 array=0x800007D5 "
            + "instances=312 valid=0 parsed=0 dxgi=2",
            line);
        // A reason outside the fixed list — an instance name with a
        // process id in it, say — is replaced, never written.
        var careless = new GpuDiagnostic(
            "pid_17408_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D").Format();
        Assert.Contains("reason=unknown", careless);
        Assert.DoesNotContain("17408", careless);
        Assert.DoesNotContain("pid", careless);
    }

    [Fact]
    public void TheDirectPerAppGpuRuleIsTheRuleAgain()
    {
        var adapter = new GpuAdapterKey(0, 1, 0);
        var readings = new GpuProcessReadings(adapter,
        [
            new(10, adapter, 0, "3D", 40),
            new(10, adapter, 0, "3D", 30), // repeated: the larger stands
            new(11, adapter, 0, "3D", 35),
            new(11, adapter, 1, "Copy", 90),
            new(12, new GpuAdapterKey(0, 2, 0), 0, "3D", 99),
        ]);
        Assert.Equal(40.0, GpuAggregation.AppPercent(readings, [10]));
        Assert.Equal(90.0, GpuAggregation.AppPercent(readings, [10, 11]));
        Assert.Equal(0.0, GpuAggregation.AppPercent(readings, [12]));
        Assert.Equal(0.0, GpuAggregation.AppPercent(readings, []));
    }

    [Fact]
    public void TheStateContractCarriesCpuGpuHistoryAndTemperatures()
    {
        var state = new StateResponse(
            "PC", 3600, 42.5, [40, 42.5],
            new MemoryState(16_000_000_000, 10_000_000_000),
            new NetworkState(1000, 500, [900, 1000], 18),
            [], [], new VolumeState(true, 65, false, "Speakers"),
            new MediaState(false, null, null, false, null, null, null, false),
            [], null, null,
            new GpuState(true, "Sample GPU", 57, [50, 57], "3D",
                3_500_000_000, 8_000_000_000, null, null, 62),
            new AppAudioState(true, "Speakers", []),
            CpuTemperatureCelsius: null);
        // The agent's own HTTP JSON policy.
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(state,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var root = json.RootElement;
        Assert.Equal(42.5, root.GetProperty("cpuPercent").GetDouble());
        Assert.Equal(2, root.GetProperty("cpuHistory").GetArrayLength());
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("cpuTemperatureCelsius").ValueKind);
        var gpu = root.GetProperty("gpu");
        Assert.True(gpu.GetProperty("available").GetBoolean());
        Assert.Equal(57, gpu.GetProperty("utilizationPercent").GetDouble());
        Assert.Equal(2, gpu.GetProperty("history").GetArrayLength());
        Assert.Equal("3D", gpu.GetProperty("engineName").GetString());
        Assert.Equal(62, gpu.GetProperty("temperatureCelsius").GetDouble());
        Assert.Equal(18, root.GetProperty("network").GetProperty("pingMs").GetInt32());
    }

    private static IEnumerable<PanelTile> EveryTile()
    {
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            if (kind != TileKind.Stat)
            {
                yield return PanelLayoutTests.Sample(kind, "t");
                continue;
            }

            foreach (var metric in Enum.GetValues<StatMetric>())
            {
                foreach (var style in PanelLayoutRules.StatStyles(metric))
                {
                    yield return PanelLayoutTests.Sample(kind, "t") with
                    {
                        Config = new TileConfig
                        {
                            Stat = metric,
                            Style = style,
                            Drive = metric == StatMetric.Drive ? "C:" : null,
                        },
                    };
                }
            }
        }
    }

    [Fact]
    public void EveryElementOfEveryTileHasVisibleSampleContent()
    {
        foreach (var tile in EveryTile())
        {
            var sample = StaticTilePreview.For(tile, new PanelSettings());
            Assert.Equal(StaticTilePreview.ElementsFor(tile), sample.Elements);
            Assert.NotEmpty(sample.Elements);
            foreach (var id in sample.Elements)
            {
                var visible = id switch
                {
                    "title" => PanelLayoutRules.Title(tile).Length > 0,
                    "subtitle" => PanelLayoutRules.Subtitle(tile).Length > 0,
                    "value" => sample.Value.Length > 0,
                    "detail" => sample.Detail.Length > 0,
                    "body" => sample.Body.Length > 0,
                    // A waveform, not axes and not a flat line.
                    "graph" => sample.Series.Count >= 2
                        && sample.Series.Distinct().Count() > 4,
                    "bar" => sample.BarFraction is > 0 and <= 1,
                    "icon" => PanelLayoutRules.Title(tile).Length > 0,
                    "artwork" => true, // Drawn shape with its note.
                    "progress" => sample.ProgressFraction is > 0 and < 1,
                    "slider" => sample.VolumeFraction > 0,
                    "sort" => StaticTilePreview.ProcessChips.Count == 3,
                    "previous" or "play" or "next" => true, // Drawn shapes.
                    "master" => sample.Faders.Count == 10
                        && sample.Faders[0].Label == "Master",
                    _ => sample.Texts.GetValueOrDefault(id)?.Length > 0
                        || (id.StartsWith("button", StringComparison.Ordinal)
                            && PanelLayoutRules.ShortcutLabel(
                                tile, int.Parse(id[6..]) - 1).Length > 0)
                        || (id.StartsWith("row", StringComparison.Ordinal)
                            && int.Parse(id[3..]) - 1 < sample.Rows.Count
                            && sample.Rows[int.Parse(id[3..]) - 1].Label.Length > 0
                            && sample.Rows[int.Parse(id[3..]) - 1].Value.Length > 0)
                        || (id.StartsWith("channel", StringComparison.Ordinal)
                            && int.Parse(id[7..]) < sample.Faders.Count
                            && sample.Faders[int.Parse(id[7..])].Label.Length > 0)
                        || (id.StartsWith("display", StringComparison.Ordinal)
                            && int.Parse(id[7..]) - 1 < sample.Faders.Count
                            && sample.Faders[int.Parse(id[7..]) - 1].Label.Length > 0),
                };
                Assert.True(visible,
                    $"{tile.Kind} {tile.Config.Stat} {tile.Config.Style}: {id} is blank");
            }
        }
    }

    [Fact]
    public void TheSampleIsThePhonesShapesInFixedNumbers()
    {
        var settings = new PanelSettings();
        StaticTileSample Of(TileKind kind) =>
            StaticTilePreview.For(PanelLayoutTests.Sample(kind, "t"), settings);

        Assert.Equal("9:45 PM", Of(TileKind.Clock).Value);
        Assert.Equal("Tuesday, 15 December", Of(TileKind.Clock).Texts["date"]);
        Assert.Equal("42%", Of(TileKind.Cpu).Value);
        Assert.Equal("58°C", Of(TileKind.Cpu).Texts["temperature"]);
        Assert.Equal("57%", Of(TileKind.Gpu).Value);
        Assert.Equal("54%", Of(TileKind.Gpu).BarLabel);
        Assert.Equal("62°C", Of(TileKind.Gpu).Texts["temperature"]);
        Assert.Contains("VRAM", Of(TileKind.Gpu).Detail);
        Assert.Equal("18 ms", Of(TileKind.SystemNetwork).Texts["ping"]);
        Assert.Contains("Sample Artist", Of(TileKind.Media).Body);
        Assert.Equal("65%", Of(TileKind.Volume).Value);
        Assert.Equal(["CPU", "RAM", "GPU"], StaticTilePreview.ProcessChips);
        Assert.Equal("Static preview — sample values", StaticTilePreview.Label);
        // Deterministic: the same tile, the same sample, every open.
        Assert.Equal(Of(TileKind.Gpu).Series, Of(TileKind.Gpu).Series);
        Assert.Equal(Of(TileKind.Cpu).Value, Of(TileKind.Cpu).Value);
    }

    [Fact]
    public void TheUsersWordsStayRealInTheStaticPreview()
    {
        var cpu = PanelLayoutTests.Sample(TileKind.Cpu, "t") with
        {
            Config = new TileConfig
            {
                TitleOverride = "Processor",
                SubtitleOverride = "My own line",
            },
        };
        Assert.Equal("Processor", PanelLayoutRules.Title(cpu));
        Assert.Equal("My own line",
            StaticTilePreview.For(cpu, new PanelSettings()).Detail);

        var note = PanelLayoutTests.Sample(TileKind.Note, "t");
        Assert.Equal("- one\ntwo",
            StaticTilePreview.For(note, new PanelSettings()).Body);
        var blank = note with { Config = new TileConfig() };
        Assert.Contains("- First point",
            StaticTilePreview.For(blank, new PanelSettings()).Body);

        // The clock keeps the phone's settings: 24-hour, seconds, no date.
        var clock = StaticTilePreview.For(
            PanelLayoutTests.Sample(TileKind.Clock, "t"),
            new PanelSettings
            {
                Use24HourClock = true,
                ShowClockSeconds = true,
                ShowClockDate = false,
            });
        Assert.Equal("21:45:08", clock.Value);
        Assert.Contains("uptime", clock.Detail);
    }

    [Fact]
    public void AStatShowsItsGraphOrBarOnlyInThatStyle()
    {
        PanelTile Stat(StatStyle style) => PanelLayoutTests.Sample(TileKind.Stat, "t") with
        {
            Config = new TileConfig { Stat = StatMetric.Cpu, Style = style },
        };
        Assert.Equal(["title", "value", "detail"],
            StaticTilePreview.ElementsFor(Stat(StatStyle.Number)));
        Assert.Contains("graph", StaticTilePreview.ElementsFor(Stat(StatStyle.Graph)));
        Assert.DoesNotContain("bar", StaticTilePreview.ElementsFor(Stat(StatStyle.Graph)));
        Assert.Contains("bar", StaticTilePreview.ElementsFor(Stat(StatStyle.Meter)));
        Assert.DoesNotContain("graph", StaticTilePreview.ElementsFor(Stat(StatStyle.Meter)));
    }
}
