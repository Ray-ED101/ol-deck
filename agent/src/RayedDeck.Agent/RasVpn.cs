using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// A configured Windows VPN as one real toggle, through supported RAS.
///
/// Which connection the tile means is Core's deterministic rule, named
/// on the tile before any tap. Only an entry Windows itself calls a
/// VPN qualifies — dial-up and PPPoE-like entries, and an entry whose
/// properties cannot be read, are excluded rather than guessed at —
/// and a connection that cannot be matched to one is never hung up.
/// Connecting uses the dial parameters Windows saved, whose password
/// member is a handle to the saved password and never the password:
/// it goes from Windows back to Windows unread, with no dialog, no
/// parent window, no EAP user interface and nothing prompted for,
/// stored or logged. An entry that needs interactive credentials, a
/// one-time code, a smart-card PIN or a reachable server it has not
/// got fails honestly instead.
///
/// A synchronous dial may block for a long while, so it runs on its
/// own worker with the tile busy until Windows answers; a phone that
/// gave up waiting has not cancelled anything and cannot start a
/// second dial. Success is only ever a fresh enumeration showing the
/// named connection connected, or gone. A full-tunnel VPN is the
/// person's explicit tap; nothing here promises what it does to the
/// home network's routing, and no server, user name, phonebook or
/// credential ever reaches the wire or the log — the entry's name on
/// the tile is the whole of it.
/// </summary>
internal sealed class RasVpn
{
    private sealed record Reading(
        VpnSelection Selection,
        IReadOnlyList<RasNative.Connection> Connections,
        string? Diagnostic);

    private volatile bool _busy;

    public ToggleReading State()
    {
        if (_busy)
        {
            return new ToggleReading(false, null, "Busy", "busy");
        }

        var reading = Read();
        return new ToggleReading(
            reading.Selection.Available, reading.Selection.Active,
            reading.Selection.Detail, reading.Diagnostic);
    }

    /// <summary>One tap, already serialised by the runner so two can
    /// never dial or hang up at once.</summary>
    public ControlOutcome Toggle()
    {
        _busy = true;
        try
        {
            return Task.Run(ToggleNow).GetAwaiter().GetResult();
        }
        finally
        {
            _busy = false;
        }
    }

    private static ControlOutcome ToggleNow()
    {
        var reading = Read();
        if (reading.Selection.Target is not { } target)
        {
            return new ControlOutcome(new WindowsControlResponse(false,
                reading.Diagnostic is null
                    ? "This PC has no Windows VPN configured. A third-party VPN "
                      + "service is not a Windows connection, so the tile cannot "
                      + "switch it."
                    : "Windows would not read its VPN connections just now.",
                null), reading.Diagnostic ?? "none");
        }

        return reading.Selection.Connection is { } connection
            ? Disconnect(reading, target, connection)
            : Connect(reading, target);
    }

    private static ControlOutcome Connect(Reading reading, VpnEntry target)
    {
        var name = reading.Selection.Detail ?? "VPN";
        var parameters = new RasNative.DialParams
        {
            Size = (uint)Marshal.SizeOf<RasNative.DialParams>(),
            Entry = target.Name,
            PhoneNumber = string.Empty,
            CallbackNumber = string.Empty,
            UserName = string.Empty,
            Password = string.Empty,
            Domain = string.Empty,
        };
        var phonebook = string.IsNullOrEmpty(target.Phonebook) ? null : target.Phonebook;
        // Whether a password was saved proves nothing either way — a
        // certificate entry may have none — so it is not even kept.
        if (RasNative.RasGetEntryDialParamsW(phonebook, ref parameters, out _) != 0)
        {
            return Failed(name, "dial-failed");
        }

        // No extensions: a paused state that would want a person is a
        // plain failure, never input this agent collects.
        var result = RasNative.RasDialW(
            IntPtr.Zero, phonebook, ref parameters, 0, IntPtr.Zero, out var handle);
        if (result != 0)
        {
            if (handle != IntPtr.Zero)
            {
                _ = RasNative.RasHangUpW(handle);
            }

            return Failed(name, "dial-failed");
        }

        var after = Read();
        var connected = VpnSelectionRules.Select([target], Named(after.Connections));
        return connected.Connection is { } current
            && Status(after.Connections[current.Index].Handle) == RasNative.StateConnected
            ? new ControlOutcome(
                new WindowsControlResponse(true, $"{name} connected.", true))
            : new ControlOutcome(new WindowsControlResponse(false,
                $"Windows did not show {name} connected afterwards, so the tile "
                + "does not claim it.", after.Selection.Active), "readback-mismatch");
    }

    private static ControlOutcome Disconnect(
        Reading reading, VpnEntry target, VpnConnection connection)
    {
        var name = reading.Selection.Detail ?? "VPN";
        var handle = reading.Connections[connection.Index].Handle;
        var hungUp = RasNative.RasHangUpW(handle) == 0;
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(5);
        while (true)
        {
            var after = Read();
            var still = VpnSelectionRules.Select([target], Named(after.Connections));
            // An enumeration that failed proves nothing about the
            // connection, so it can never be the success.
            if (after.Diagnostic is null
                && (still.Active != true || Status(handle) == RasNative.StateDisconnected))
            {
                // Another VPN may still be connected, and the tile
                // says the actual state rather than the tap's hope.
                return new ControlOutcome(new WindowsControlResponse(true,
                    after.Selection.Active == true
                        ? $"{name} disconnected. {after.Selection.Detail} is still connected."
                        : $"{name} disconnected.",
                    after.Selection.Active));
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                return new ControlOutcome(new WindowsControlResponse(false,
                    $"Windows still shows {name} connected, so the tile does not "
                    + "claim it disconnected.", after.Selection.Active),
                    hungUp ? "readback-mismatch" : "hangup-failed");
            }

            Thread.Sleep(250);
        }
    }

    private static ControlOutcome Failed(string name, string diagnostic) =>
        new(new WindowsControlResponse(false,
            $"Windows would not connect {name}. It may need credentials or a "
            + "code, or its server may be unreachable; nothing was prompted for.",
            Read().Selection.Active), diagnostic);

    private static uint? Status(IntPtr handle)
    {
        var status = new RasNative.ConnectionStatus
        {
            Size = (uint)Marshal.SizeOf<RasNative.ConnectionStatus>(),
            DeviceType = string.Empty,
            DeviceName = string.Empty,
            PhoneNumber = string.Empty,
        };
        return handle != IntPtr.Zero
            && RasNative.RasGetConnectStatusW(handle, ref status) == 0
            ? status.State
            : null;
    }

    // -- the reading -------------------------------------------------------

    private static Reading Read()
    {
        if (Entries() is not { } named || Connections() is not { } connections)
        {
            return new Reading(
                new VpnSelection(null, null, false, null, "Unavailable"),
                [], "enum-failed");
        }

        var entries = new List<VpnEntry>();
        var unreadable = false;
        foreach (var entry in named)
        {
            if (string.IsNullOrEmpty(entry.Entry))
            {
                continue;
            }

            if (EntryType(entry) is not { } type)
            {
                unreadable = true;
            }
            else if (type == RasNative.EntryTypeVpn)
            {
                entries.Add(new VpnEntry(entry.Entry,
                    (entry.Flags & RasNative.EntryAllUsers) != 0,
                    entry.PhonebookPath ?? string.Empty));
            }
        }

        var selection = VpnSelectionRules.Select(entries, Named(connections));
        // No qualifying VPN beside an entry Windows would not describe
        // is not proof there is none.
        return entries.Count == 0 && unreadable
            ? new Reading(new VpnSelection(null, null, false, null, "Unavailable"),
                connections, "properties-failed")
            : new Reading(selection, connections, null);
    }

    private static IReadOnlyList<VpnConnection> Named(
        IReadOnlyList<RasNative.Connection> connections) =>
        connections.Select((connection, index) =>
            new VpnConnection(index, connection.Entry ?? string.Empty, connection.Phonebook))
            .ToList();

    /// <summary>An entry's type, the one field read of its properties.
    /// RAS is first asked how much room the entry needs — the whole
    /// structure and any alternate list behind it — and handed at
    /// least the structure, sized as the SDK has it.</summary>
    private static uint? EntryType(RasNative.EntryName entry)
    {
        var phonebook = string.IsNullOrEmpty(entry.PhonebookPath)
            ? null
            : entry.PhonebookPath;
        uint size = 0;
        _ = RasNative.RasGetEntryPropertiesW(
            phonebook, entry.Entry, null, ref size, IntPtr.Zero, IntPtr.Zero);
        var structure = Marshal.SizeOf<RasNative.Entry>();
        var needed = Math.Max((long)size, structure);
        if (needed > 256 * 1024)
        {
            return null;
        }

        var buffer = new byte[needed];
        _ = BitConverter.TryWriteBytes(buffer, (uint)structure);
        size = (uint)buffer.Length;
        return RasNative.RasGetEntryPropertiesW(
                phonebook, entry.Entry, buffer, ref size, IntPtr.Zero, IntPtr.Zero) == 0
            ? BitConverter.ToUInt32(
                buffer, (int)Marshal.OffsetOf<RasNative.Entry>(nameof(RasNative.Entry.Type)))
            : null;
    }

    private static RasNative.EntryName[]? Entries()
    {
        var each = Marshal.SizeOf<RasNative.EntryName>();
        var entries = new RasNative.EntryName[16];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            entries[0].Size = (uint)each;
            var size = (uint)(each * entries.Length);
            var result = RasNative.RasEnumEntriesW(
                null, null, entries, ref size, out var count);
            if (result == 0)
            {
                return entries[..(int)Math.Min(count, (uint)entries.Length)];
            }

            if (result != RasNative.BufferTooSmall || size > each * 512)
            {
                return null;
            }

            entries = new RasNative.EntryName[(size + each - 1) / each];
        }

        return null;
    }

    private static RasNative.Connection[]? Connections()
    {
        var each = Marshal.SizeOf<RasNative.Connection>();
        var connections = new RasNative.Connection[8];
        for (var attempt = 0; attempt < 3; attempt++)
        {
            connections[0].Size = (uint)each;
            var size = (uint)(each * connections.Length);
            var result = RasNative.RasEnumConnectionsW(connections, ref size, out var count);
            if (result == 0)
            {
                return connections[..(int)Math.Min(count, (uint)connections.Length)];
            }

            if (result != RasNative.BufferTooSmall || size > each * 128)
            {
                return null;
            }

            connections = new RasNative.Connection[(size + each - 1) / each];
        }

        return null;
    }
}
