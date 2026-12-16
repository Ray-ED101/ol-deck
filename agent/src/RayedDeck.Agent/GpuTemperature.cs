using System.Runtime.InteropServices;
using System.Text;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// GPU temperature, from the one trustworthy non-admin source this
/// agent could verify: NVIDIA's own NVML, loaded dynamically from the
/// driver already on the PC (<c>System32\nvml.dll</c>, nothing bundled,
/// nothing installed). <c>nvmlDeviceGetTemperature</c> with sensor 0
/// (NVML_TEMPERATURE_GPU, the die) answers whole degrees Celsius for
/// all products, per NVIDIA's NVML API reference, and needs no
/// elevation for a query.
///
/// Why not the WDDM perfdata Task Manager reads, which would cover
/// every vendor? Microsoft documents the structures
/// (D3DKMT_ADAPTER_PERFDATACAPS and friends, deci-Celsius) and the
/// KMTQUERYADAPTERINFOTYPE names, but the published enum carries no
/// numeric values and its order does not match the values other
/// headers pin later members to, so the number for
/// KMTQAITYPE_ADAPTERPERFDATA cannot be verified from Microsoft's
/// documentation — and a guessed kernel query type or struct layout
/// is not something to ship in an agent that runs all day. ADL and
/// IGCL were left for the same reason in reverse: neither could be
/// verified safely here (ADL's context and adapter matching, IGCL's
/// loader), so an AMD or Intel GPU honestly reads no temperature
/// rather than a maybe. If the WDDM values can be verified against a
/// real Windows SDK header later, that is the better source and this
/// file is where it goes.
///
/// The device is matched to the shown adapter by name in Core, never
/// assumed: an integrated GPU on the panel beside an NVIDIA card gets
/// no temperature, not the card's. The sampler reads it every tick
/// and nothing here is cached (v0.7.1's three-second temperature
/// cache is undone with its other CPU cuts); the loaded library and
/// its devices are held once NVML has answered, because that is a
/// handle, not a reading. Sampler thread only.
///
/// The v0.7.1 bug lived in this file: the init and shutdown exports
/// were taken as Func&lt;int&gt;, and
/// Marshal.GetDelegateForFunctionPointer refuses a generic delegate
/// type with an ArgumentException — which the catch below did not
/// name, on the sampler thread, before that tick's GPU or CPU was
/// published, in a loop with no guard. On any PC with nvml.dll the
/// first GPU reading therefore killed the whole sampler: no CPU, no
/// GPU, no network history, no processes, while the per-poll memory
/// and disks kept working. The exports are a named delegate now, the
/// catch names ArgumentException, and the sampler guards and orders
/// its sections so no temperature fault can reach anything else.
/// </summary>
internal sealed class GpuTemperature : IDisposable
{
    private const int Success = 0; // NVML_SUCCESS
    private const int TemperatureGpu = 0; // NVML_TEMPERATURE_GPU, the die sensor
    private const int MaxDevices = 16;

    private IntPtr _library;
    private NvmlCall? _shutdown;
    private GetTemperature? _getTemperature;
    private List<(IntPtr Handle, string Name)> _devices = [];
    private bool _ready;
    private DateTimeOffset _nextAttempt;

    // A named delegate, never Func<int>: GetDelegateForFunctionPointer
    // throws ArgumentException for a generic delegate type.
    private delegate int NvmlCall();

    private delegate int GetCount(out uint count);
    private delegate int GetHandle(uint index, out IntPtr device);
    private delegate int GetName(IntPtr device, StringBuilder name, uint length);
    private delegate int GetTemperature(IntPtr device, int sensor, out uint celsius);

    /// <summary>The shown adapter's temperature, or null: no NVML, no
    /// device that may speak for it, or a sensor answer outside sanity.</summary>
    public double? Read(string? adapterName)
    {
        if (!EnsureReady() || _getTemperature is null)
        {
            return null;
        }

        var index = TemperatureRules.MatchNvmlDevice(
            adapterName, _devices.Select(d => d.Name).ToList());
        if (index is not { } device)
        {
            return null;
        }

        try
        {
            return _getTemperature(_devices[device].Handle, TemperatureGpu, out var celsius)
                    == Success
                ? TemperatureRules.FromNvml(celsius)
                : null;
        }
        catch (Exception ex) when (ex is SEHException or EntryPointNotFoundException
                                       or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private bool EnsureReady()
    {
        if (_ready)
        {
            return _devices.Count > 0;
        }

        // A failed load or init is not retried every tick: reloading
        // the driver library and initialising NVML once a second is
        // real work for an answer that changes when a driver does, not
        // between ticks. A working NVML is still read every tick.
        if (DateTimeOffset.UtcNow < _nextAttempt)
        {
            return false;
        }

        _nextAttempt = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(5);
        try
        {
            // The driver's own copy in System32, by full path: never a
            // nvml.dll that happened to be beside the executable or on
            // the search path.
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll");
            if (!File.Exists(path) || !NativeLibrary.TryLoad(path, out _library))
            {
                return false;
            }

            var init = Export<NvmlCall>("nvmlInit_v2") ?? Export<NvmlCall>("nvmlInit");
            var count = Export<GetCount>("nvmlDeviceGetCount_v2")
                ?? Export<GetCount>("nvmlDeviceGetCount");
            var handle = Export<GetHandle>("nvmlDeviceGetHandleByIndex_v2")
                ?? Export<GetHandle>("nvmlDeviceGetHandleByIndex");
            var name = Export<GetName>("nvmlDeviceGetName");
            _getTemperature = Export<GetTemperature>("nvmlDeviceGetTemperature");
            _shutdown = Export<NvmlCall>("nvmlShutdown");
            if (init is null || count is null || handle is null || name is null
                || _getTemperature is null || init() != Success)
            {
                Release();
                return false;
            }

            _devices = [];
            if (count(out var devices) == Success)
            {
                for (uint i = 0; i < Math.Min(devices, (uint)MaxDevices); i++)
                {
                    if (handle(i, out var device) != Success || device == IntPtr.Zero)
                    {
                        continue;
                    }

                    var buffer = new StringBuilder(96); // NVML_DEVICE_NAME_BUFFER_SIZE
                    var label = name(device, buffer, (uint)buffer.Capacity) == Success
                        ? buffer.ToString().Trim()
                        : string.Empty;
                    _devices.Add((device, label));
                }
            }

            // Ready even with no devices: NVML answered, and asking it
            // again every tick would not grow a GPU. A card added later
            // arrives with a driver restart the agent does not survive
            // unchanged anyway.
            _ready = true;
            return _devices.Count > 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException
                                       or SEHException or BadImageFormatException
                                       or IOException or UnauthorizedAccessException
                                       or ArgumentException or InvalidOperationException
                                       or NotSupportedException)
        {
            Release();
            return false;
        }
    }

    private T? Export<T>(string name) where T : Delegate =>
        NativeLibrary.TryGetExport(_library, name, out var address)
            ? Marshal.GetDelegateForFunctionPointer<T>(address)
            : null;

    private void Release()
    {
        try
        {
            _ = _shutdown?.Invoke();
        }
        catch (SEHException)
        {
            // Going away either way.
        }

        _shutdown = null;
        _getTemperature = null;
        _devices = [];
        _ready = false;
        if (_library != IntPtr.Zero)
        {
            NativeLibrary.Free(_library);
            _library = IntPtr.Zero;
        }
    }

    public void Dispose() => Release();
}
