namespace RayedDeck.Agent;

/// <summary>
/// The CPU number Task Manager shows: \Processor Information(_Total)\
/// % Processor Utility, read through PDH. Utility is scaled by the CPU's
/// actual frequency against its base clock, which is why the plainer
/// % Processor Time (GetSystemTimes) disagreed with Task Manager whenever
/// the CPU boosted or idled down. The English counter path is used so the
/// counter is found whatever language Windows is in. PDH rate counters need
/// two collections before a reading means anything, so creation collects the
/// baseline and the first real read happens a sampling interval later.
/// </summary>
internal sealed class ProcessorUtility : IDisposable
{
    private const string CounterPath = @"\Processor Information(_Total)\% Processor Utility";

    private IntPtr _query;
    private readonly IntPtr _counter;

    private ProcessorUtility(IntPtr query, IntPtr counter)
    {
        _query = query;
        _counter = counter;
    }

    /// <summary>Opens the counter and collects its baseline sample, or
    /// returns null when PDH or the counter is unavailable (the caller then
    /// stays on GetSystemTimes).</summary>
    public static ProcessorUtility? TryCreate()
    {
        try
        {
            if (Pdh.PdhOpenQueryW(null, 0, out var query) != Pdh.Success)
            {
                return null;
            }

            if (Pdh.PdhAddEnglishCounterW(query, CounterPath, 0, out var counter) != Pdh.Success ||
                Pdh.PdhCollectQueryData(query) != Pdh.Success)
            {
                _ = Pdh.PdhCloseQuery(query);
                return null;
            }

            return new ProcessorUtility(query, counter);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Collects a new sample and reads utility since the previous
    /// collection. Raw and uncapped: it can pass 100 under boost, and the
    /// capping lives in Core's CpuMath where it is tested. False when PDH
    /// errors or the value is not valid data.</summary>
    public bool TryRead(out double utility)
    {
        utility = 0;
        if (_query == IntPtr.Zero ||
            Pdh.PdhCollectQueryData(_query) != Pdh.Success ||
            Pdh.PdhGetFormattedCounterValue(_counter, Pdh.FormatDouble, out _, out var value) != Pdh.Success)
        {
            return false;
        }

        if (!Pdh.IsValid(value.Status) || !double.IsFinite(value.DoubleValue))
        {
            return false;
        }

        utility = value.DoubleValue;
        return true;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            // Closing the query also releases its counters.
            _ = Pdh.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }
}
