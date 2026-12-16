using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How a default-device change ended.</summary>
internal enum AudioDefaultStatus
{
    Done,
    Unknown,
    Refused,
}

internal sealed record AudioDefaultResult(AudioDefaultStatus Status, AudioDefaultResponse? Response);

/// <summary>
/// The sound devices and which of them is the default: WASAPI's own
/// enumeration of the active render and capture endpoints, their
/// friendly names from the same property store the volume card reads,
/// and the current default marked from the same enumerator, so a name
/// and its mark can never belong to different devices. Endpoint ids
/// stay in here; the wire sees opaque ids derived from them.
///
/// Setting a default is IPolicyConfig, the interface Windows' own
/// sound settings use and the one every device switcher calls: it is
/// not in the documented SDK headers, which is said plainly here, but
/// it is the shell's stable contract across Windows 10 and 11 and
/// there is no documented call that does this at all. All three roles
/// — console, multimedia and communications — are set together, so a
/// game, a browser and a call do not end up on different devices by
/// surprise, and the default is read back before success is claimed.
/// A device that was unplugged between the state and the tap is an
/// honest unknown; a refusal is a refusal, never a silent half-move
/// reported as done. Enumeration is cached for a few seconds and
/// fault-isolated: Core Audio having a bad minute costs this field
/// alone, never the state.
/// </summary>
internal sealed class AudioDevices
{
    private const int Render = 0;
    private const int Capture = 1;
    private const int Active = 1; // DEVICE_STATE_ACTIVE
    private const int Console = 0;

    private sealed record Endpoint(string Id, string DeviceId, string Name, bool Current);

    private sealed record Reading(
        IReadOnlyList<Endpoint> Outputs, IReadOnlyList<Endpoint> Inputs);

    private readonly CachedReading<Reading> _reading =
        new(TimeSpan.FromSeconds(3), Read);

    public AudioDevicesState? State() =>
        _reading.Get() is { } reading
            ? new AudioDevicesState(
                reading.Outputs
                    .Select(e => new AudioDeviceState(e.Id, e.Name, e.Current)).ToList(),
                reading.Inputs
                    .Select(e => new AudioDeviceState(e.Id, e.Name, e.Current)).ToList())
            : null;

    /// <summary>One endpoint made the default for its direction, all
    /// three roles, read back. The id is matched against a fresh
    /// enumeration, so a device that is gone is unknown rather than a
    /// call into a stale id.</summary>
    public AudioDefaultResult SetDefault(string id, string kind)
    {
        _reading.Invalidate();
        var reading = _reading.Get();
        var endpoints = kind == "output" ? reading?.Outputs : reading?.Inputs;
        if (endpoints?.FirstOrDefault(e => e.Id == id) is not { } endpoint)
        {
            return new AudioDefaultResult(AudioDefaultStatus.Unknown, null);
        }

        object? policyObject = null;
        try
        {
            var clsid = new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"); // CPolicyConfigClient
            var type = Type.GetTypeFromCLSID(clsid)
                ?? throw new COMException("Policy config missing.");
            policyObject = Activator.CreateInstance(type);
            var policy = (IPolicyConfig)policyObject!;
            foreach (var role in new[] { 0, 1, 2 }) // console, multimedia, communications
            {
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(endpoint.DeviceId, role));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            _reading.Invalidate();
            return new AudioDefaultResult(AudioDefaultStatus.Refused, null);
        }
        finally
        {
            AudioVolume.Release(policyObject);
        }

        _reading.Invalidate();
        var after = _reading.Get();
        var now = kind == "output" ? after?.Outputs : after?.Inputs;
        return now?.FirstOrDefault(e => e.Id == id) is { Current: true }
            ? new AudioDefaultResult(AudioDefaultStatus.Done,
                new AudioDefaultResponse(true, id, kind))
            : new AudioDefaultResult(AudioDefaultStatus.Refused, null);
    }

    private static Reading? Read()
    {
        object? enumeratorObject = null;
        try
        {
            var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); // MMDeviceEnumerator
            var type = Type.GetTypeFromCLSID(clsid)
                ?? throw new COMException("MMDeviceEnumerator missing.");
            enumeratorObject = Activator.CreateInstance(type);
            var enumerator = (IMMDeviceEnumerator)enumeratorObject!;
            return new Reading(
                Endpoints(enumerator, Render, "audio-output"),
                Endpoints(enumerator, Capture, "audio-input"));
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            AudioVolume.Release(enumeratorObject);
        }
    }

    private static IReadOnlyList<Endpoint> Endpoints(
        IMMDeviceEnumerator enumerator, int flow, string kind)
    {
        string? currentId = null;
        IMMDevice? current = null;
        IMMDeviceCollection? collection = null;
        try
        {
            // No default at all (nothing plugged in) is a real state,
            // not a failed enumeration.
            if (enumerator.GetDefaultAudioEndpoint(flow, Console, out current) == 0
                && current is not null
                && current.GetId(out var deviceId) == 0)
            {
                currentId = deviceId;
            }

            if (enumerator.EnumAudioEndpoints(flow, Active, out collection) != 0
                || collection is null
                || collection.GetCount(out var count) != 0)
            {
                return [];
            }

            var endpoints = new List<Endpoint>();
            for (uint i = 0; i < count && endpoints.Count < DeviceControlRules.MaxAudioDevicesEach; i++)
            {
                IMMDevice? device = null;
                try
                {
                    if (collection.Item(i, out device) != 0 || device is null
                        || device.GetId(out var id) != 0 || string.IsNullOrEmpty(id))
                    {
                        continue;
                    }

                    endpoints.Add(new Endpoint(
                        OpaqueIds.For(kind, id),
                        id,
                        AudioVolume.FriendlyName(device)
                            ?? (flow == Render ? "Output device" : "Input device"),
                        id == currentId));
                }
                catch (Exception ex) when (ex is COMException or InvalidCastException)
                {
                    // One endpoint Windows will not describe costs that
                    // endpoint, never the list.
                }
                finally
                {
                    AudioVolume.Release(device);
                }
            }

            return endpoints;
        }
        finally
        {
            AudioVolume.Release(collection);
            AudioVolume.Release(current);
        }
    }
}

[ComImport]
[Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

/// <summary>IPolicyConfig in exact vtable order; only SetDefaultEndpoint
/// is ever called, the rest keep their slots. See
/// <see cref="AudioDevices"/> for why an interface outside the SDK
/// headers is here at all.</summary>
[ComImport]
[Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out IntPtr format);
    [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool isDefault, out IntPtr format);
    [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
    [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
    [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool isDefault, out long defaultPeriod, out long minimumPeriod);
    [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr period);
    [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
    [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
    [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PropertyKey key, out PropVariant value);
    [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref PropertyKey key, ref PropVariant value);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
    [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool visible);
}
