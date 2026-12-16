using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>How one control's tap ended, with the fixed diagnostic
/// word for the log where something refused. The word names a category
/// only; no path, value, phonebook, server or credential is ever in
/// it.</summary>
internal sealed record ControlOutcome(WindowsControlResponse Response, string? Diagnostic = null);

/// <summary>
/// The notification-panel controls, read and run.
///
/// The definitions are Core's and the phone named only an id. Location
/// and night light are the registry values Core's rules guard, focus
/// assist is the shell's quiet-hours COM, and the VPN is supported
/// RAS; each toggle is read back after a tap and a failed or
/// unverified change is an honest error with the actual state. All
/// settings, Connect, Project and Screen snip keep their real action
/// with no state invented for them, and Network is unavailable: the
/// connection carrying ol-deck is never switched off, no adapter is
/// ever disabled, and this does not even enumerate radios to claim a
/// label it did not prove.
///
/// Every control is cached for about three seconds of its own,
/// invalidated around a tap, and fault-isolated whole: one COM, RAS
/// or registry failure costs its own tile, never the others, the
/// state around them or the core sampler. Taps are serialised a
/// control at a time, and a VPN already dialling answers busy rather
/// than queueing a second dial behind the first.
/// </summary>
internal sealed class WindowsControlRunner
{
    private readonly RasVpn _vpn = new();
    private readonly Dictionary<string, CachedReading<WindowsControlState>> _cache;
    private readonly Dictionary<string, object> _gates;

    public WindowsControlRunner()
    {
        _cache = WindowsControls.All.ToDictionary(
            control => control.Id,
            control => new CachedReading<WindowsControlState>(
                TimeSpan.FromSeconds(3), () => Read(control)),
            StringComparer.Ordinal);
        _gates = WindowsControls.All.ToDictionary(
            control => control.Id, _ => new object(), StringComparer.Ordinal);
    }

    /// <summary>Every fixed control, in the panel's order. A reading
    /// that failed whole is that control unavailable, never a missing
    /// tile or a blanked state.</summary>
    public IReadOnlyList<WindowsControlState> States() =>
        WindowsControls.All.Select(control =>
            _cache[control.Id].Get()
            ?? new WindowsControlState(control.Id, false, null, "Unavailable")).ToList();

    public ControlOutcome Run(WindowsControlDefinition control)
    {
        var gate = _gates[control.Id];
        if (control.Id == WindowsControls.Vpn && !Monitor.TryEnter(gate))
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                "The VPN is already being changed. Windows has not answered yet, "
                + "so nothing else was started.", null), "busy");
        }

        if (control.Id != WindowsControls.Vpn)
        {
            Monitor.Enter(gate);
        }

        try
        {
            _cache[control.Id].Invalidate();
            try
            {
                return control.Id switch
                {
                    WindowsControls.Location => ToggleLocation(),
                    WindowsControls.NightLight => ToggleNightLight(),
                    WindowsControls.Vpn => _vpn.Toggle(),
                    WindowsControls.FocusAssist => FocusAssist.Toggle(),
                    WindowsControls.Network => new ControlOutcome(
                        new WindowsControlResponse(false,
                            "Network cannot be switched from the panel. The "
                            + "connection carrying ol-deck is never turned off, and "
                            + "no safe Wi-Fi switch was proven.", null), "unavailable"),
                    _ => RunAction(control),
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or System.Security.SecurityException
                                           or DllNotFoundException
                                           or EntryPointNotFoundException
                                           or PlatformNotSupportedException)
            {
                // The boundary a driver, a missing library or a locked
                // registry key arrives through: this control alone.
                return new ControlOutcome(new WindowsControlResponse(false,
                    $"Windows would not change {control.Label} just now.", null),
                    "unavailable");
            }
            finally
            {
                _cache[control.Id].Invalidate();
            }
        }
        finally
        {
            Monitor.Exit(gate);
        }
    }

    private WindowsControlState Read(WindowsControlDefinition control)
    {
        try
        {
            var reading = control.Id switch
            {
                WindowsControls.Location => Location(),
                WindowsControls.NightLight => NightLight(),
                WindowsControls.Vpn => _vpn.State(),
                WindowsControls.FocusAssist => FocusAssist.State(),
                WindowsControls.Network => new ToggleReading(
                    false, null, "Unavailable", "unavailable"),
                // An action Windows itself ships, with no state to read.
                _ => new ToggleReading(true, null),
            };
            return new WindowsControlState(
                control.Id, reading.Available, reading.Active, reading.Detail);
        }
        catch (Exception)
        {
            return new WindowsControlState(control.Id, false, null, "Unavailable");
        }
    }

    private static ControlOutcome RunAction(WindowsControlDefinition control)
    {
        if (control.SettingsPage is { } page)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = page,
                    UseShellExecute = true,
                });
                return new ControlOutcome(new WindowsControlResponse(
                    true, WindowsControls.RanMessage(control), null));
            }
            catch (Exception ex) when (ex is Win32Exception or IOException
                                           or InvalidOperationException)
            {
                return new ControlOutcome(new WindowsControlResponse(false,
                    "Windows would not open Settings.", null), "launch-failed");
            }
        }

        return control.KeyId is { } key && Native.TrySendChord(control.Modifiers, key)
            ? new ControlOutcome(new WindowsControlResponse(
                true, WindowsControls.RanMessage(control), null))
            : new ControlOutcome(new WindowsControlResponse(false,
                "Windows would not take that shortcut. An administrator "
                + "program in front, or the lock screen, is the usual reason.", null),
                "shortcut-failed");
    }

    // -- location ----------------------------------------------------------

    private const string ConsentStore =
        @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";

    private static ToggleReading Location() => LocationRules.Evaluate(
        Value(Registry.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors",
            "DisableLocation", RegistryValueKind.DWord),
        Value(Registry.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy",
            "LetAppsAccessLocation", RegistryValueKind.DWord),
        Value(Registry.LocalMachine,
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location",
            "Value", RegistryValueKind.String),
        Value(Registry.CurrentUser, ConsentStore, "Value", RegistryValueKind.String),
        Elevation.IsAdmin);

    private static ControlOutcome ToggleLocation()
    {
        // Every gate read again at the tap, never the state's word for it.
        var reading = Location();
        if (!reading.Available || reading.Active is not { } on)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                reading.Detail switch
                {
                    "Policy locked" =>
                        "Location is locked by a policy on this PC, so the panel "
                        + "cannot change it.",
                    "Device off" =>
                        "Location is off for the whole device. That switch is an "
                        + "administrator's, in Windows settings on the PC.",
                    _ => "Windows would not say how location is set, so the tile "
                         + "does not guess.",
                }, reading.Active), reading.Diagnostic);
        }

        try
        {
            // The current account's consent first, opened in a key
            // that must already be there: nothing created, and no
            // machine-wide write where this half cannot finish.
            using var key = Registry.CurrentUser.OpenSubKey(ConsentStore, writable: true);
            if (key is null)
            {
                return new ControlOutcome(new WindowsControlResponse(false,
                    "Windows would not say how location is set, so the tile does "
                    + "not guess.", null), "missing");
            }

            if (reading.Diagnostic == "device-off" && Elevation.IsAdmin)
            {
                // The admin agent's one machine-wide write, fixed
                // whole: the location device consent, Allow, in the
                // key that must already be there, only where Core has
                // just read no policy locking it. A tap off never
                // comes here; it writes the account's consent alone.
                using var device = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location",
                    writable: true);
                if (device is null)
                {
                    return new ControlOutcome(new WindowsControlResponse(false,
                        "Windows would not say how location is set, so the tile does "
                        + "not guess.", null), "missing");
                }

                device.SetValue("Value", LocationRules.ConsentWord(true),
                    RegistryValueKind.String);
            }

            key.SetValue("Value", LocationRules.ConsentWord(!on), RegistryValueKind.String);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or IOException)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                "Windows would not let the agent change location.", Location().Active),
                "access-denied");
        }

        var after = Location();
        return after.Active == !on
            ? new ControlOutcome(new WindowsControlResponse(
                true, on ? "Location off." : "Location on.", !on))
            : new ControlOutcome(new WindowsControlResponse(false,
                "Windows did not show location changed afterwards, so the tile "
                + "does not claim it.", after.Active), "readback-mismatch");
    }

    // -- night light -------------------------------------------------------

    // The Store key, as every tool the shape comes from has it; the
    // older Cache values have different layouts and are never read.
    private const string NightLightState =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\"
        + @"default$windows.data.bluelightreduction.bluelightreductionstate\"
        + "windows.data.bluelightreduction.bluelightreductionstate";

    private static byte[]? NightLightData() =>
        Value(Registry.CurrentUser, NightLightState, "Data", RegistryValueKind.Binary) switch
        {
            byte[] data => data,
            null => null,
            // Something else under that name is an unknown shape, not
            // a missing value.
            _ => [],
        };

    private static ToggleReading NightLight()
    {
        var data = NightLightData();
        return NightLightBlob.Active(data) is { } on
            ? new ToggleReading(true, on)
            : new ToggleReading(false, null, "Unavailable",
                data is null ? "missing" : "unknown-shape");
    }

    private static ControlOutcome ToggleNightLight()
    {
        var transform = NightLightBlob.Toggle(NightLightData());
        if (transform.Data is not { } data || transform.Target is not { } target)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                transform.Diagnostic == "missing"
                    ? "Night light has not been used on this PC yet. Turn it on "
                      + "once in Windows settings, and the tile can switch it "
                      + "after that."
                    : "Windows keeps night light in a shape this agent does not "
                      + "understand on this PC, so it will not touch it.",
                null), transform.Diagnostic);
        }

        try
        {
            // One whole-value write in a key that must already be
            // there: no canned data, no repair, no retry, and the
            // schedule and temperature value untouched.
            using var key = Registry.CurrentUser.OpenSubKey(NightLightState, writable: true);
            if (key is null)
            {
                return new ControlOutcome(new WindowsControlResponse(false,
                    "Night light is not set up on this PC.", null), "missing");
            }

            key.SetValue("Data", data, RegistryValueKind.Binary);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
                                       or System.Security.SecurityException
                                       or IOException)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                "Windows would not let the agent change night light.",
                NightLight().Active), "access-denied");
        }

        var after = NightLight();
        return after.Active == target
            ? new ControlOutcome(new WindowsControlResponse(
                true, target ? "Night light on." : "Night light off.", target))
            : new ControlOutcome(new WindowsControlResponse(false,
                "Windows did not show night light changed afterwards, so the "
                + "tile does not claim it.", after.Active), "readback-mismatch");
    }

    /// <summary>One registry value as Core's rules may see it: the
    /// value where it is there and of the kind it should be, null
    /// where it is missing, and a word of no rule's where Windows
    /// keeps something else under that name — three shapes that must
    /// never be confused. No key is ever created by reading.</summary>
    private static readonly object WrongKind = new();

    private static object? Value(
        RegistryKey hive, string path, string name, RegistryValueKind kind)
    {
        using var key = hive.OpenSubKey(path);
        if (key is null || !key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        return key.GetValueKind(name) == kind
            ? key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
            : WrongKind;
    }
}
