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

    [Fact]
    public void RamRankingIsItsOwnListNotTheCpuListResorted()
    {
        // A quiet app holding most of the memory never makes the CPU
        // list at all, so re-sorting the displayed CPU rows by memory
        // would never find it. Both lists rank every grouped app.
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessState("Premiere", 30.0, 500_000_000),
                new ProcessState("chrome", 5.0, 900_000_000),
                new ProcessState("chrome", 5.0, 900_000_000),
                new ProcessState("Code", 10.0, 1_000_000_000),
                new ProcessState("Photoshop", 0.0, 2_000_000_000),
            ],
            count: 3);

        Assert.Equal(["Premiere", "chrome", "Code"], rankings.Cpu.Select(p => p.Name));
        Assert.Equal(
            [
                new ProcessState("Photoshop", 0.0, 2_000_000_000),
                new ProcessState("chrome", 10.0, 1_800_000_000),
                new ProcessState("Code", 10.0, 1_000_000_000),
            ],
            rankings.Ram);
        // One sample, one grouping: an app in both lists is the same row.
        Assert.Equal(rankings.Cpu[1], rankings.Ram[1]);
    }

    [Fact]
    public void RamTopNIsTakenAfterGroupingSoAGroupedAppCanOutrankOthers()
    {
        // No single chrome process holds enough memory for the top two,
        // but chrome together holds the most.
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessState("Premiere", 1.0, 2_000_000_000),
                new ProcessState("Code", 1.0, 1_900_000_000),
                new ProcessState("chrome", 1.0, 800_000_000),
                new ProcessState("Chrome", 1.0, 800_000_000),
                new ProcessState("chrome", 1.0, 800_000_000),
            ],
            count: 2);

        Assert.Equal(
            [
                new ProcessState("chrome", 3.0, 2_400_000_000),
                new ProcessState("Premiere", 1.0, 2_000_000_000),
            ],
            rankings.Ram);
    }

    [Fact]
    public void RamOrderingIsMemoryThenCpuThenName()
    {
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessState("zeta", 5.0, 100),
                new ProcessState("alpha", 5.0, 100),
                new ProcessState("brave", 9.0, 100),
                new ProcessState("chrome", 0.0, 300),
                new ProcessState("busy", 90.0, 50),
            ],
            count: 6);

        // Names are unique after grouping, so the order is fully decided,
        // never left to the order processes happened to be sampled in.
        Assert.Equal(
            ["chrome", "brave", "alpha", "zeta", "busy"],
            rankings.Ram.Select(p => p.Name));
    }

    [Fact]
    public void RankingsCpuIsExactlyThePlainProcessList()
    {
        // The state's processes and processRankings.cpu are one list, so
        // an older phone and a newer one can never be shown different
        // CPU rows from the same sample.
        ProcessState[] sampled =
        [
            new("chrome", 6.0, 500),
            new("chrome", 3.5, 250),
            new("brave", 4.0, 300),
            new("Code", 0.0, 9_999),
        ];

        Assert.Equal(
            ProcessGrouping.TopByApp(sampled, count: 2),
            ProcessGrouping.Rankings(sampled, count: 2).Cpu);
    }

    [Fact]
    public void RankingsCountsAndEmptySamples()
    {
        var empty = ProcessGrouping.Rankings([], count: 6);
        Assert.Empty(empty.Cpu);
        Assert.Empty(empty.Ram);

        var none = ProcessGrouping.Rankings([new ProcessState("chrome", 1.0, 100)], count: 0);
        Assert.Empty(none.Cpu);
        Assert.Empty(none.Ram);
        Assert.Empty(ProcessGrouping.Rankings([new ProcessState("chrome", 1.0, 100)], count: -1).Ram);

        // The count caps each list on its own, and fewer apps than the
        // count is simply all of them, both ways.
        var many = ProcessGrouping.Rankings(
            Enumerable.Range(0, 20).Select(i => new ProcessState($"app{i}", i, 1000 - i)),
            count: 6);
        Assert.Equal(6, many.Cpu.Count);
        Assert.Equal(6, many.Ram.Count);
        Assert.Equal("app19", many.Cpu[0].Name);
        Assert.Equal("app0", many.Ram[0].Name);

        var few = ProcessGrouping.Rankings([new ProcessState("chrome", 1.0, 100)], count: 6);
        Assert.Equal([new ProcessState("chrome", 1.0, 100)], few.Cpu);
        Assert.Equal([new ProcessState("chrome", 1.0, 100)], few.Ram);
    }

    [Fact]
    public void BeforeTheFirstCpuDeltaBothRankingsAgreeOnGroupedMemory()
    {
        // Every percent is 0 in the sampler's first pass, so the CPU
        // list's memory tie-break and the memory list say the same thing
        // until real deltas exist.
        var rankings = ProcessGrouping.Rankings(
            [
                new ProcessState("Code", 0.0, 900),
                new ProcessState("chrome", 0.0, 400),
                new ProcessState("chrome", 0.0, 400),
                new ProcessState("chrome", 0.0, 400),
            ],
            count: 6);

        Assert.Equal(rankings.Cpu, rankings.Ram);
        Assert.Equal("chrome", rankings.Ram[0].Name);
    }
}
