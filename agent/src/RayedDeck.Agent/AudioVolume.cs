using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Master volume of the default output device through Core Audio COM interop.
/// Every failure (no device, COM error) degrades to "not available" instead
/// of taking the agent down.
/// </summary>
internal static class AudioVolume
{
    public static VolumeState State() =>
        TryWithEndpoint(volume =>
        {
            Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out var scalar));
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            return new VolumeState(true, ToLevel(scalar), muted);
        }) ?? new VolumeState(false, 0, false);

    public static bool TrySetLevel(int level) =>
        TryWithEndpoint(volume =>
        {
            Marshal.ThrowExceptionForHR(
                volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0, 100) / 100f, IntPtr.Zero));
            return true;
        }) ?? false;

    /// <summary>Toggles mute; returns the new muted state, or null on failure.</summary>
    public static bool? ToggleMute() =>
        TryWithEndpoint(volume =>
        {
            Marshal.ThrowExceptionForHR(volume.GetMute(out var muted));
            Marshal.ThrowExceptionForHR(volume.SetMute(!muted, IntPtr.Zero));
            return !muted;
        });

    private static int ToLevel(float scalar) =>
        (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100);

    private static T? TryWithEndpoint<T>(Func<IAudioEndpointVolume, T> action) where T : class
    {
        // Boxed through object so value-returning callers share one COM path.
        return (T?)TryWithEndpointObject(v => action(v));
    }

    private static bool? TryWithEndpoint(Func<IAudioEndpointVolume, bool> action) =>
        (bool?)TryWithEndpointObject(v => action(v));

    private static object? TryWithEndpointObject(Func<IAudioEndpointVolume, object?> action)
    {
        object? enumeratorObject = null;
        IMMDevice? device = null;
        object? endpointObject = null;
        try
        {
            var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); // MMDeviceEnumerator
            var type = Type.GetTypeFromCLSID(clsid) ?? throw new COMException("MMDeviceEnumerator missing.");
            enumeratorObject = Activator.CreateInstance(type);
            var enumerator = (IMMDeviceEnumerator)enumeratorObject!;

            // eRender (0), eConsole (0): the speakers/headphones in use.
            Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 0, out device));
            var iid = typeof(IAudioEndpointVolume).GUID;
            Marshal.ThrowExceptionForHR(device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out endpointObject));
            return action((IAudioEndpointVolume)endpointObject);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or PlatformNotSupportedException)
        {
            return null;
        }
        finally
        {
            Release(endpointObject);
            Release(device);
            Release(enumeratorObject);
        }
    }

    private static void Release(object? comObject)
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
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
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
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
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
