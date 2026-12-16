using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.3: the agent at 34.6% CPU on the real PC. The per-app
/// GPU percent re-deduped the whole engine list per app, and an overrun
/// sample ran its next tick immediately. Same cadence, same numbers,
/// neither pathology.</summary>
public class V073Tests
{
    [Fact]
    public void IndexedAppPercentIsTheSameNumberAsTheWholeReading()
    {
        var key = new GpuAdapterKey(0, 0xF3A8, 0);
        var other = new GpuAdapterKey(0, 0x1111, 0);
        var readings = new GpuProcessReadings(key,
        [
            new GpuEngineReading(10, key, 0, "3D", 30),
            new GpuEngineReading(10, key, 0, "3d", 25), // repeat: larger stands
            new GpuEngineReading(11, key, 0, "3D", 20),
            new GpuEngineReading(11, key, 1, "Copy", 80),
            new GpuEngineReading(12, other, 0, "3D", 99),
            new GpuEngineReading(13, key, 0, "3D", 5),
        ]);
        var byProcess = GpuAggregation.EnginesByProcess(readings);
        foreach (var ids in new[]
                 {
                     new HashSet<int> { 10, 11 }, new HashSet<int> { 13 },
                     new HashSet<int> { 12 }, new HashSet<int> { 999 },
                     new HashSet<int>(),
                 })
        {
            Assert.Equal(
                GpuAggregation.AppPercent(readings, ids),
                GpuAggregation.AppPercent(byProcess, ids));
        }

        Assert.Equal(80, GpuAggregation.AppPercent(byProcess, new HashSet<int> { 10, 11 }));
        Assert.DoesNotContain(12, byProcess.Keys);
    }

    [Fact]
    public void AnOverrunSampleSkipsMissedBoundariesInsteadOfRunningBackToBack()
    {
        // Fits its second: the very next tick, cadence untouched.
        Assert.Equal(2, SamplingCadence.NextTickAfter(TimeSpan.FromMilliseconds(1200), 1));
        Assert.Equal(3, SamplingCadence.NextTickAfter(TimeSpan.FromMilliseconds(2900), 2));
        // Tick 1 took until 2.4s: boundary 2 is missed, next is 3 —
        // the sampler sleeps the remaining 0.6s instead of chaining.
        Assert.Equal(3, SamplingCadence.NextTickAfter(TimeSpan.FromMilliseconds(2400), 1));
        // A long stall skips whole, never replays.
        Assert.Equal(11, SamplingCadence.NextTickAfter(TimeSpan.FromMilliseconds(10500), 2));
        // Exactly on a boundary is that boundary missed, not doubled.
        Assert.Equal(3, SamplingCadence.NextTickAfter(TimeSpan.FromSeconds(2), 1));
    }
}
