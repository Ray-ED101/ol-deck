using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The GPU figures without a GPU: counter names as Windows
/// writes them, one adapter made from every process's engines, which
/// adapter a hybrid PC shows, and the per-app ranking joined to the
/// process sample.</summary>
public class GpuTests
{
    private static readonly GpuAdapterKey Integrated = new(0, 0x1BD79, 0);
    private static readonly GpuAdapterKey Discrete = new(0, 0x1C0D2, 0);

    private static GpuEngineReading Engine(
        int pid, GpuAdapterKey adapter, string type, double percent, int index = 0) =>
        new(pid, adapter, index, type, percent);

    private static GpuAdapterDescription Described(
        GpuAdapterKey key, string name, long? dedicated = 8_000_000_000,
        long? shared = 16_000_000_000) =>
        new(key.LuidHigh, key.LuidLow, name, dedicated, shared);

    [Fact]
    public void EngineInstancesParseAsWindowsWritesThem()
    {
        Assert.True(GpuCounterNames.TryParseEngine(
            "pid_17408_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D", 42.5,
            out var reading));
        Assert.Equal(
            new GpuEngineReading(17408, new GpuAdapterKey(0, 0xF3A8, 0), 0, "3D", 42.5),
            reading);

        // The case drivers actually vary in, a high LUID part, an engine
        // past the first, and a type nobody here has heard of.
        Assert.True(GpuCounterNames.TryParseEngine(
            "PID_4_LUID_0XFFFFFFFF_0X0000001A_PHYS_1_ENG_12_ENGTYPE_VideoDecode", 1,
            out var other));
        Assert.Equal(new GpuAdapterKey(0xFFFFFFFF, 0x1A, 1), other!.Adapter);
        Assert.Equal(12, other.EngineIndex);
        Assert.Equal("VideoDecode", other.EngineType);
        Assert.True(GpuCounterNames.TryParseEngine(
            "pid_9_luid_0x00000000_0x00000001_phys_0_eng_3_engtype_New_Engine", 1,
            out var unknown));
        Assert.Equal("New_Engine", unknown!.EngineType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("_Total")]
    [InlineData("pid_x_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_0_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_-4_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_4_luid_00000000_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_4_luid_0x000000000_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_4_luid_0xZZZZZZZZ_0x0000F3A8_phys_0_eng_0_engtype_3D")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_99999_eng_0_engtype_3D")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_0")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_")]
    [InlineData("pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D!")]
    [InlineData("luid_0x00000000_0x0000F3A8_phys_0")]
    public void EngineInstancesThatAreNotThatShapeAreRefused(string? instance) =>
        Assert.False(GpuCounterNames.TryParseEngine(instance, 10, out _));

    [Fact]
    public void AValueThatIsNotANumberIsRefusedWithItsInstance()
    {
        const string instance = "pid_4_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D";
        Assert.False(GpuCounterNames.TryParseEngine(instance, double.NaN, out _));
        Assert.False(GpuCounterNames.TryParseEngine(instance, double.PositiveInfinity, out _));
    }

    [Fact]
    public void AdapterMemoryInstancesParseAndNothingElseDoes()
    {
        Assert.True(GpuCounterNames.TryParseAdapter(
            "luid_0x00000000_0x0001C0D2_phys_0", out var key));
        Assert.Equal(Discrete, key);
        Assert.False(GpuCounterNames.TryParseAdapter(
            "luid_0x00000000_0x0001C0D2_phys_0_part_0", out _));
        Assert.False(GpuCounterNames.TryParseAdapter(
            "pid_4_luid_0x00000000_0x0001C0D2_phys_0", out _));
        Assert.False(GpuCounterNames.TryParseAdapter(null, out _));
    }

    [Fact]
    public void EngineTypesAreNamedInThePanelsWords()
    {
        Assert.Equal("3D", GpuCounterNames.EngineDisplayName("3d"));
        Assert.Equal("3D", GpuCounterNames.EngineDisplayName("3D"));
        Assert.Equal("Video decode", GpuCounterNames.EngineDisplayName("VideoDecode"));
        Assert.Equal("Video encode", GpuCounterNames.EngineDisplayName("videoencode"));
        Assert.Equal("Copy", GpuCounterNames.EngineDisplayName("Copy"));
        Assert.Equal("Compute", GpuCounterNames.EngineDisplayName("Compute"));
        // An unknown type is itself, cleaned, never a guess at a known one.
        Assert.Equal("New Engine", GpuCounterNames.EngineDisplayName("New_Engine"));
    }

    [Fact]
    public void UtilizationIsTheBusiestEngineTypeSummedOverProcesses()
    {
        var adapters = GpuAggregation.Adapters(
            [
                Engine(10, Discrete, "3D", 40.2),
                Engine(11, Discrete, "3d", 23.3),
                Engine(10, Discrete, "Copy", 90.0, index: 1),
                Engine(10, Discrete, "VideoDecode", 12.0, index: 2),
            ],
            [], [], [Described(Discrete, "RTX")]);

        // Copy is the busiest type and is named as copy: 3D's 63.5 and
        // copy's 90 never add up to a GPU past 100.
        Assert.Equal(90.0, adapters[0].UtilizationPercent);
        Assert.Equal("Copy", adapters[0].EngineName);

        var threeD = GpuAggregation.Adapters(
            [
                Engine(10, Discrete, "3D", 40.2),
                Engine(11, Discrete, "3d", 23.3),
                Engine(10, Discrete, "Copy", 10.0, index: 1),
            ],
            [], [], [Described(Discrete, "RTX")]);
        Assert.Equal(63.5, threeD[0].UtilizationPercent);
        Assert.Equal("3D", threeD[0].EngineName);
    }

    [Fact]
    public void ATypeIsCappedAndWildReadingsCannotCarryIt()
    {
        var adapters = GpuAggregation.Adapters(
            [
                Engine(10, Discrete, "3D", 80),
                Engine(11, Discrete, "3D", 80),
                Engine(12, Discrete, "Copy", 5000, index: 1),
                Engine(13, Discrete, "VideoDecode", -20, index: 2),
            ],
            [], [], [Described(Discrete, "RTX")]);

        // Two processes at 80 cap the type at 100; one wild counter is
        // clamped before its sum, so copy ties rather than wins, and the
        // tie names 3D.
        Assert.Equal(100.0, adapters[0].UtilizationPercent);
        Assert.Equal("3D", adapters[0].EngineName);
    }

    [Fact]
    public void ARepeatedInstanceIsOneReadingNotDoubleTheLoad()
    {
        var adapters = GpuAggregation.Adapters(
            [Engine(10, Discrete, "3D", 30), Engine(10, Discrete, "3d", 30)],
            [new GpuMemoryReading(Discrete, 100), new GpuMemoryReading(Discrete, 100)],
            [], [Described(Discrete, "RTX")]);
        Assert.Equal(30.0, adapters[0].UtilizationPercent);
        Assert.Equal(100, adapters[0].DedicatedUsedBytes);
    }

    [Fact]
    public void TheCatalogueIsWhoExistsWhenDxgiDescribedHardware()
    {
        var warp = new GpuAdapterKey(0, 0x9999, 0);
        var adapters = GpuAggregation.Adapters(
            [
                Engine(10, Integrated, "3D", 8),
                Engine(11, warp, "3D", 100),
            ],
            [new GpuMemoryReading(Discrete, 500_000_000)],
            [],
            [
                Described(Integrated, "Intel UHD", dedicated: null),
                Described(Discrete, "RTX"),
                // DXGI listing one adapter twice is one GPU.
                Described(Discrete, "RTX again"),
            ]);

        // The software renderer's LUID never becomes a GPU, and the
        // discrete card with no engine instance in a valid reading is
        // idle: a real zero, no engine named, its memory still its own.
        Assert.Equal(["Intel UHD", "RTX"], adapters.Select(a => a.Name));
        Assert.Equal(8.0, adapters[0].UtilizationPercent);
        Assert.Equal(0.0, adapters[1].UtilizationPercent);
        Assert.Null(adapters[1].EngineName);
        Assert.Equal(500_000_000, adapters[1].DedicatedUsedBytes);
        Assert.Equal(8_000_000_000, adapters[1].DedicatedTotalBytes);
    }

    [Fact]
    public void WithoutACatalogueTheCountersStandUnnamed()
    {
        var adapters = GpuAggregation.Adapters(
            [Engine(10, Discrete, "3D", 55)],
            [new GpuMemoryReading(Discrete, 123)],
            [new GpuMemoryReading(Discrete, 456)],
            []);
        var adapter = Assert.Single(adapters);
        Assert.Null(adapter.Name);
        Assert.Equal(55.0, adapter.UtilizationPercent);
        Assert.Equal(123, adapter.DedicatedUsedBytes);
        Assert.Null(adapter.DedicatedTotalBytes);
        Assert.Equal(456, adapter.SharedUsedBytes);
        Assert.Null(adapter.SharedTotalBytes);
    }

    [Fact]
    public void MemoryPoolsThatDisagreeShowNeitherFigure()
    {
        var adapters = GpuAggregation.Adapters(
            [Engine(10, Discrete, "3D", 5)],
            // Used past the pool DXGI described.
            [new GpuMemoryReading(Discrete, 9_000_000_000)],
            [new GpuMemoryReading(Discrete, -1)],
            [Described(Discrete, "RTX")]);
        Assert.Null(adapters[0].DedicatedUsedBytes);
        Assert.Null(adapters[0].DedicatedTotalBytes);
        Assert.Null(adapters[0].SharedUsedBytes);
        Assert.Equal(16_000_000_000, adapters[0].SharedTotalBytes);

        // An integrated GPU with no dedicated pool still shows the bytes
        // the counter measured, without a total invented for them.
        var integrated = GpuAggregation.Adapters(
            [Engine(10, Integrated, "3D", 5)],
            [new GpuMemoryReading(Integrated, 128_000_000)],
            [],
            [Described(Integrated, "Intel UHD", dedicated: null)]);
        Assert.Equal(128_000_000, integrated[0].DedicatedUsedBytes);
        Assert.Null(integrated[0].DedicatedTotalBytes);
    }

    [Fact]
    public void ALuidSplitOverPhysicalAdaptersKeepsItsNameAndLosesItsTotals()
    {
        var second = Discrete with { Physical = 1 };
        var adapters = GpuAggregation.Adapters(
            [Engine(10, Discrete, "3D", 20), Engine(10, second, "3D", 30)],
            [], [], [Described(Discrete, "Linked pair")]);
        Assert.Equal(2, adapters.Count);
        Assert.All(adapters, a => Assert.Equal("Linked pair", a.Name));
        Assert.All(adapters, a => Assert.Null(a.DedicatedTotalBytes));
        Assert.Equal([20.0, 30.0], adapters.Select(a => a.UtilizationPercent));
    }

    private static GpuAdapterReading Reading(
        GpuAdapterKey key, double percent, long? dedicated = null, int order = 0) =>
        new(key, "GPU", percent, "3D", null, dedicated, null, null, order);

    [Fact]
    public void TheFirstReadingShowsTheBusiestAndTiesAreDecided()
    {
        var selector = new GpuAdapterSelector();
        var (selected, changed) = selector.Select(
            [Reading(Integrated, 5, order: 0), Reading(Discrete, 60, order: 1)]);
        Assert.Equal(Discrete, selected!.Key);
        Assert.True(changed);

        // Both idle: the larger dedicated pool, then DXGI's order.
        var idle = new GpuAdapterSelector();
        Assert.Equal(Discrete, idle.Select(
        [
            Reading(Integrated, 0, dedicated: null, order: 0),
            Reading(Discrete, 0, dedicated: 8_000_000_000, order: 1),
        ]).Selected!.Key);
        var ordered = new GpuAdapterSelector();
        Assert.Equal(Integrated, ordered.Select(
            [Reading(Discrete, 0, order: 1), Reading(Integrated, 0, order: 0)])
            .Selected!.Key);
    }

    [Fact]
    public void TheShownAdapterIsStickyUntilAnotherIsClearlyTheWork()
    {
        var selector = new GpuAdapterSelector();
        selector.Select([Reading(Integrated, 20), Reading(Discrete, 0, order: 1)]);

        // A little busier, for as long as it likes, is not a switch: the
        // panel does not flap and the history stays one GPU's.
        for (var i = 0; i < 5; i++)
        {
            var (kept, changed) = selector.Select(
                [Reading(Integrated, 20), Reading(Discrete, 29, order: 1)]);
            Assert.Equal(Integrated, kept!.Key);
            Assert.False(changed);
        }

        // Clearly busier takes two readings in a row, and a reading back
        // inside the margin starts that count again.
        Assert.Equal(Integrated, selector.Select(
            [Reading(Integrated, 20), Reading(Discrete, 35, order: 1)]).Selected!.Key);
        Assert.Equal(Integrated, selector.Select(
            [Reading(Integrated, 20), Reading(Discrete, 22, order: 1)]).Selected!.Key);
        Assert.Equal(Integrated, selector.Select(
            [Reading(Integrated, 20), Reading(Discrete, 35, order: 1)]).Selected!.Key);
        var (switched, didChange) = selector.Select(
            [Reading(Integrated, 20), Reading(Discrete, 36, order: 1)]);
        Assert.Equal(Discrete, switched!.Key);
        Assert.True(didChange);
    }

    [Fact]
    public void AGameStartingSwitchesAtOnceAndADisappearingGpuToo()
    {
        var selector = new GpuAdapterSelector();
        selector.Select([Reading(Integrated, 8), Reading(Discrete, 0, order: 1)]);
        var (game, changed) = selector.Select(
            [Reading(Integrated, 10), Reading(Discrete, 85, order: 1)]);
        Assert.Equal(Discrete, game!.Key);
        Assert.True(changed);

        // The eGPU unplugged: nothing to be sticky to.
        var (left, leftChanged) = selector.Select([Reading(Integrated, 10)]);
        Assert.Equal(Integrated, left!.Key);
        Assert.True(leftChanged);

        // No adapters at all, and a reset after an unavailable stretch,
        // both start fresh rather than resuming an old history.
        Assert.Equal((null, true), selector.Select([]));
        Assert.True(selector.Select([Reading(Integrated, 10)]).Changed);
        selector.Reset();
        Assert.True(selector.Select([Reading(Integrated, 10)]).Changed);
    }

    [Fact]
    public void TheGpuRankingJoinsTheSameSampleByProcessAndGroupsApps()
    {
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessSample(10, "chrome", 5, 400),
                new ProcessSample(11, "chrome", 5, 400),
                new ProcessSample(12, "game", 30, 2_000),
                new ProcessSample(13, "Code", 10, 9_000),
            ],
            new GpuProcessReadings(Discrete,
            [
                Engine(10, Discrete, "3D", 20),
                Engine(11, Discrete, "3D", 15),
                Engine(10, Discrete, "VideoDecode", 50, index: 2),
                Engine(12, Discrete, "3D", 80),
                // Another adapter's load, and a process the sampler could
                // not read: neither makes or moves a row here.
                Engine(13, Integrated, "3D", 100),
                Engine(999, Discrete, "3D", 100),
            ]),
            count: 6);

        // Chrome's own busiest type is decode at 50, not 3D's 35 and not
        // the two added; Code used none of this GPU, a real zero.
        Assert.Equal(["game", "chrome", "Code"], rankings.Gpu!.Select(p => p.Name));
        Assert.Equal([80.0, 50.0, 0.0], rankings.Gpu!.Select(p => p.GpuPercent!.Value));
        // One grouping: the same rows in every list, GPU percent and all.
        Assert.Equal(rankings.Gpu![1], rankings.Cpu.Single(p => p.Name == "chrome"));
        Assert.Equal(10.0, rankings.Gpu[1].CpuPercent);
        Assert.Equal(800, rankings.Gpu[1].MemoryBytes);
        Assert.Equal("Code", rankings.Ram[0].Name);
    }

    [Fact]
    public void AnAppsTypeIsCappedAndTheGpuOrderIsFullyDecided()
    {
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessSample(10, "zeta", 5, 100),
                new ProcessSample(11, "alpha", 5, 100),
                new ProcessSample(12, "busy", 1, 100),
                new ProcessSample(13, "busy", 1, 100),
            ],
            new GpuProcessReadings(Discrete,
            [
                Engine(10, Discrete, "3D", 40),
                Engine(11, Discrete, "3D", 40),
                Engine(12, Discrete, "3D", 70),
                Engine(13, Discrete, "3D", 70),
            ]),
            count: 6);
        Assert.Equal(["busy", "alpha", "zeta"], rankings.Gpu!.Select(p => p.Name));
        Assert.Equal(100.0, rankings.Gpu![0].GpuPercent);
    }

    [Fact]
    public void NoGpuReadingIsNullEverywhereNeverZero()
    {
        var rankings = ProcessGrouping.Rankings(
            [new ProcessSample(10, "chrome", 5, 400)], null, count: 6);
        Assert.Null(rankings.Gpu);
        Assert.Null(rankings.Cpu[0].GpuPercent);
        Assert.Null(rankings.Ram[0].GpuPercent);

        // The plain shape, and a count of none, say the same.
        Assert.Null(ProcessGrouping.Rankings(
            [new ProcessState("chrome", 5, 400)], count: 6).Gpu);
        Assert.Empty(ProcessGrouping.Rankings(
            [new ProcessSample(10, "chrome", 5, 400)],
            new GpuProcessReadings(Discrete, []), count: 0).Gpu!);
    }
}
