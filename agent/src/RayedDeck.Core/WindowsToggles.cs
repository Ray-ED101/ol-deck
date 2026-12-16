namespace RayedDeck.Core;

/// <summary>One toggle as Windows answered for it: whether a tap may
/// move it, its real on or off where that can be read, a short honest
/// label for the tile, and a fixed diagnostic word for the log when
/// something refused. The diagnostic names a category only — never a
/// registry path, a value's contents, a phonebook, a server or a
/// credential.</summary>
public sealed record ToggleReading(
    bool Available, bool? Active, string? Detail = null, string? Diagnostic = null);

/// <summary>
/// The location switch's gates, pure so every combination is tested
/// without a registry.
///
/// Windows keeps three decisions here, and only the last is the
/// signed-in person's to move from a desk panel: a policy may lock
/// location off or force the apps' answer, the device-wide switch is
/// an administrator's, and the current account's consent is the
/// panel button. The agent reads all three, writes only the account's
/// exact "Allow" or "Deny" when policy and device both allow it, and
/// reads it back. It creates no key, writes nothing machine-wide,
/// touches no service and broadcasts no invented refresh message:
/// registry readback proves the consent value, and nothing here
/// claims every shell surface repainted in the same instant, which
/// reports disagree about between Windows builds.
///
/// The values arrive as the registry handed them over, so a missing
/// value, a value of the wrong type and a word nobody recognises are
/// three shapes of "cannot say", never a guessed off.
/// </summary>
public static class LocationRules
{
    private enum Consent
    {
        Missing,
        Allow,
        Deny,
        Unknown,
    }

    private static Consent Read(object? value) => value switch
    {
        null => Consent.Missing,
        "Allow" => Consent.Allow,
        "Deny" => Consent.Deny,
        _ => Consent.Unknown,
    };

    /// <param name="disableLocation">The policy DWORD that turns
    /// location off outright when it is 1, or null where no policy
    /// sets it.</param>
    /// <param name="letAppsAccess">The app-privacy policy: 0 leaves
    /// the user in control, 1 forces allow, 2 forces deny.</param>
    /// <param name="device">The device-wide consent, read only.</param>
    /// <param name="user">The current account's consent, the one
    /// value a tap may write.</param>
    public static ToggleReading Evaluate(
        object? disableLocation, object? letAppsAccess, object? device, object? user,
        bool admin = false)
    {
        if ((disableLocation is not null and not int)
            || (letAppsAccess is not null and not int)
            || letAppsAccess is int and not (0 or 1 or 2))
        {
            return new ToggleReading(false, null, "Unavailable", "unknown-policy");
        }

        var deviceConsent = Read(device);
        if (disableLocation is 1 || letAppsAccess is 1 or 2)
        {
            // Locked is locked. The state beside it is only what the
            // lock itself proves: off outright, forced deny off, and
            // forced allow only as on as the device switch is.
            return new ToggleReading(false,
                disableLocation is 1 || letAppsAccess is 2
                    ? false
                    : deviceConsent switch
                    {
                        Consent.Allow => true,
                        Consent.Deny => false,
                        _ => null,
                    },
                "Policy locked", "policy-locked");
        }

        return deviceConsent switch
        {
            // The device switch is an administrator's: the admin
            // agent may turn it on where no policy above locked it,
            // and the non-admin one says whose switch it is. A tap
            // off still writes only the account's consent in either
            // mode, never the machine's.
            Consent.Deny => new ToggleReading(admin, false, "Device off", "device-off"),
            Consent.Allow => Read(user) switch
            {
                Consent.Allow => new ToggleReading(true, true),
                Consent.Deny => new ToggleReading(true, false),
                Consent.Missing => new ToggleReading(false, null, "Unavailable", "missing"),
                _ => new ToggleReading(false, null, "Unavailable", "unknown-user-state"),
            },
            _ => new ToggleReading(false, null, "Unavailable", "unknown-device-state"),
        };
    }

    /// <summary>The exact consent word a tap writes for a state, the
    /// registry's own spelling and no other.</summary>
    public static string ConsentWord(bool on) => on ? "Allow" : "Deny";
}

/// <summary>How a night light transform ended: the whole new value to
/// write once, the state it means, or the fixed word for why nothing
/// may be written.</summary>
public sealed record NightLightTransform(byte[]? Data, bool? Target, string? Diagnostic);

/// <summary>
/// Night light's own state value, behind an exact-shape gate.
///
/// Microsoft documents no API for this switch. What independent
/// open-source tools converge on is a per-user CloudStore state blob
/// in exactly two known shapes — 41 bytes off, 43 on, a two-byte field
/// inserted or removed between them, and a change counter nudged so
/// the shell notices — and counter-reports of corrupted data and
/// stuck tints are exactly what writing anything else earns. So this
/// understands those two shapes and nothing beside them: a missing
/// value, another length, another marker, an older cache blob or a
/// counter with nowhere to go is unavailable, with no key created, no
/// canned blob, no repair and no retry. Every byte the transform does
/// not have to move is preserved, the schedule and temperature value
/// is a different one and is never touched, and a manual tap lasts
/// only until the next scheduled transition, as Windows' own does.
///
/// Registry readback proves the state value; it does not prove the
/// display pipeline repainted, especially with HDR or per-device
/// state, and nothing here claims more.
/// </summary>
public static class NightLightBlob
{
    /// <summary>The known state's on or off, or null for a missing
    /// value and every shape that is not one of the two known.</summary>
    public static bool? Active(byte[]? data) => data switch
    {
        { Length: 41 } when data[18] == 0x13 && data[22] == 0x00 => false,
        { Length: 43 } when data[18] == 0x15 && data[22] == 0x00
            && data[23] == 0x10 && data[24] == 0x00 => true,
        _ => null,
    };

    /// <summary>One known shape turned into the other, whole, ready
    /// for a single write — or a refusal that writes nothing.</summary>
    public static NightLightTransform Toggle(byte[]? data)
    {
        if (data is null)
        {
            return new NightLightTransform(null, null, "missing");
        }

        if (Active(data) is not { } on)
        {
            return new NightLightTransform(null, null, "unknown-shape");
        }

        byte[] next;
        if (on)
        {
            next = new byte[41];
            Array.Copy(data, 0, next, 0, 22);
            Array.Copy(data, 25, next, 23, 18);
            next[18] = 0x13;
        }
        else
        {
            next = new byte[43];
            Array.Copy(data, 0, next, 0, 22);
            Array.Copy(data, 23, next, 25, 18);
            next[18] = 0x15;
            next[23] = 0x10;
            next[24] = 0x00;
        }

        // Byte 22 is the known shapes' own zero in both directions;
        // the fresh array already holds it. The change counter is the
        // first of bytes 10 to 14 with room to move, exactly as the
        // tools this shape comes from nudge it; all five full is a
        // refusal rather than invented carry semantics.
        for (var i = 10; i <= 14; i++)
        {
            if (next[i] != 0xFF)
            {
                next[i]++;
                return new NightLightTransform(next, !on, null);
            }
        }

        return new NightLightTransform(null, null, "counter-exhausted");
    }
}

/// <summary>
/// Focus assist's profiles, in the tile's terms.
///
/// The effective profile speaks, because an automatic rule can make
/// the PC quiet while the person's own selection is not. All three
/// modes are named — Off, Priority only, Alarms only — because a
/// tile should say how quiet the PC is, not merely that it is lit.
/// A tap cycles them in Windows' own order, Off to Priority only to
/// Alarms only and back to Off (v0.7.8; the boolean tile before it
/// could show Alarms only but never ask for it). The tap that lands
/// on Off selects Unrestricted and clears the current automatic
/// moment once if one is still holding the PC quiet, since the
/// person just said off; the rule itself is never deleted or
/// disabled, and no other tap touches a moment at all. Success is
/// only the effective profile read back as the mode asked for, and
/// an unknown profile is unavailable rather than a guess.
/// </summary>
public static class FocusAssistRules
{
    public const string Unrestricted = "Microsoft.QuietHoursProfile.Unrestricted";
    public const string PriorityOnly = "Microsoft.QuietHoursProfile.PriorityOnly";
    public const string AlarmsOnly = "Microsoft.QuietHoursProfile.AlarmsOnly";

    public static ToggleReading Evaluate(string? activeProfile) => activeProfile switch
    {
        Unrestricted => new ToggleReading(true, false, "Off"),
        PriorityOnly => new ToggleReading(true, true, "Priority only"),
        AlarmsOnly => new ToggleReading(true, true, "Alarms only"),
        _ => new ToggleReading(false, null, "Unavailable", "unknown-profile"),
    };

    /// <summary>Whether a profile holds the PC quiet. An unknown or
    /// absent profile does not, for the one question this answers:
    /// whether an automatic moment is still restricting the PC after
    /// the person's own selection went unrestricted.</summary>
    public static bool IsRestricted(string? profile) =>
        profile is PriorityOnly or AlarmsOnly;

    /// <summary>The profile one tap asks for from the effective one:
    /// the next mode in the cycle, or null where the current mode is
    /// not one this understands and no tap may guess.</summary>
    public static string? NextProfile(string? activeProfile) => activeProfile switch
    {
        Unrestricted => PriorityOnly,
        PriorityOnly => AlarmsOnly,
        AlarmsOnly => Unrestricted,
        _ => null,
    };

    /// <summary>A known mode's words, for the message a landed tap
    /// answers with.</summary>
    public static string? ModeName(string? profile) => profile switch
    {
        Unrestricted => "off",
        PriorityOnly => "priority only",
        AlarmsOnly => "alarms only",
        _ => null,
    };
}

/// <summary>One configured Windows VPN as the selection may see it:
/// its entry name, whether it is the whole PC's rather than this
/// account's, and the phonebook RAS named for it. The phonebook is an
/// agent-side identity only — it never reaches the wire, a log or a
/// message — and there is deliberately no server, user name or
/// credential anywhere in this shape.</summary>
public sealed record VpnEntry(string Name, bool AllUsers, string Phonebook);

/// <summary>One active RAS connection, by its place in the agent's
/// own enumeration (where its handle stays), its entry name and the
/// phonebook RAS named, where it named one.</summary>
public sealed record VpnConnection(int Index, string Name, string? Phonebook);

/// <summary>Which VPN the tile means: the target a tap would move,
/// the active connection where the target is connected, the real on
/// or off, and the name the tile shows before any tap, so a person
/// always knows which connection they are about to change.</summary>
public sealed record VpnSelection(
    VpnEntry? Target, VpnConnection? Connection, bool Available, bool? Active,
    string? Detail);

/// <summary>
/// Which of a PC's Windows VPNs one tile means, deterministically.
///
/// Only RAS entries Windows itself calls VPNs ever arrive here; a
/// third-party service that is not a Windows connection is not one,
/// so none at all is "No Windows VPN", not a claim about VPN software.
/// Entries order as this account's before the whole PC's, then by
/// name, with the phonebook only as a last internal tie-breaker. A
/// connected VPN is the tile's target and a tap disconnects that named
/// connection alone; none connected, the first entry in that order is
/// the target and the tile names it before the tap. That alphabetical
/// choice is a product rule, said plainly, not a Windows default
/// dressed up as one.
///
/// A connection is matched to an entry by name and phonebook together
/// where RAS gave both; a connection with no phonebook matches a name
/// only where exactly one entry carries it. Anything ambiguous, and
/// any connection that is not a qualifying VPN, is ignored rather
/// than guessed at or hung up.
/// </summary>
public static class VpnSelectionRules
{
    public static VpnSelection Select(
        IReadOnlyList<VpnEntry> entries, IReadOnlyList<VpnConnection> connections)
    {
        var ordered = entries
            .OrderBy(entry => entry.AllUsers)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .ThenBy(entry => entry.Phonebook, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (ordered.Count == 0)
        {
            return new VpnSelection(null, null, false, null, "No Windows VPN");
        }

        var connected = new Dictionary<VpnEntry, VpnConnection>();
        foreach (var connection in connections.OrderBy(c => c.Index))
        {
            if (Match(ordered, connection) is { } entry)
            {
                connected.TryAdd(entry, connection);
            }
        }

        var target = ordered.FirstOrDefault(connected.ContainsKey) ?? ordered[0];
        var active = connected.TryGetValue(target, out var current);
        // "(this PC)" only where it tells a whole-PC entry apart from
        // this account's entry of the same name; a name nobody else
        // carries needs no qualification.
        var duplicate = target.AllUsers && ordered.Any(entry =>
            !entry.AllUsers
            && string.Equals(entry.Name, target.Name, StringComparison.OrdinalIgnoreCase));
        var name = Validation.CleanDisplayName(target.Name, 64) ?? "VPN";
        return new VpnSelection(target, active ? current : null, true, active,
            duplicate ? $"{name} (this PC)" : name);
    }

    private static VpnEntry? Match(IReadOnlyList<VpnEntry> entries, VpnConnection connection)
    {
        var named = entries.Where(entry =>
            string.Equals(entry.Name, connection.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (string.IsNullOrEmpty(connection.Phonebook))
        {
            return named.Count == 1 ? named[0] : null;
        }

        var exact = named.Where(entry => string.Equals(
            entry.Phonebook, connection.Phonebook, StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count == 1 ? exact[0] : null;
    }
}
