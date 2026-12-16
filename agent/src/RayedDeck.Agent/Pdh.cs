using System.Runtime.InteropServices;

namespace RayedDeck.Agent;

/// <summary>The Performance Data Helper calls the agent makes, in one
/// place: the CPU utility counter and the GPU counters share the query
/// shape, the formatted value and the status words. Counters are added
/// by their English paths, so they are found whatever language Windows
/// is in.</summary>
internal static partial class Pdh
{
    public const uint Success = 0;
    public const uint MoreData = 0x800007D2; // PDH_MORE_DATA
    public const uint NoData = 0x800007D5; // PDH_NO_DATA
    public const uint FormatDouble = 0x00000200; // PDH_FMT_DOUBLE
    public const uint FormatLarge = 0x00000400; // PDH_FMT_LARGE

    /// <summary>PDH_CSTATUS_VALID_DATA (0) or PDH_CSTATUS_NEW_DATA (1);
    /// anything else means the number beside the status is not to be
    /// trusted — an instance too new for a rate, one that has gone, a
    /// counter that never validated.</summary>
    public static bool IsValid(uint status) => status is 0 or 1;

    /// <summary>PDH_FMT_COUNTERVALUE: the status, then the value union at
    /// its native offset. Only the member the format asked for is read.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct FormattedValue
    {
        [FieldOffset(0)] public uint Status;
        [FieldOffset(8)] public double DoubleValue;
        [FieldOffset(8)] public long LargeValue;
    }

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhOpenQueryW(string? dataSource, nuint userData, out IntPtr query);

    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint PdhAddEnglishCounterW(
        IntPtr query, string fullCounterPath, nuint userData, out IntPtr counter);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCollectQueryData(IntPtr query);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhGetFormattedCounterValue(
        IntPtr counter, uint format, out uint counterType, out FormattedValue value);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhGetFormattedCounterArrayW(
        IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr items);

    [LibraryImport("pdh.dll")]
    public static partial uint PdhCloseQuery(IntPtr query);
}
