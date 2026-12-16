using System.Security.Cryptography;
using System.Text;

namespace RayedDeck.Core;

/// <summary>
/// Opaque ids for things Windows names in ways the phone must never
/// see: a display's WMI instance, a pinned shortcut's file, an audio
/// endpoint's device id. The id is the first 32 lowercase hex
/// characters of the SHA-256 of a namespaced agent-side identity, so
/// it is the same id on every run for the same thing — a tile made
/// today still names it after an agent update — while carrying no
/// path, device id or instance name in it. The namespace keeps a
/// display and an audio device that somehow share an identity string
/// from ever sharing an id.
/// </summary>
public static class OpaqueIds
{
    public static string For(string kind, string identity) =>
        Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes($"ol-deck:{kind}:{identity}:v1")))[..32];
}

/// <summary>The bounds the v0.7.5 state additions keep, in one place:
/// a PC with more displays, pinned apps or audio endpoints than these
/// is a PC whose enumeration something is wrong with, and the state a
/// phone polls every second stays a bounded document either way.</summary>
public static class DeviceControlRules
{
    public const int MaxDisplays = 8;
    public const int MaxTaskbarApps = 48;
    public const int MaxAudioDevicesEach = 32;

    /// <summary>A monitor's own brightness range as the wire's 0..100.
    /// DDC/CI monitors report their own minimum and maximum, which are
    /// often 0 and 100 and sometimes not; the phone's slider is a
    /// percent either way. Null when the range is not a range.</summary>
    public static int? BrightnessPercent(long minimum, long current, long maximum) =>
        maximum > minimum
            ? (int)Math.Round(
                Math.Clamp((double)(current - minimum) / (maximum - minimum), 0, 1) * 100)
            : null;

    /// <summary>The wire's 0..100 back in a monitor's own range.</summary>
    public static long BrightnessRaw(long minimum, long maximum, int percent) =>
        maximum > minimum
            ? minimum + (long)Math.Round(
                (maximum - minimum) * Math.Clamp(percent, 0, 100) / 100.0)
            : minimum;

    /// <summary>One requested level as an internal panel can take it.
    /// WMI's WmiMonitorBrightness lists the levels the panel really
    /// offers — sometimes every percent, sometimes a handful — and
    /// WmiSetBrightness wants one of those, so a request lands on the
    /// nearest offered level rather than being refused or faked. No
    /// list, or nothing usable in it, is the request itself.</summary>
    public static int NearestLevel(IReadOnlyList<int>? levels, int percent)
    {
        var wanted = Math.Clamp(percent, 0, 100);
        var usable = (levels ?? []).Where(level => level is >= 0 and <= 100).ToList();
        return usable.Count == 0
            ? wanted
            : usable.OrderBy(level => Math.Abs(level - wanted)).ThenBy(level => level).First();
    }
}

/// <summary>What a fixed Windows control really is. A toggle has a
/// state Windows can be asked for and a switch the agent may move; an
/// action has no on or off at all; and an unavailable control is one
/// this version will not pretend to move. The words a tile and a
/// catalogue show follow from this, so nothing is ever offered as a
/// toggle that is really a Settings page.</summary>
public enum WindowsControlKind
{
    Toggle,
    Action,
    Unavailable,
}

/// <summary>One fixed Windows control: a notification-panel button as a
/// tile may name it. <see cref="SettingsPage"/> is the one fixed
/// ms-settings page still opened as itself (All settings, which is an
/// action by nature), and the chords carry their
/// <see cref="Modifiers"/> and <see cref="KeyId"/>. Nothing here is
/// ever supplied by the phone: a tile names an id from this list, and
/// the agent runs the one fixed thing that id means.</summary>
public sealed record WindowsControlDefinition(
    string Id,
    string Label,
    string Subtitle,
    string Icon,
    WindowsControlKind Kind,
    string? SettingsPage = null,
    HotkeyModifiers Modifiers = HotkeyModifiers.None,
    string? KeyId = null);

/// <summary>
/// The Windows notification-panel controls, fixed and honest.
///
/// Location, night light, VPN and focus assist are real toggles, each
/// behind the guard its mechanism needs (see WindowsToggles.cs for the
/// pure rules and the agent for the registry, RAS and COM calls):
/// location only where the device allows it and no policy locks it,
/// night light only where Windows' own state value has the one exact
/// shape that is understood, a VPN only where Windows has a configured
/// one, focus assist only where its profile can be read. Where a guard
/// refuses, the tile is unavailable and says why in a word or two; it
/// never falls back to opening a Settings page dressed as a switch,
/// which is what the user called inconvenient.
///
/// All settings, Connect, Project and Screen snip are actions, not an
/// on or off: Settings opens, and Win+K, Win+P and Win+Shift+S are the
/// real documented chords, reported as sent rather than as done.
/// Network is unavailable in this version, plainly: the connection
/// carrying ol-deck is never switched off, no adapter is ever
/// disabled, and no safe non-administrator Wi-Fi radio route was
/// proven, so there is no honest switch to offer yet.
/// </summary>
public static class WindowsControls
{
    public const string Location = "location";
    public const string NightLight = "night-light";
    public const string AllSettings = "all-settings";
    public const string Network = "network";
    public const string Connect = "connect";
    public const string Project = "project";
    public const string Vpn = "vpn";
    public const string FocusAssist = "focus-assist";
    public const string ScreenSnip = "screen-snip";

    public static IReadOnlyList<WindowsControlDefinition> All { get; } =
    [
        new(Location, "Location", "On/off toggle", "SEARCH",
            WindowsControlKind.Toggle),
        new(NightLight, "Night light", "On/off toggle", "MOON",
            WindowsControlKind.Toggle),
        new(AllSettings, "All settings", "Opens Settings", "GEAR",
            WindowsControlKind.Action, "ms-settings:"),
        new(Network, "Network", "Unavailable", "ACTIVITY",
            WindowsControlKind.Unavailable),
        new(Connect, "Connect", "Win+K", "DESKTOP",
            WindowsControlKind.Action, null, HotkeyModifiers.Win, "K"),
        new(Project, "Project", "Win+P", "DISPLAY_OFF",
            WindowsControlKind.Action, null, HotkeyModifiers.Win, "P"),
        new(Vpn, "VPN", "On/off toggle", "LOCK",
            WindowsControlKind.Toggle),
        new(FocusAssist, "Focus assist", "On/off toggle", "MOON",
            WindowsControlKind.Toggle),
        new(ScreenSnip, "Screen snip", "Win+Shift+S", "CAMERA",
            WindowsControlKind.Action, null,
            HotkeyModifiers.Win | HotkeyModifiers.Shift, "S"),
    ];

    public static WindowsControlDefinition? Find(string? id) =>
        All.FirstOrDefault(control => control.Id == id);

    public static bool IsKnown(string? id) => Find(id) is not null;

    /// <summary>What running an action reports, in the phone's words: a
    /// chord was sent, Settings was opened. Neither claims a state
    /// moved, because an action has none.</summary>
    public static string RanMessage(WindowsControlDefinition control) =>
        control.SettingsPage is not null
            ? "Settings opened on the PC."
            : $"{control.Subtitle} shortcut sent.";

    /// <summary>The one sentence an editor or a catalogue may promise
    /// for a control, following its kind exactly: a guarded toggle, a
    /// real action, or unavailable with the reason kept.</summary>
    public static string EditorNote(WindowsControlDefinition control) =>
        control.Kind switch
        {
            WindowsControlKind.Toggle =>
                "A real on/off toggle, lit while it is on and read back "
                + "from Windows after every tap. Where Windows will not "
                + "allow or will not say — a policy lock, a device switch "
                + "off, no configured VPN — the tile is unavailable and "
                + "says so, never a Settings page in a toggle's clothes.",
            WindowsControlKind.Unavailable =>
                "Unavailable in this version. The connection carrying "
                + "ol-deck is never switched off and no adapter is ever "
                + "disabled, and no safe Wi-Fi switch was proven, so "
                + "there is no honest toggle to offer yet.",
            _ => control.SettingsPage is not null
                ? "An action, not a switch: the tile opens Settings."
                : "A real Windows shortcut, sent by the agent and "
                  + "reported as sent.",
        };
}

/// <summary>One temperature sensor as an already-installed hardware
/// monitor reports it over WMI, in the words that monitor used.</summary>
public sealed record HardwareTemperatureSensor(
    string Name, string Identifier, string Parent, double Celsius);

/// <summary>
/// Which of an already-installed LibreHardwareMonitor or
/// OpenHardwareMonitor's temperature sensors may speak for the CPU,
/// pure so the choice is tested without either program.
///
/// This is the one CPU temperature route that is both real and safe:
/// a monitor the person at the PC already installed and is running
/// has done the kernel-driver and elevation part itself, and reading
/// the WMI namespace it publishes needs neither. The agent installs
/// no driver, asks for no administrator rights, and never reads the
/// ACPI thermal zones, which are absent or frozen on most machines
/// and are not the CPU package where they exist. No such program
/// running is null, exactly as before.
///
/// A package sensor wins — "CPU Package", AMD's "Core (Tctl/Tdie)" —
/// because that is the number those programs headline; with none,
/// the hottest CPU core sensor is the honest closest thing. A sensor
/// whose identifier and parent do not name a CPU never speaks here,
/// however warm the GPU, the motherboard or a drive is, and every
/// value passes the same sanity bound as the GPU's.
/// </summary>
public static class CpuTemperatureSelection
{
    public static double? Select(IReadOnlyList<HardwareTemperatureSensor> sensors)
    {
        // Not every Temperature entry is a live temperature: those
        // programs also list "Distance to TjMax" (which falls as the
        // chip heats), fixed limits and a sensor resolution. None of
        // those may speak, however plausible the number looks.
        static bool NotLive(string name) => new[]
            { "distance", "tjmax", "limit", "critical", "resolution", "threshold" }
            .Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

        var cpu = sensors
            .Where(sensor => !NotLive(sensor.Name)
                && (sensor.Identifier.Contains("cpu", StringComparison.OrdinalIgnoreCase)
                    || sensor.Parent.Contains("cpu", StringComparison.OrdinalIgnoreCase)))
            .Select(sensor => (Sensor: sensor, Value: TemperatureRules.Sane(sensor.Celsius)))
            .Where(entry => entry.Value is > 0)
            .ToList();
        if (cpu.Count == 0)
        {
            return null;
        }

        static bool Package(string name) =>
            name.Contains("package", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tctl", StringComparison.OrdinalIgnoreCase)
            || name.Contains("tdie", StringComparison.OrdinalIgnoreCase);

        var packages = cpu.Where(entry => Package(entry.Sensor.Name)).ToList();
        // Two sockets would offer two packages; the hotter is the one
        // a desk panel should not hide.
        return (packages.Count > 0 ? packages : cpu).Max(entry => entry.Value);
    }
}

/// <summary>
/// LibreHardwareMonitor's own web server, parsed. Current releases
/// (0.9.5 and later) no longer publish the root\LibreHardwareMonitor
/// WMI namespace the older ones did — the provider was removed — so
/// a running current copy answers no WMI query however elevated it
/// is, which is exactly what the real PC showed. Its Remote Web
/// Server is the replacement, off until the person at the PC turns
/// it on, and its /metrics endpoint is one line a sensor in base
/// units with an invariant decimal point:
///
/// lhm_cpu_temperature_celsius {"sensorName"="CPU Package", ...,
/// "hardwareId"="/intelcpu/0", "sensorId"=...} 45.5
///
/// with a millisecond timestamp after the value in some releases,
/// which list a sensor's recent history, so the latest sample of a
/// sensor wins. Only the CPU temperature metric is read; the sensors
/// then go through the same choice as the WMI ones, so a Distance to
/// TjMax or a fixed limit speaks in neither route. Pure, so the
/// shapes are tested without a server.
/// </summary>
public static class LibreHardwareMonitorMetrics
{
    public const string CpuTemperatureMetric = "lhm_cpu_temperature_celsius";

    public static IReadOnlyList<HardwareTemperatureSensor> Parse(string body)
    {
        var latest = new Dictionary<string, (long At, HardwareTemperatureSensor Sensor)>(
            StringComparer.Ordinal);
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(CpuTemperatureMetric, StringComparison.Ordinal))
            {
                continue;
            }

            var open = line.IndexOf('{');
            var close = line.LastIndexOf('}');
            if (open < 0 || close <= open)
            {
                continue;
            }

            var fields = line[(close + 1)..]
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0
                || !double.TryParse(fields[0],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var value))
            {
                continue;
            }

            var labels = line[(open + 1)..close];
            var name = Label(labels, "sensorName") ?? string.Empty;
            var hardware = Label(labels, "hardwareId") ?? string.Empty;
            var sensorId = Label(labels, "sensorId") ?? name;
            var at = fields.Length > 1 && long.TryParse(fields[1], out var stamp)
                ? stamp
                : -1;
            var key = $"{hardware} {sensorId} {name}";
            if (!latest.TryGetValue(key, out var held) || at >= held.At)
            {
                latest[key] = (at, new HardwareTemperatureSensor(
                    name, sensorId, hardware, value));
            }
        }

        return latest.Values.Select(entry => entry.Sensor).ToList();
    }

    private static string? Label(string labels, string name)
    {
        var marker = $"\"{name}\"=\"";
        var start = labels.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        start += marker.Length;
        var end = labels.IndexOf('"', start);
        return end < 0 ? null : labels[start..end];
    }
}
