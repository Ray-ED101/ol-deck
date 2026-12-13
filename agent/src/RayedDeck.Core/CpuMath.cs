namespace RayedDeck.Core;

/// <summary>Pure CPU-percentage math, kept out of the Windows P/Invoke layer.</summary>
public static class CpuMath
{
    /// <summary>
    /// Overall CPU percent from GetSystemTimes deltas. On Windows the kernel
    /// time includes idle time, so busy = (kernel + user) - idle.
    /// </summary>
    public static double SystemPercent(ulong idleDelta, ulong kernelDelta, ulong userDelta)
    {
        var total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        var busy = total > idleDelta ? total - idleDelta : 0;
        return ClampPercent(100.0 * busy / total);
    }

    /// <summary>
    /// One process's share of the whole machine: CPU time used during the
    /// interval, divided by the interval and by the logical processor count.
    /// </summary>
    public static double ProcessPercent(TimeSpan cpuDelta, TimeSpan elapsed, int processorCount)
    {
        if (cpuDelta <= TimeSpan.Zero || elapsed <= TimeSpan.Zero || processorCount < 1)
        {
            return 0;
        }

        return ClampPercent(100.0 * cpuDelta.TotalMilliseconds / elapsed.TotalMilliseconds / processorCount);
    }

    /// <summary>
    /// Headline CPU from the % Processor Utility counter — the frequency-scaled
    /// metric Task Manager shows. Utility legitimately exceeds 100 while the
    /// CPU boosts above its base clock; Task Manager caps its headline at 100,
    /// so this does too. Garbage readings (NaN, negatives) read as 0.
    /// </summary>
    public static double UtilityPercent(double rawUtility) => ClampPercent(rawUtility);

    public static double ClampPercent(double value) =>
        double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 100);

    /// <summary>Bytes-per-second from a counter delta; counter resets read as 0.</summary>
    public static double BytesPerSecond(long previous, long current, TimeSpan elapsed)
    {
        if (current < previous || elapsed <= TimeSpan.Zero)
        {
            return 0;
        }

        return (current - previous) / elapsed.TotalSeconds;
    }
}
