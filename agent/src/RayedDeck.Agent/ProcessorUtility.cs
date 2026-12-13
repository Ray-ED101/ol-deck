using System.Runtime.InteropServices;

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
internal sealed partial class ProcessorUtility : IDisposable
{
    private const string CounterPath = @"\Processor Information(_Total)\% Processor Utility";
    private const uint ErrorSuccess = 0;
    private const uint FormatDouble = 0x00000200; // PDH_FMT_DOUBLE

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
            if (PdhOpenQueryW(null, 0, out var query) != ErrorSuccess)
            {
                return null;
            }

            if (PdhAddEnglishCounterW(query, CounterPath, 0, out var counter) != ErrorSuccess ||
                PdhCollectQueryData(query) != ErrorSuccess)
            {
                _ = PdhCloseQuery(query);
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
            PdhCollectQueryData(_query) != ErrorSuccess ||
            PdhGetFormattedCounterValue(_counter, FormatDouble, out _, out var value) != ErrorSuccess)
        {
            return false;
        }

        // PDH_CSTATUS_VALID_DATA (0) or PDH_CSTATUS_NEW_DATA (1); anything
        // else means the number in the struct is not to be trusted.
        if (value.Status is not (0 or 1) || !double.IsFinite(value.DoubleValue))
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
            _ = PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FormattedValue
    {
        public uint Status;

        // PDH_FMT_COUNTERVALUE's union; with PDH_FMT_DOUBLE only the double
        // is read, and sequential layout puts it at the union's offset.
        public double DoubleValue;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhOpenQueryW(string? dataSource, nuint userData, out IntPtr query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint PdhAddEnglishCounterW(
        IntPtr query, string fullCounterPath, nuint userData, out IntPtr counter);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCollectQueryData(IntPtr query);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhGetFormattedCounterValue(
        IntPtr counter, uint format, out uint counterType, out FormattedValue value);

    [LibraryImport("pdh.dll")]
    private static partial uint PdhCloseQuery(IntPtr query);
}
