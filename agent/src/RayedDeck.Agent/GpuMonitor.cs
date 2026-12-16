using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>One GPU reading whole: every engine instance, both adapter
/// memory counters, and DXGI's catalogue at that moment, so the figures
/// joined in Core were all true at once.</summary>
internal sealed record GpuSample(
    IReadOnlyList<GpuEngineReading> Engines,
    IReadOnlyList<GpuMemoryReading> DedicatedUsed,
    IReadOnlyList<GpuMemoryReading> SharedUsed,
    IReadOnlyList<GpuAdapterDescription> Catalogue);

/// <summary>
/// The GPU through the counters Windows itself keeps, with no admin
/// rights and no vendor driver interface: <c>\GPU Engine(*)\Utilization
/// Percentage</c> for every process's use of every engine, <c>\GPU
/// Adapter Memory(*)</c> dedicated and shared usage for the bytes in
/// use, and DXGI for which adapters those LUIDs are, what they are
/// called and how much memory they have. Temperature is not in these
/// counters; the sampler asks NVIDIA NVML separately when it can match
/// the shown adapter, and fan and clock are not shown at all.
///
/// One query, collected once a second and
/// never by a poll, so the phone asking cannot make the PC work harder. The
/// wildcards re-expand at every collection, which is how processes
/// starting and closing, and adapters appearing and going, are simply
/// the next reading's instances. Utilization is a rate, so creation
/// collects a baseline and the first real read is a sampling interval
/// later; an instance too new to have a rate yet says so in its status
/// and is left out of that one reading rather than read as zero.
/// </summary>
internal sealed partial class GpuMonitor : IDisposable
{
    private const string EnginePath = @"\GPU Engine(*)\Utilization Percentage";
    private const string DedicatedPath = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string SharedPath = @"\GPU Adapter Memory(*)\Shared Usage";

    // Bounds on one counter array, not hardware claims: a process per
    // engine is a few thousand instances on a busy PC, and a buffer past
    // this is a counter gone wrong, not a bigger GPU.
    private const uint MaxBufferBytes = 8 * 1024 * 1024;
    private const uint MaxItems = 16384;
    private const int MaxAdapters = 32;
    private const uint AdapterFlagSoftware = 2; // DXGI_ADAPTER_FLAG_SOFTWARE

    private IntPtr _query;
    private readonly IntPtr _engines;
    private readonly IntPtr _dedicated;
    private readonly IntPtr _shared;

    // Each counter's array buffer, kept between readings: the sizing
    // call PDH is usually asked first formats the whole wildcard to
    // measure it, so a buffer already big enough is offered straight
    // away and only a counter that outgrew it is asked twice. Sampler
    // thread only, freed with the query.
    private (IntPtr Buffer, uint Capacity) _enginesBuffer;
    private (IntPtr Buffer, uint Capacity) _dedicatedBuffer;
    private (IntPtr Buffer, uint Capacity) _sharedBuffer;

    private GpuMonitor(IntPtr query, IntPtr engines, IntPtr dedicated, IntPtr shared)
    {
        _query = query;
        _engines = engines;
        _dedicated = dedicated;
        _shared = shared;
    }

    /// <summary>Opens the query and collects its baseline, or returns
    /// null when PDH or the engine counter is unavailable — an old
    /// Windows, a driver without the counters. A memory counter that
    /// will not open costs only its bytes: utilization without VRAM is
    /// still a real reading. The baseline may honestly have no data yet
    /// (nothing has used the GPU since the query opened), which is not a
    /// reason to throw the query away.</summary>
    /// <summary>The last reading's diagnostic, in fixed words and
    /// counts only, for the log the user can copy.</summary>
    public GpuDiagnostic LastDiagnostic { get; private set; } =
        new(GpuDiagnostic.Ok);

    public static GpuMonitor? TryCreate(out GpuDiagnostic diagnostic)
    {
        diagnostic = new GpuDiagnostic(GpuDiagnostic.LibraryMissing);
        try
        {
            var opened = Pdh.PdhOpenQueryW(null, 0, out var query);
            if (opened != Pdh.Success)
            {
                diagnostic = new GpuDiagnostic(
                    GpuDiagnostic.QueryOpenFailed, CollectStatus: opened);
                return null;
            }

            var added = Pdh.PdhAddEnglishCounterW(query, EnginePath, 0, out var engines);
            if (added != Pdh.Success)
            {
                diagnostic = new GpuDiagnostic(
                    GpuDiagnostic.EngineCounterFailed, CollectStatus: added);
                _ = Pdh.PdhCloseQuery(query);
                return null;
            }

            var dedicated = Pdh.PdhAddEnglishCounterW(query, DedicatedPath, 0, out var d)
                == Pdh.Success ? d : IntPtr.Zero;
            var shared = Pdh.PdhAddEnglishCounterW(query, SharedPath, 0, out var sh)
                == Pdh.Success ? sh : IntPtr.Zero;
            var collected = Pdh.PdhCollectQueryData(query);
            if (collected is not (Pdh.Success or Pdh.NoData))
            {
                diagnostic = new GpuDiagnostic(
                    GpuDiagnostic.BaselineCollectFailed, CollectStatus: collected);
                _ = Pdh.PdhCloseQuery(query);
                return null;
            }

            diagnostic = new GpuDiagnostic(GpuDiagnostic.Ok, CollectStatus: collected);
            return new GpuMonitor(query, engines, dedicated, shared)
            {
                LastDiagnostic = diagnostic,
            };
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>One reading, or null when the engine counter gives
    /// nothing trustworthy this tick. No valid engine instance at all is
    /// null rather than an idle GPU: a desktop always has the compositor
    /// on some engine, so an empty array is the counter failing, and
    /// showing 0% for it would be inventing the number. The memory
    /// counters fail on their own, into no bytes.</summary>
    public GpuSample? TryRead()
    {
        var collected = _query == IntPtr.Zero
            ? Pdh.NoData
            : Pdh.PdhCollectQueryData(_query);
        if (collected != Pdh.Success)
        {
            LastDiagnostic = new GpuDiagnostic(
                GpuDiagnostic.CollectFailed, CollectStatus: collected);
            return null;
        }

        var array = ReadArray(_engines, Pdh.FormatDouble, ref _enginesBuffer);
        if (array.Items is null)
        {
            LastDiagnostic = new GpuDiagnostic(
                GpuDiagnostic.ArrayFailed, collected, array.Status,
                array.Instances, array.Valid);
            return null;
        }

        var engines = new List<GpuEngineReading>();
        foreach (var (name, value) in array.Items)
        {
            if (GpuCounterNames.TryParseEngine(name, value.DoubleValue, out var reading)
                && reading is not null)
            {
                engines.Add(reading);
            }
        }

        if (engines.Count == 0)
        {
            // Told apart for the log: no instance carried a valid
            // status at all, or valid instances none of which parsed.
            LastDiagnostic = new GpuDiagnostic(
                array.Valid == 0
                    ? GpuDiagnostic.NoValidEngines
                    : GpuDiagnostic.NoParsedEngines,
                collected, array.Status, array.Instances, array.Valid);
            return null;
        }

        var catalogue = Catalogue();
        LastDiagnostic = new GpuDiagnostic(
            GpuDiagnostic.Ok, collected, array.Status, array.Instances,
            array.Valid, engines.Count, catalogue.Count);
        return new GpuSample(engines, Memory(_dedicated, ref _dedicatedBuffer),
            Memory(_shared, ref _sharedBuffer), catalogue);
    }

    private static List<GpuMemoryReading> Memory(
        IntPtr counter, ref (IntPtr Buffer, uint Capacity) held)
    {
        var readings = new List<GpuMemoryReading>();
        if (counter == IntPtr.Zero)
        {
            return readings;
        }

        foreach (var (name, value) in ReadArray(counter, Pdh.FormatLarge, ref held).Items ?? [])
        {
            if (GpuCounterNames.TryParseAdapter(name, out var key))
            {
                readings.Add(new GpuMemoryReading(key, value.LargeValue));
            }
        }

        return readings;
    }

    /// <summary>
    /// One wildcard counter's instances, into the buffer the last
    /// reading left: only a counter that outgrew it pays PDH's sizing
    /// answer and a second call, a few times at most, because
    /// instances can arrive between the two. The buffer is bounded
    /// either way. Only instances whose own status says the number is valid
    /// come back. Null is the counter giving nothing this tick, which the
    /// caller tells apart from an empty device.
    /// </summary>
    private sealed record CounterArray(
        List<(string Name, Pdh.FormattedValue Value)>? Items,
        uint Status, int Instances, int Valid);

    private static CounterArray ReadArray(
        IntPtr counter, uint format, ref (IntPtr Buffer, uint Capacity) held)
    {
        uint count = 0;
        var size = held.Capacity;
        var status = Pdh.PdhGetFormattedCounterArrayW(
            counter, format, ref size, ref count, held.Buffer);
        for (var attempt = 0; attempt < 4 && status == Pdh.MoreData; attempt++)
        {
            if (size is 0 or > MaxBufferBytes)
            {
                return new CounterArray(null, status, (int)count, 0);
            }

            if (held.Buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(held.Buffer);
            }

            held = (Marshal.AllocHGlobal((int)size), size);
            status = Pdh.PdhGetFormattedCounterArrayW(
                counter, format, ref size, ref count, held.Buffer);
        }

        if (status != Pdh.Success)
        {
            return new CounterArray(null, status, (int)count, 0);
        }

        if (count == 0)
        {
            return new CounterArray([], status, 0, 0);
        }

        var itemSize = Marshal.SizeOf<FormattedItem>();
        if (held.Buffer == IntPtr.Zero || count > MaxItems
            || (long)count * itemSize > held.Capacity)
        {
            return new CounterArray(null, status, (int)count, 0);
        }

        var items = new List<(string, Pdh.FormattedValue)>((int)count);
        for (var i = 0; i < count; i++)
        {
            var item = Marshal.PtrToStructure<FormattedItem>(
                held.Buffer + i * itemSize);
            if (Pdh.IsValid(item.Value.Status)
                && item.Name != IntPtr.Zero
                && Marshal.PtrToStringUni(item.Name) is { Length: > 0 } name)
            {
                items.Add((name, item.Value));
            }
        }

        return new CounterArray(items, status, (int)count, items.Count);
    }

    /// <summary>
    /// The hardware adapters DXGI describes, in its order, asked on
    /// every reading as v0.7.0 asked it (v0.7.1 cached it for a half
    /// minute to save CPU; that cut is undone with the rest).
    /// Software adapters are left out — the Basic
    /// Render Driver is not a GPU the panel should offer — and any
    /// failure at all is an empty catalogue, which Core reads as "the
    /// counters stand on their own", never as no GPU.
    /// </summary>
    private List<GpuAdapterDescription> Catalogue()
    {
        var adapters = new List<GpuAdapterDescription>();
        object? factoryObject = null;
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iid, out var pointer) < 0 || pointer == IntPtr.Zero)
            {
                return adapters;
            }

            try
            {
                factoryObject = Marshal.GetTypedObjectForIUnknown(pointer, typeof(IDXGIFactory1));
            }
            finally
            {
                _ = Marshal.Release(pointer);
            }

            var factory = (IDXGIFactory1)factoryObject;
            for (uint i = 0; i < MaxAdapters; i++)
            {
                // DXGI_ERROR_NOT_FOUND ends the list; any other failure
                // ends it too, with whatever was described before it.
                if (factory.EnumAdapters1(i, out var adapter) < 0 || adapter is null)
                {
                    break;
                }

                try
                {
                    if (adapter.GetDesc1(out var desc) >= 0
                        && (desc.Flags & AdapterFlagSoftware) == 0)
                    {
                        adapters.Add(new GpuAdapterDescription(
                            unchecked((uint)desc.AdapterLuid.HighPart),
                            desc.AdapterLuid.LowPart,
                            Validation.CleanDisplayName(desc.Description, 64),
                            Total(desc.DedicatedVideoMemory),
                            Total(desc.SharedSystemMemory)));
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or DllNotFoundException or EntryPointNotFoundException)
        {
            // Whatever was described before the failure stands.
        }
        finally
        {
            Release(factoryObject);
        }

        return adapters;
    }

    /// <summary>A DXGI pool as bytes, or null when the adapter has no such
    /// pool — an integrated GPU's dedicated memory, usually — or the
    /// figure is past anything a long of bytes should hold.</summary>
    private static long? Total(nuint bytes) =>
        bytes == 0 || (ulong)bytes > long.MaxValue ? null : (long)bytes;

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.FinalReleaseComObject(comObject);
        }
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero)
        {
            // Closing the query also releases its counters.
            _ = Pdh.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }

        foreach (var held in new[] { _enginesBuffer, _dedicatedBuffer, _sharedBuffer })
        {
            if (held.Buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(held.Buffer);
            }
        }

        _enginesBuffer = _dedicatedBuffer = _sharedBuffer = default;
    }

    /// <summary>PDH_FMT_COUNTERVALUE_ITEM_W: the instance name, which
    /// points into the same buffer, and its formatted value.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FormattedItem
    {
        public IntPtr Name;
        public Pdh.FormattedValue Value;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);
}

// DXGI interfaces below are declared in exact vtable order, base
// interfaces flattened in; unused members keep placeholder signatures so
// the slots line up, and only EnumAdapters1 and GetDesc1 are ever called.

[ComImport]
[Guid("770AAE78-F26F-4DBA-A829-253C83D1B387")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDXGIFactory1
{
    // IDXGIObject
    [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
    [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
    [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
    [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);

    // IDXGIFactory
    [PreserveSig] int EnumAdapters(uint adapter, out IntPtr adapterObject);
    [PreserveSig] int MakeWindowAssociation(IntPtr windowHandle, uint flags);
    [PreserveSig] int GetWindowAssociation(out IntPtr windowHandle);
    [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr description, out IntPtr swapChain);
    [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);

    // IDXGIFactory1
    [PreserveSig] int EnumAdapters1(uint adapter, out IDXGIAdapter1 adapterObject);
    [PreserveSig] int IsCurrent();
}

[ComImport]
[Guid("29038F61-3839-4626-91FD-086879011A05")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IDXGIAdapter1
{
    // IDXGIObject
    [PreserveSig] int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);
    [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
    [PreserveSig] int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);
    [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);

    // IDXGIAdapter
    [PreserveSig] int EnumOutputs(uint output, out IntPtr outputObject);
    [PreserveSig] int GetDesc(IntPtr description);
    [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long umdVersion);

    // IDXGIAdapter1
    [PreserveSig] int GetDesc1(out DxgiAdapterDesc1 description);
}

/// <summary>A LUID, in its native order: the low part first, however the
/// counter instance names spell it.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct Luid
{
    public uint LowPart;
    public int HighPart;
}

/// <summary>DXGI_ADAPTER_DESC1 whole, so every field is at its native
/// offset: the description, the ids, the three SIZE_T pools, the LUID
/// the counters are keyed by, and the flags that say software.</summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct DxgiAdapterDesc1
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
    public string Description;
    public uint VendorId;
    public uint DeviceId;
    public uint SubSysId;
    public uint Revision;
    public nuint DedicatedVideoMemory;
    public nuint DedicatedSystemMemory;
    public nuint SharedSystemMemory;
    public Luid AdapterLuid;
    public uint Flags;
}
