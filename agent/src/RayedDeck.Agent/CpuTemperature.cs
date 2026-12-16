using System.Diagnostics;
using System.Net.Http;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The CPU temperature investigation, and the routes it left open.
///
/// Windows itself has no trustworthy non-admin CPU sensor. The ACPI
/// WMI thermal zones (MSAcpi_ThermalZoneTemperature) are absent on
/// most machines, frozen or coarse where they exist, and measure a
/// zone the firmware chose rather than the CPU package. The real
/// package and core sensors live behind model-specific registers a
/// kernel driver has to read, which is why LibreHardwareMonitor and
/// HWiNFO install one and ask for administrator rights; vendor
/// services (Intel, AMD, a motherboard suite) expose their own
/// private interfaces, each different and none a contract. This
/// agent installs no driver, bundles none, and never asks to run as
/// administrator, so none of those is a route it will take itself.
///
/// What remains is honest and real: a hardware monitor the person
/// at the PC already runs has done the driver part itself. Older
/// LibreHardwareMonitor and OpenHardwareMonitor publish WMI
/// namespaces readable without elevation; current
/// LibreHardwareMonitor (0.9.5 and later) removed that provider —
/// v0.7.5 asked WMI only, so a running current copy showed no
/// temperature on the real PC — and its Remote Web Server is the
/// replacement. That server is off until the person turns it on
/// (Options, Remote Web Server, Run); this agent then reads its
/// /metrics endpoint at the fixed loopback address and default
/// port, no proxy, no redirects, bounded and short-timed, and only
/// while that program is actually running, so an ordinary PC is
/// never probed. Nothing here turns a server on, opens a port or
/// asks for elevation, and the web server's own exposure is its
/// owner's choice, said in the setup notes.
///
/// No such program running — the ordinary PC — is null, and the
/// panel says the temperature is unavailable rather than showing a
/// firmware zone dressed as a package. Which stage answered what
/// is logged when it changes (fixed words and counts only), so
/// "it is running but no temperature" can be answered from the
/// copied diagnostics: not running, running with neither WMI nor
/// its web server answering, sensors but no CPU temperature among
/// them, or a read error.
/// </summary>
internal sealed class CpuTemperature
{
    private readonly AgentLog _log;

    // A sensor reading, not a counter: five seconds is fresher than a
    // package temperature moves, and a namespace or server that is
    // not there is not asked for on every poll. The core sampler is
    // untouched.
    private readonly CachedReading<Reading> _reading;
    private string? _noted;

    // Which route answered last. A current LibreHardwareMonitor has
    // no WMI provider at all, so probing both missing namespaces
    // before its web server, every five seconds, was two failed WMI
    // connections a reading for an answer already known. The route
    // that worked is asked first; where it stops answering the whole
    // probe runs again, so a monitor swapped or updated is found the
    // same reading, never a cache later.
    private string? _lastSource;

    // The state poll's own process snapshot, where it gave one:
    // whether a monitor runs was two full process enumerations a
    // reading (one a name), for a fact the poll had just read. Null
    // where no snapshot could be taken, and the old question is
    // asked rather than the temperature lost with it.
    private volatile ProcessSnapshot? _snapshot;

    private sealed record Reading(double? Celsius);

    public CpuTemperature(AgentLog log)
    {
        _log = log;
        _reading = new CachedReading<Reading>(TimeSpan.FromSeconds(5), Read);
    }

    public double? Celsius(ProcessSnapshot? snapshot = null)
    {
        _snapshot = snapshot;
        return _reading.Get()?.Celsius;
    }

    private Reading? Read()
    {
        var snapshot = _snapshot;
        var libre = snapshot?.HasProcess("LibreHardwareMonitor")
            ?? Running("LibreHardwareMonitor");
        var open = snapshot?.HasProcess("OpenHardwareMonitor")
            ?? Running("OpenHardwareMonitor");
        if (!libre && !open)
        {
            Note("monitor-not-running");
            return new Reading(null);
        }

        if (_lastSource == "web" && libre
            && ReadWebServer() is ({ } known, _)
            && CpuTemperatureSelection.Select(known) is { } warm)
        {
            Note("ok source=web");
            return new Reading(warm);
        }

        var sensors = 0;
        var answered = false;
        foreach (var wmiNamespace in new[]
                 { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
        {
            // No WHERE: the provider's own filtering is one more thing
            // that can quietly answer nothing, and the whole sensor
            // list is small. The type is matched here.
            var rows = Wmi.Query(
                wmiNamespace,
                "SELECT Name, Identifier, Parent, SensorType, Value FROM Sensor",
                "Name", "Identifier", "Parent", "SensorType", "Value");
            if (rows is null)
            {
                continue;
            }

            answered = true;
            var temperatures = rows
                .Where(row => string.Equals(
                    Wmi.Text(row, "SensorType"), "Temperature",
                    StringComparison.OrdinalIgnoreCase))
                .Select(row => new HardwareTemperatureSensor(
                    Wmi.Text(row, "Name") ?? string.Empty,
                    Wmi.Text(row, "Identifier") ?? string.Empty,
                    Wmi.Text(row, "Parent") ?? string.Empty,
                    Wmi.Real(row, "Value") ?? double.NaN))
                .ToList();
            sensors += temperatures.Count;
            if (CpuTemperatureSelection.Select(temperatures) is { } celsius)
            {
                _lastSource = "wmi";
                Note("ok source=wmi");
                return new Reading(celsius);
            }
        }

        if (libre)
        {
            var (web, error) = ReadWebServer();
            if (web is not null)
            {
                answered = true;
                sensors += web.Count;
                if (CpuTemperatureSelection.Select(web) is { } celsius)
                {
                    _lastSource = "web";
                    Note("ok source=web");
                    return new Reading(celsius);
                }
            }
            else if (error is not null && !answered)
            {
                Note($"running-no-wmi-web-{error}");
                return new Reading(null);
            }
        }

        Note(answered
            ? $"no-cpu-temperature-sensor sensors={sensors}"
            : "running-no-wmi-no-web");
        return new Reading(null);
    }

    private void Note(string state)
    {
        if (_noted == state)
        {
            return;
        }

        _noted = state;
        _log.Write(
            state.StartsWith("ok", StringComparison.Ordinal)
                ? AgentLogLevel.Info
                : AgentLogLevel.Warning,
            "cpu-temperature", $"state={state}");
    }

    private static bool Running(string name)
    {
        try
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes)
            {
                process.Dispose();
            }

            return processes.Length > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.ComponentModel.Win32Exception
                                       or PlatformNotSupportedException)
        {
            return false;
        }
    }

    // The monitor's own server at its default loopback address, fixed
    // here: nothing a phone sent is an address, and no other host is
    // ever asked. No proxy (a configured proxy is not meant for this
    // PC), no redirects, a short timeout so a closed port cannot
    // hold a state poll, and a bounded body.
    private static readonly HttpClient Web = new(new HttpClientHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
    })
    {
        Timeout = TimeSpan.FromMilliseconds(800),
    };

    private static (IReadOnlyList<HardwareTemperatureSensor>? Sensors, string? Error)
        ReadWebServer()
    {
        try
        {
            using var response = Web
                .GetAsync("http://127.0.0.1:8085/metrics",
                    HttpCompletionOption.ResponseHeadersRead)
                .GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                // 401 is its authentication turned on; the agent holds
                // no credentials for it and asks for none.
                return (null, $"http-{(int)response.StatusCode}");
            }

            using var stream = response.Content.ReadAsStream();
            var buffer = new byte[1024 * 1024];
            var total = 0;
            int read;
            while (total < buffer.Length
                   && (read = stream.Read(buffer, total, buffer.Length - total)) > 0)
            {
                total += read;
            }

            return (LibreHardwareMonitorMetrics.Parse(
                System.Text.Encoding.UTF8.GetString(buffer, 0, total)), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                       or IOException or InvalidOperationException)
        {
            // A closed port is the server simply not turned on, the
            // ordinary answer; it is not an error worth naming apart.
            return (null, null);
        }
    }
}
