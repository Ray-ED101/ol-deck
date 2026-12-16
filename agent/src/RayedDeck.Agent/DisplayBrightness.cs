using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How a brightness change ended.</summary>
internal enum BrightnessStatus
{
    Done,
    Unknown,
    Refused,
}

internal sealed record BrightnessResult(BrightnessStatus Status, BrightnessResponse? Response);

/// <summary>
/// A display's real brightness, both ways Windows really offers it.
///
/// An internal panel is WMI: WmiMonitorBrightness for the level and
/// the levels the panel offers, WmiMonitorBrightnessMethods'
/// WmiSetBrightness to move it, snapped to an offered level. An
/// external monitor is DDC/CI through dxva2 — the physical monitors
/// behind each display, GetMonitorBrightness and
/// SetMonitorBrightness in the monitor's own range, normalised to a
/// percent in Core. A monitor with DDC/CI switched off in its own
/// menu, one behind a dock or a KVM that does not pass it, and a
/// desktop with no WMI panel are all ordinary: the display is listed
/// unavailable with no number, and no gamma ramp is ever dressed up
/// as brightness, because gamma changes the picture, not the
/// backlight, and would fight every colour profile on the PC.
///
/// A drag is a stream of levels, and this is built for it. An
/// internal panel goes as fast as requests arrive, one WMI call and
/// its readback, never a whole re-enumeration. An external monitor
/// goes through one latest-wins throttle of its own (see Core): a
/// bounded minimum interval down the cable, one pending slot a newer
/// level replaces whole, and the readback of the change that really
/// happened. The state reading is cached for two seconds — short
/// enough that a brightness changed on the PC or the monitor's own
/// buttons is on the panel within a poll or two, long enough that
/// DDC/CI is asked at most once in two seconds a display, never
/// once a poll — and a successful set writes its readback into that cache,
/// so the next state is the new level rather than a stale one the
/// slider would snap back to. Each display is fault-isolated: one
/// monitor that will not answer costs its own number, never the list
/// or the state around it. Instance names, device names and handles
/// stay in here; the wire sees opaque ids.
/// </summary>
internal sealed class DisplayBrightness(AgentLog? log = null)
{
    private sealed record Display(
        string Id,
        string Name,
        int? Brightness,
        bool Available,
        string Kind,
        string? WmiInstance = null,
        IReadOnlyList<int>? Levels = null,
        string? DeviceName = null,
        int PhysicalIndex = 0);

    /// <summary>How long a reading may answer the state. Two seconds
    /// is the balance the class remarks name: an outside change is
    /// visible within a poll or two, and a monitor cable is never
    /// asked more than once in two seconds for a number nobody moved.</summary>
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly object _readGate = new();
    private readonly object _wmiGate = new();
    private readonly Dictionary<string, LatestWinsThrottle> _throttles =
        new(StringComparer.Ordinal);
    private IReadOnlyList<Display>? _displays;
    private DateTimeOffset _readAt = DateTimeOffset.MinValue;
    private string? _lastDiagnostic;

    public IReadOnlyList<DisplayState>? State() =>
        Displays(fresh: false)?
            .Select(d => new DisplayState(d.Id, d.Name, d.Brightness, d.Available, d.Kind))
            .ToList();

    /// <summary>One display's brightness set and read back. The id is
    /// matched against the displays this PC was just read as having —
    /// a drag never re-enumerates every monitor a level — and against
    /// a fresh reading where nothing young enough is held, so a
    /// monitor unplugged between the state and the slider is unknown
    /// and one that will not move is refused rather than reported at
    /// the level asked for.</summary>
    public async Task<BrightnessResult> SetAsync(string id, int level)
    {
        if (Lookup(id) is not { } display)
        {
            return new BrightnessResult(BrightnessStatus.Unknown, null);
        }

        int? applied;
        if (!display.Available)
        {
            applied = null;
        }
        else if (display.WmiInstance is { } instance)
        {
            // As fast as requests arrive, one at a time so two phones
            // cannot interleave a call and the other's readback.
            lock (_wmiGate)
            {
                applied = SetInternal(display, instance, level);
            }
        }
        else
        {
            applied = await Throttle(id).Submit(level).ConfigureAwait(false);
        }

        if (applied is not { } readBack)
        {
            // Whatever this PC's displays are now, the held reading is
            // not to be trusted for the next poll.
            lock (_gate)
            {
                _displays = null;
                _readAt = DateTimeOffset.MinValue;
            }

            return new BrightnessResult(BrightnessStatus.Refused, null);
        }

        lock (_gate)
        {
            if (_displays is { } held)
            {
                _displays = held
                    .Select(d => d.Id == id ? d with { Brightness = readBack } : d)
                    .ToList();
                _readAt = DateTimeOffset.UtcNow;
            }
        }

        return new BrightnessResult(BrightnessStatus.Done,
            new BrightnessResponse(true, id, readBack));
    }

    /// <summary>The one throttle a display's DDC/CI changes go through,
    /// made with the display and kept for it. The apply looks the
    /// display up as it is when the change really goes down the cable,
    /// never as it was when a replaced level arrived.</summary>
    private LatestWinsThrottle Throttle(string id)
    {
        lock (_gate)
        {
            if (!_throttles.TryGetValue(id, out var throttle))
            {
                throttle = new LatestWinsThrottle(level =>
                    Held(id) is { Available: true, DeviceName: { } device } display
                        ? SetPhysical(device, display.PhysicalIndex, level)
                        : null);
                _throttles[id] = throttle;
            }

            return throttle;
        }
    }

    private Display? Held(string id)
    {
        lock (_gate)
        {
            return _displays?.FirstOrDefault(d => d.Id == id);
        }
    }

    private Display? Lookup(string id)
    {
        lock (_gate)
        {
            // A held reading a drag is keeping young, or one only a
            // little past the state's window, still names this PC's
            // displays; anything older is read again before a level
            // is sent anywhere.
            var age = DateTimeOffset.UtcNow - _readAt;
            if (_displays is not null && age >= TimeSpan.Zero
                && age < TimeSpan.FromSeconds(30))
            {
                return _displays.FirstOrDefault(d => d.Id == id);
            }
        }

        return Displays(fresh: true)?.FirstOrDefault(d => d.Id == id);
    }

    private IReadOnlyList<Display>? Displays(bool fresh)
    {
        lock (_gate)
        {
            var age = DateTimeOffset.UtcNow - _readAt;
            if (!fresh && age >= TimeSpan.Zero && age < CacheFor)
            {
                return _displays;
            }
        }

        lock (_readGate)
        {
            lock (_gate)
            {
                var age = DateTimeOffset.UtcNow - _readAt;
                if (!fresh && age >= TimeSpan.Zero && age < CacheFor)
                {
                    return _displays;
                }
            }

            IReadOnlyList<Display>? read;
            try
            {
                read = Read();
            }
            catch (Exception)
            {
                // The whole boundary: a driver that throws something
                // nobody listed costs this reading alone, cached as
                // its failure for the same window so it is asked once
                // in a while rather than once a poll.
                read = null;
            }

            lock (_gate)
            {
                _displays = read;
                _readAt = DateTimeOffset.UtcNow;
                return _displays;
            }
        }
    }

    /// <summary>An internal panel moved and read back from its own WMI
    /// instance alone — the call and the number, not every display on
    /// the PC.</summary>
    private static int? SetInternal(Display display, string instance, int level)
    {
        if (!Wmi.CallFirst(
                @"root\WMI",
                "SELECT InstanceName FROM WmiMonitorBrightnessMethods",
                "InstanceName",
                value => value as string == instance,
                "WmiSetBrightness",
                // The documented pair: a timeout in seconds, then the
                // level as the byte the method declares.
                1u, (byte)DeviceControlRules.NearestLevel(display.Levels, level)))
        {
            return null;
        }

        var row = (Wmi.Query(
                @"root\WMI",
                "SELECT CurrentBrightness, InstanceName FROM WmiMonitorBrightness",
                "CurrentBrightness", "InstanceName") ?? [])
            .FirstOrDefault(r => Wmi.Text(r, "InstanceName") == instance);
        return row is not null
            && Wmi.Number(row, "CurrentBrightness") is { } current and >= 0 and <= 100
            ? (int)current
            : null;
    }

    private IReadOnlyList<Display> Read()
    {
        var displays = new List<Display>();
        var internalHardware = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var internalCount = 0;
        var suppressed = 0;
        try
        {
            var panels = Internal(internalHardware);
            internalCount = panels.Count;
            displays.AddRange(panels);
        }
        catch (Exception)
        {
            // No WMI panel on this PC is the ordinary desktop answer.
        }

        try
        {
            displays.AddRange(External(internalHardware, out suppressed));
        }
        catch (Exception)
        {
            // dxva2 refusing whole costs the external list, not the panel.
        }

        var read = displays
            .GroupBy(d => d.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(DeviceControlRules.MaxDisplays)
            .ToList();
        // Counts alone, when they change: how many panels WMI named,
        // how many display devices were taken for one of them, and
        // what the panel was really sent. That is the evidence a
        // missing selector or a missing monitor can be judged from,
        // with no device name or instance in the log. The dedupe is
        // by hardware model — WMI and the display devices share no
        // instance identity this can prove — so an external monitor
        // of the internal panel's exact model would be taken for the
        // panel; identical external monitors keep their own device
        // and index, and are never merged with each other.
        var diagnostic = $"internal={internalCount} suppressed={suppressed} "
            + $"external={read.Count(d => d.Kind == "external")} "
            + $"unavailable={read.Count(d => !d.Available)} total={read.Count}";
        if (diagnostic != _lastDiagnostic)
        {
            _lastDiagnostic = diagnostic;
            log?.Write(AgentLogLevel.Info, "displays", diagnostic);
        }

        return read;
    }

    private static IReadOnlyList<Display> Internal(HashSet<string> hardware)
    {
        var rows = Wmi.Query(
            @"root\WMI",
            "SELECT Active, CurrentBrightness, InstanceName, Level "
            + "FROM WmiMonitorBrightness",
            "Active", "CurrentBrightness", "InstanceName", "Level");
        // A desktop's panels are external: no active internal row
        // means the methods and names queries below have nothing to
        // describe, and two WMI connections every two seconds to
        // learn that again was real work for an empty answer. The
        // level query itself is still asked every reading.
        var active = (rows ?? [])
            .Where(row => Wmi.Text(row, "InstanceName") is { Length: > 0 }
                && Wmi.Flag(row, "Active") != false)
            .ToList();
        if (active.Count == 0)
        {
            return [];
        }

        var methods = (Wmi.Query(
                @"root\WMI",
                "SELECT InstanceName FROM WmiMonitorBrightnessMethods",
                "InstanceName") ?? [])
            .Select(row => Wmi.Text(row, "InstanceName"))
            .Where(name => name is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = MonitorNames();
        var displays = new List<Display>();
        foreach (var row in active)
        {
            var instance = Wmi.Text(row, "InstanceName")!;

            if (HardwareId(instance) is { } id)
            {
                hardware.Add(id);
            }

            var current = Wmi.Number(row, "CurrentBrightness");
            displays.Add(new Display(
                OpaqueIds.For("display-internal", instance.ToUpperInvariant()),
                names.GetValueOrDefault(instance)
                    ?? (displays.Count == 0
                        ? "Internal display"
                        : $"Internal display {displays.Count + 1}"),
                current is >= 0 and <= 100 ? (int)current : null,
                methods.Contains(instance) && current is not null,
                "internal",
                WmiInstance: instance,
                Levels: Wmi.Numbers(row, "Level").Select(level => (int)level).ToList()));
        }

        return displays;
    }

    /// <summary>The panels' own names from WmiMonitorID, by instance.
    /// A name Windows will not give up costs the name alone.</summary>
    private static Dictionary<string, string> MonitorNames()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in Wmi.Query(
                     @"root\WMI",
                     "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID",
                     "InstanceName", "UserFriendlyName") ?? [])
        {
            if (Wmi.Text(row, "InstanceName") is not { } instance)
            {
                continue;
            }

            var text = new string(Wmi.Numbers(row, "UserFriendlyName")
                .Where(code => code is > 0 and <= char.MaxValue)
                .Select(code => (char)code).ToArray());
            if (Validation.CleanDisplayName(text, 64) is { } name)
            {
                names[instance] = name;
            }
        }

        return names;
    }

    private static string? HardwareId(string instance)
    {
        var parts = instance.Split('\\');
        return parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
    }

    // -- DDC/CI ------------------------------------------------------------

    private static IReadOnlyList<Display> External(
        HashSet<string> internalHardware, out int suppressed)
    {
        suppressed = 0;
        var displays = new List<Display>();
        foreach (var (monitor, device) in Monitors())
        {
            // The internal panel also appears as a display; where its
            // hardware id says so, WMI already spoke for it and DDC/CI
            // does not list it a second time.
            var (deviceString, hardware) = DisplayDevice(device);
            if (hardware is not null && internalHardware.Contains(hardware))
            {
                suppressed++;
                continue;
            }

            WithPhysical(monitor, (index, handle, description) =>
            {
                int? brightness = null;
                try
                {
                    if (GetMonitorBrightness(handle, out var minimum, out var current,
                            out var maximum))
                    {
                        brightness = DeviceControlRules.BrightnessPercent(
                            minimum, current, maximum);
                    }
                }
                catch (Exception ex) when (ex is DllNotFoundException
                                               or EntryPointNotFoundException)
                {
                    // No dxva2: listed, unavailable, honestly.
                }

                displays.Add(new Display(
                    OpaqueIds.For("display-external",
                        $"{device.ToUpperInvariant()}|{index}|{hardware ?? description}"),
                    Validation.CleanDisplayName(description, 64)
                        ?? Validation.CleanDisplayName(deviceString, 64)
                        ?? $"Display {displays.Count + 1}",
                    brightness,
                    brightness is not null,
                    "external",
                    DeviceName: device,
                    PhysicalIndex: index));
            });
        }

        return displays;
    }

    /// <summary>One DDC/CI change whole, on one open handle: the
    /// monitor's own range, the level in it, and the level read back
    /// from the monitor itself. A monitor still settling is asked
    /// once more, bounded; what it then says is the answer, even
    /// where that is not the level asked for.</summary>
    private static int? SetPhysical(string device, int physicalIndex, int level)
    {
        int? applied = null;
        foreach (var (monitor, name) in Monitors())
        {
            if (!string.Equals(name, device, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            WithPhysical(monitor, (index, handle, description) =>
            {
                if (index != physicalIndex
                    || !GetMonitorBrightness(handle, out var minimum, out _, out var maximum))
                {
                    return;
                }

                var wanted = (uint)DeviceControlRules.BrightnessRaw(minimum, maximum, level);
                if (!SetMonitorBrightness(handle, wanted)
                    || !GetMonitorBrightness(handle, out minimum, out var current, out maximum))
                {
                    return;
                }

                if (current != wanted)
                {
                    Thread.Sleep(40);
                    // Only a reading that succeeded replaces the first;
                    // a refused one leaves the real readback standing.
                    if (GetMonitorBrightness(
                            handle, out var settledMinimum, out var settled,
                            out var settledMaximum))
                    {
                        (minimum, current, maximum) =
                            (settledMinimum, settled, settledMaximum);
                    }
                }

                applied = DeviceControlRules.BrightnessPercent(minimum, current, maximum);
            });
        }

        return applied;
    }

    private static List<(IntPtr Monitor, string Device)> Monitors()
    {
        var monitors = new List<(IntPtr, string)>();
        _ = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero,
            (monitor, _, _, _) =>
            {
                var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
                if (GetMonitorInfo(monitor, ref info) && info.Device.Length > 0)
                {
                    monitors.Add((monitor, info.Device));
                }

                return true;
            },
            IntPtr.Zero);
        return monitors;
    }

    private static (string? DeviceString, string? Hardware) DisplayDevice(string device)
    {
        var info = new DisplayDeviceInfo { Size = (uint)Marshal.SizeOf<DisplayDeviceInfo>() };
        return EnumDisplayDevices(device, 0, ref info, 0)
            ? (info.DeviceString, HardwareId(info.DeviceId))
            : (null, null);
    }

    /// <summary>The physical monitors behind one display, each handed
    /// over with its handle open and destroyed afterwards whatever
    /// happened, because a leaked DDC/CI handle is a monitor that
    /// stops answering.</summary>
    private static void WithPhysical(IntPtr monitor, Action<int, IntPtr, string> work)
    {
        PhysicalMonitor[]? physical = null;
        try
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0)
            {
                return;
            }

            physical = new PhysicalMonitor[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical))
            {
                physical = null;
                return;
            }

            for (var i = 0; i < physical.Length; i++)
            {
                try
                {
                    work(i, physical[i].Handle, physical[i].Description ?? string.Empty);
                }
                catch (Exception)
                {
                    // One physical monitor's trouble is its own.
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            physical = null;
        }
        finally
        {
            if (physical is { Length: > 0 })
            {
                _ = DestroyPhysicalMonitors((uint)physical.Length, physical);
            }
        }
    }

    private delegate bool MonitorEnumProc(
        IntPtr monitor, IntPtr deviceContext, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDeviceInfo
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(
        IntPtr deviceContext, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(
        string device, uint index, ref DisplayDeviceInfo info, uint flags);

    [DllImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(
        IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(
        IntPtr monitor, uint count, [Out] PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(
        uint count, PhysicalMonitor[] monitors);

    [DllImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorBrightness(
        IntPtr monitor, out uint minimum, out uint current, out uint maximum);

    [DllImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMonitorBrightness(IntPtr monitor, uint brightness);
}
