using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Master volume of the default output device through Core Audio COM interop,
/// with that same device's friendly name from its property store, so the
/// name can never belong to a different device than the level. Every
/// failure (no device, COM error) degrades to "not available" instead of
/// taking the agent down, and a name Windows will not give up costs only
/// the name, never the volume.
/// </summary>
internal static partial class AudioVolume
{
    public static VolumeState State() =>
        TryWithEndpoint((device, volume) =>
        {
            Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out var scalar));
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            return new VolumeState(true, ToLevel(scalar), muted, FriendlyName(device));
        }) ?? new VolumeState(false, 0, false, null);

    public static bool TrySetLevel(int level) =>
        TryWithEndpoint((_, volume) =>
        {
            Marshal.ThrowExceptionForHR(
                volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 100) / 100f, IntPtr.Zero));
            return true;
        }) ?? false;

    /// <summary>Toggles mute; returns the new muted state, or null on failure.</summary>
    public static bool? ToggleMute() =>
        TryWithEndpoint((_, volume) =>
        {
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            Marshal.ThrowExceptionForHR(volume.SetMute(!muted, IntPtr.Zero));
            return !muted;
        });

    /// <summary>PKEY_Device_FriendlyName from the device's property store
    /// ("Speakers (Realtek(R) Audio)", a headset's name, ...), cleaned in
    /// Core. Null on any failure at all: no store, no such property, a
    /// value that is not a string, or nothing printable in it.</summary>
    internal static string? FriendlyName(IMMDevice device)
    {
        IPropertyStore? store = null;
        try
        {
            // STGM_READ (0): the name is only ever read.
            if (device.OpenPropertyStore(0, out store) != 0 || store is null)
            {
                return null;
            }

            var key = new PropertyKey
            {
                FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
                PropertyId = 14, // PKEY_Device_FriendlyName
            };
            if (store.GetValue(ref key, out var value) != 0)
            {
                return null;
            }

            try
            {
                // VT_LPWSTR (31) is the only shape a friendly name has;
                // anything else is not a name to guess at.
                return value.VarType == 31 && value.Pointer != IntPtr.Zero
                    ? Validation.CleanOutputDeviceName(Marshal.PtrToStringUni(value.Pointer))
                    : null;
            }
            finally
            {
                // The string belongs to the property store, not to us.
                _ = PropVariantClear(ref value);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException
                                       or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            Release(store);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(ref PropVariant value);

    internal static int ToLevel(float scalar) =>
        (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100);

    private static T? TryWithEndpoint<T>(Func<IMMDevice, IAudioEndpointVolume, T> action) where T : class
    {
        // Boxed through object so value-returning callers share one COM path.
        return (T?)TryWithEndpointObject((d, v) => action(d, v));
    }

    private static bool? TryWithEndpoint(Func<IMMDevice, IAudioEndpointVolume, bool> action) =>
        (bool?)TryWithEndpointObject((d, v) => action(d, v));

    private static object? TryWithEndpointObject(Func<IMMDevice, IAudioEndpointVolume, object?> action) =>
        TryWithDefaultDevice(device =>
        {
            object? endpointObject = null;
            try
            {
                var iid = typeof(IAudioEndpointVolume).GUID;
                Marshal.ThrowExceptionForHR(device.Activate(
                    ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out endpointObject));
                return action(device, (IAudioEndpointVolume)endpointObject);
            }
            finally
            {
                Release(endpointObject);
            }
        });

    /// <summary>
    /// The default render endpoint — eRender, eConsole: the speakers or
    /// headphones in use — for one piece of work, created, used and
    /// released on the caller's thread. The master volume and the
    /// per-app sessions both come through here, so they can never be
    /// reading different devices by construction, and a device change
    /// is simply the next call's device. Null when there is no device
    /// or Core Audio will not give one up; a COM failure inside the work
    /// is null too, never the agent down.
    /// </summary>
    internal static T? TryWithDefaultDevice<T>(Func<IMMDevice, T?> action) where T : class
    {
        object? enumeratorObject = null;
        IMMDevice? device = null;
        try
        {
            var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); // MMDeviceEnumerator
            var type = Type.GetTypeFromCLSID(clsid) ?? throw new COMException("MMDeviceEnumerator missing.");
            enumeratorObject = Activator.CreateInstance(type);
            var enumerator = (IMMDeviceEnumerator)enumeratorObject!;

            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 0, out device));
            return device is null ? null : action(device);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            Release(device);
            Release(enumeratorObject);
        }
    }

    internal static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.FinalReleaseComObject(comObject);
        }
    }
}

// COM interfaces below are declared in exact vtable order; unused members
// keep placeholder signatures so the slots line up.

[ComImport]
[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
}

[ComImport]
[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig]
    int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
        [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetState(out int state);
}

[ComImport]
[Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioEndpointVolume
{
    [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
    [PreserveSig] int GetChannelCount(out uint channelCount);
    [PreserveSig] int SetMasterVolumeLevel(float levelDb, IntPtr eventContext);
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, IntPtr eventContext);
    [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, IntPtr eventContext);
    [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, IntPtr eventContext);
    [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
    [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
    [PreserveSig] int VolumeStepUp(IntPtr eventContext);
    [PreserveSig] int VolumeStepDown(IntPtr eventContext);
    [PreserveSig] int QueryHardwareSupport(out uint hardwareSupportMask);
    [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
}

[ComImport]
[Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
    [PreserveSig] int Commit();
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public Guid FormatId;
    public uint PropertyId;
}

/// <summary>PROPVARIANT, only as far as reading one string needs: the type
/// tag, then the value union as two pointers. That is the native size on
/// both x86 and x64, and the string of a VT_LPWSTR is the first pointer.
/// Always handed back to PropVariantClear.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant
{
    public ushort VarType;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public IntPtr Pointer;
    public IntPtr Pointer2;
}
