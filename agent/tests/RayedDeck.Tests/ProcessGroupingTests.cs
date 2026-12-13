using RayedDeck.Core;

namespace RayedDeck.Tests;

public class ProcessGroupingTests
{
    [Fact]
    public void DuplicateProcessesAreSummedIntoOneRowPerApp()
    {
        // The screenshot case: chrome and brave each appeared twice.
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("chrome", 6.0, 500_000_000),
                new ProcessState("brave", 4.0, 300_000_000),
                new ProcessState("XperiaSysMon", 2.0, 80_000_000),
                new ProcessState("chrome", 3.5, 250_000_000),
                new ProcessState("brave", 1.5, 120_000_000),
                new ProcessState("chrome", 0.5, 50_000_000),
            ],
            count: 6);

        Assert.Equal(
            [
                new ProcessState("chrome", 10.0, 800_000_000),
                new ProcessState("brave", 5.5, 420_000_000),
                new ProcessState("XperiaSysMon", 2.0, 80_000_000),
            ],
            top);
    }

    [Fact]
    public void GroupingIgnoresCaseAndShowsTheMostCommonCasing()
    {
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("Chrome", 1.0, 100),
                new ProcessState("chrome", 2.0, 200),
                new ProcessState("CHROME", 3.0, 300),
                new ProcessState("chrome", 4.0, 400),
            ],
            count: 6);

        Assert.Equal([new ProcessState("chrome", 10.0, 1000)], top);

        // A casing tie keeps the spelling seen first, not an arbitrary one.
        var tie = ProcessGrouping.TopByApp(
            [new ProcessState("Code", 1.0, 100), new ProcessState("code", 1.0, 100)],
            count: 6);
        Assert.Equal("Code", tie[0].Name);
    }

    [Fact]
    public void TopNIsTakenAfterGroupingSoAGroupedAppCanOutrankOthers()
    {
        // No single chrome process makes the top two, but chrome together
        // is the busiest app. Merging displayed rows would lose it entirely.
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("Premiere", 20.0, 2_000_000_000),
                new ProcessState("Code", 19.0, 900_000_000),
                new ProcessState("chrome", 8.0, 400_000_000),
                new ProcessState("chrome", 8.0, 300_000_000),
                new ProcessState("chrome", 8.0, 200_000_000),
            ],
            count: 2);

        Assert.Equal(["chrome", "Premiere"], top.Select(p => p.Name));
        Assert.Equal(24.0, top[0].CpuPercent);
        Assert.Equal(900_000_000, top[0].MemoryBytes);
    }

    [Fact]
    public void GroupedCpuIsClampedTo100AndBadReadingsDoNotPoisonTheSum()
    {
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("chrome", 70.0, 100),
                new ProcessState("chrome", 50.0, 100),
                new ProcessState("brave", double.NaN, 100),
                new ProcessState("brave", -5.0, 100),
                new ProcessState("brave", 10.0, 100),
            ],
            count: 6);

        Assert.Equal(100.0, top[0].CpuPercent);
        Assert.Equal(10.0, top[1].CpuPercent);
    }

    [Fact]
    public void PercentsAreRoundedOnlyAfterSumming()
    {
        // Three helpers at 0.04% each would each round to 0.0 alone.
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("chrome", 0.04, 100),
                new ProcessState("chrome", 0.04, 100),
                new ProcessState("chrome", 0.04, 100),
            ],
            count: 6);

        Assert.Equal(0.1, top[0].CpuPercent);
    }

    [Fact]
    public void OrderingIsCpuThenMemoryThenName()
    {
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("zeta", 5.0, 100),
                new ProcessState("alpha", 5.0, 100),
                new ProcessState("brave", 5.0, 300),
                new ProcessState("chrome", 9.0, 50),
                new ProcessState("idle-ish", 0.0, 9_999),
            ],
            count: 6);

        Assert.Equal(["chrome", "brave", "alpha", "zeta", "idle-ish"], top.Select(p => p.Name));
    }

    [Fact]
    public void BeforeTheFirstCpuDeltaTheListRanksByGroupedMemory()
    {
        // The sampler's first pass has no previous reading, so every CPU
        // percent is 0 and grouped memory decides, as it did per process.
        var top = ProcessGrouping.TopByApp(
            [
                new ProcessState("Code", 0.0, 900),
                new ProcessState("chrome", 0.0, 400),
                new ProcessState("chrome", 0.0, 400),
                new ProcessState("chrome", 0.0, 400),
                new ProcessState("brave", 0.0, 100),
            ],
            count: 2);

        Assert.Equal(
            [new ProcessState("chrome", 0.0, 1200), new ProcessState("Code", 0.0, 900)],
            top);
    }

    [Fact]
    public void EmptySingleAndNonPositiveCounts()
    {
        Assert.Empty(ProcessGrouping.TopByApp([], count: 6));
        Assert.Empty(ProcessGrouping.TopByApp([new ProcessState("chrome", 1.0, 100)], count: 0));
        Assert.Equal(
            [new ProcessState("chrome", 1.2, 100)],
            ProcessGrouping.TopByApp([new ProcessState("chrome", 1.24, 100)], count: 6));
    }
}
