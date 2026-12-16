using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>What a per-app volume request turned out to name, for the
/// server to answer with: done and read back, an id no living session
/// wears, or a session Windows would not move.</summary>
internal enum AppAudioSetStatus
{
    Done,
    Unknown,
    Refused,
}

internal sealed record AppAudioSetResult(AppAudioSetStatus Status, AppVolumeResponse? Response);

/// <summary>
/// The per-app mixer through Core Audio: the sessions on the default
/// render endpoint, one row per session, and the one change a paired
/// phone may make to one of them. The master volume in
/// <see cref="AudioVolume"/> is untouched by any of this.
///
/// Sessions are re-read from Windows rather than held: the state keeps a
/// reading for a quarter of a second, so several phones polling cannot
/// turn into a COM enumeration storm, and a volume request always reads
/// the device fresh, finds the session its opaque id was issued for in
/// that reading, and moves that session or none. An app that closed, a
/// device that changed and an id nobody issued are the same honest
/// answer. Expired sessions are not offered at all; inactive ones are,
/// as the Windows mixer shows them, with the state saying which are
/// actually sounding.
///
/// Every COM object is created, used and released inside one call on one
/// thread, and the lock makes those calls one at a time, so no session
/// interface is ever held across a poll, a device change or a thread.
/// </summary>
internal sealed class AppAudioSessions
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMilliseconds(250);

    // AudioSessionState: inactive, active, expired.
    private const int StateActive = 1;
    private const int StateExpired = 2;

    // A device or session identifier past this is not one Windows wrote,
    // and no key here should be able to grow without bound.
    private const int MaxIdentifierLength = 1024;

    private readonly object _gate = new();
    private readonly AppAudioSessionRegistry _registry = new();
    private AppAudioState? _cached;
    private DateTimeOffset _cachedAt;

    public AppAudioState State()
    {
        lock (_gate)
        {
            if (_cached is { } cached && DateTimeOffset.UtcNow - _cachedAt < CacheFor)
            {
                return cached;
            }

            _cached = AudioVolume.TryWithDefaultDevice(device =>
            {
                using var reading = ReadDevice(device);
                if (reading is null)
                {
                    return null;
                }

                var ids = _registry.Reconcile(
                    reading.Sessions.Select(s => s.Key).ToList());
                return new AppAudioState(
                    true,
                    reading.DeviceName,
                    AppAudioRules.Order(reading.Sessions
                        .Select(s => new AppAudioSessionReading(
                            ids[s.Key], s.Name, s.Level, s.Muted, s.Active))
                        .ToList()));
            }) ?? new AppAudioState(false, null, []);
            _cachedAt = DateTimeOffset.UtcNow;
            return _cached;
        }
    }

    /// <summary>Moves one session, found fresh. The reading is reconciled
    /// first, so the id is matched against the device as it is now: a
    /// session that closed since the state was sent was pruned by that
    /// very reading and cannot be matched onto whatever opened next.
    /// The answer is read back from the session itself, and the cached
    /// state goes either way, so the next poll is Windows' truth.</summary>
    public AppAudioSetResult Set(AppVolumeRequest request)
    {
        lock (_gate)
        {
            _cached = null;
            return AudioVolume.TryWithDefaultDevice(device =>
            {
                using var reading = ReadDevice(device);
                if (reading is null)
                {
                    return new AppAudioSetResult(AppAudioSetStatus.Unknown, null);
                }

                var ids = _registry.Reconcile(
                    reading.Sessions.Select(s => s.Key).ToList());
                var session = reading.Sessions
                    .FirstOrDefault(s => ids[s.Key] == request.Id);
                if (session is null)
                {
                    return new AppAudioSetResult(AppAudioSetStatus.Unknown, null);
                }

                if ((request.Level is { } level
                        && session.Volume.SetMasterVolume(level / 100f, IntPtr.Zero) < 0)
                    || (request.Muted is { } muted
                        && session.Volume.SetMute(muted, IntPtr.Zero) < 0)
                    || session.Volume.GetMasterVolume(out var scalar) < 0
                    || !float.IsFinite(scalar)
                    || session.Volume.GetMute(out var nowMuted) < 0)
                {
                    return new AppAudioSetResult(AppAudioSetStatus.Refused, null);
                }

                return new AppAudioSetResult(
                    AppAudioSetStatus.Done,
                    new AppVolumeResponse(
                        true, request.Id, AudioVolume.ToLevel(scalar), nowMuted));
            }) ?? new AppAudioSetResult(AppAudioSetStatus.Unknown, null);
        }
    }

    /// <summary>The device's sessions whole, or null when the device will
    /// not name itself or give up its session manager. One session that
    /// will not read — closing as it is looked at, a control with no
    /// volume — costs that row, never the mixer.</summary>
    private static DeviceReading? ReadDevice(IMMDevice device)
    {
        if (device.GetId(out var deviceId) < 0
            || string.IsNullOrEmpty(deviceId)
            || deviceId.Length > MaxIdentifierLength)
        {
            return null;
        }

        object? managerObject = null;
        IAudioSessionEnumerator? sessions = null;
        DeviceReading? reading = null;
        try
        {
            var iid = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out managerObject) < 0
                || managerObject is not IAudioSessionManager2 manager
                || manager.GetSessionEnumerator(out sessions) < 0
                || sessions is null
                || sessions.GetCount(out var count) < 0
                || count < 0)
            {
                AudioVolume.Release(sessions);
                AudioVolume.Release(managerObject);
                return null;
            }

            reading = new DeviceReading(
                AudioVolume.FriendlyName(device), managerObject, sessions);
            // One process, several sessions: its name and start are
            // read once a reading, not once a session.
            var facts = new Dictionary<uint, (string? Name, long? StartTicks)>();
            for (var i = 0; i < Math.Min(count, AppAudioRules.MaxSessions); i++)
            {
                if (sessions.GetSession(i, out var control) < 0 || control is null)
                {
                    continue;
                }

                var session = ReadSession(deviceId, control, facts);
                if (session is null
                    || reading.Sessions.Any(s => s.Key == session.Key))
                {
                    // No row, or the same instance enumerated twice: one
                    // session is one row however Windows lists it.
                    AudioVolume.Release(control);
                    continue;
                }

                reading.Sessions.Add(session);
            }

            return reading;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            if (reading is not null)
            {
                reading.Dispose();
            }
            else
            {
                AudioVolume.Release(sessions);
                AudioVolume.Release(managerObject);
            }

            return null;
        }
    }

    private static LiveSession? ReadSession(
        string deviceId, IAudioSessionControl control,
        Dictionary<uint, (string? Name, long? StartTicks)> facts)
    {
        try
        {
            if (control.GetState(out var state) < 0
                || state is < 0 or StateExpired or > StateExpired
                || control is not IAudioSessionControl2 session
                || control is not ISimpleAudioVolume volume
                || session.GetSessionInstanceIdentifier(out var instanceId) < 0
                || string.IsNullOrEmpty(instanceId)
                || instanceId.Length > MaxIdentifierLength
                || volume.GetMasterVolume(out var scalar) < 0
                || !float.IsFinite(scalar)
                || volume.GetMute(out var muted) < 0)
            {
                return null;
            }

            // S_OK is the system sounds session, S_FALSE every other.
            var systemSounds = session.IsSystemSoundsSession() == 0;
            var processId = session.GetProcessId(out var pid) >= 0 ? pid : 0;
            var held = (Name: (string?)null, StartTicks: (long?)null);
            if (!systemSounds && !facts.TryGetValue(processId, out held))
            {
                facts[processId] = held = ProcessFacts(processId);
            }

            var (processName, startTicks) = held;
            var displayName = control.GetDisplayName(out var display) >= 0 ? display : null;
            return new LiveSession(
                new AppAudioSessionKey(
                    deviceId, instanceId, processId, startTicks, systemSounds),
                AppAudioNames.Display(systemSounds, displayName, processName),
                AudioVolume.ToLevel(scalar),
                muted,
                state == StateActive,
                volume,
                control);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>A session process's name and start time, as far as they can
    /// be read without admin rights. Either may be missing — a protected
    /// process, one that closed as it was looked at — and the session
    /// still stands on its instance identifier. No path is ever asked
    /// for, so none can leak.</summary>
    private static (string? Name, long? StartTicks) ProcessFacts(uint processId)
    {
        if (processId is 0 or > int.MaxValue)
        {
            return (null, null);
        }

        try
        {
            using var process = Process.GetProcessById((int)processId);
            string? name = null;
            long? start = null;
            try
            {
                name = process.ProcessName;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // The display name, or the plain fallback, will have to do.
            }

            try
            {
                start = process.StartTime.Ticks;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException
                                           or NotSupportedException)
            {
                // The instance identifier still tells the session apart.
            }

            return (name, start);
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception
                                       or InvalidOperationException)
        {
            return (null, null);
        }
    }

    /// <summary>One session with its COM interfaces still alive, for the
    /// length of one reading.</summary>
    private sealed record LiveSession(
        AppAudioSessionKey Key,
        string Name,
        int Level,
        bool Muted,
        bool Active,
        ISimpleAudioVolume Volume,
        object Com);

    /// <summary>One device reading and every COM object in it, released
    /// once each however many interfaces a session was read through.</summary>
    private sealed class DeviceReading(
        string? deviceName, object manager, IAudioSessionEnumerator sessions) : IDisposable
    {
        public string? DeviceName { get; } = deviceName;

        public List<LiveSession> Sessions { get; } = [];

        public void Dispose()
        {
            var released = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var comObject in Sessions.Select(s => s.Com)
                .Concat([sessions, manager]))
            {
                if (released.Add(comObject))
                {
                    AudioVolume.Release(comObject);
                }
            }
        }
    }
}

// Core Audio session interfaces, in exact vtable order with base
// interfaces flattened in; unused members keep placeholder signatures so
// the slots line up.

[ComImport]
[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    // IAudioSessionManager
    [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint streamFlags, out IntPtr control);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint streamFlags, out IntPtr volume);

    // IAudioSessionManager2
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(IntPtr notification);
    [PreserveSig] int UnregisterSessionNotification(IntPtr notification);
    [PreserveSig] int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr notification);
    [PreserveSig] int UnregisterDuckNotification(IntPtr notification);
}

[ComImport]
[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, out IAudioSessionControl session);
}

[ComImport]
[Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);
    [PreserveSig] int GetGroupingParam(out Guid grouping);
    [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
}

[ComImport]
[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    // IAudioSessionControl
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
    [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);
    [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
    [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);
    [PreserveSig] int GetGroupingParam(out Guid grouping);
    [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr eventContext);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);

    // IAudioSessionControl2
    [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetProcessId(out uint processId);
    [PreserveSig] int IsSystemSoundsSession();
    [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
}

[ComImport]
[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, IntPtr eventContext);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr eventContext);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}
