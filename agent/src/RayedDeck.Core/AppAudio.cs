namespace RayedDeck.Core;

/// <summary>
/// The per-app mixer, as pure logic: which opaque id a session wears,
/// what it is called, and what order the rows stand in. The Windows half
/// (Core Audio) only hands sessions in, so the identity rules are unit
/// tested without a sound card.
///
/// A session is never named to the phone by anything Windows calls it.
/// The agent issues a random id per session instance and holds the only
/// map back, exactly as a PC app tile names an id and never a path: a
/// paired phone can move the sessions the state just offered it, and
/// can name no process, program or device of its own choosing.
/// </summary>
public sealed record AppAudioSessionKey(
    string DeviceId,
    string InstanceId,
    uint ProcessId,
    long? ProcessStartTicks,
    bool SystemSounds);

/// <summary>
/// The ids of the sessions currently held, one per session instance.
///
/// The key is the device and Windows' own session instance identifier,
/// with the process and its start time beside them, so an id cannot
/// drift onto another session: a closed app's session is pruned at the
/// next successful reading, a new session — even one reusing the
/// process id, even on the same device — is a different key with a
/// fresh random id, and a device change is different keys again. A
/// reading that fails prunes nothing, because a transient COM error is
/// not every app closing; the volume endpoint re-reads the device
/// before it acts either way, so a stale id is a 404 and never a guess.
/// </summary>
public sealed class AppAudioSessionRegistry
{
    private readonly Func<string> _newId;
    private readonly Dictionary<AppAudioSessionKey, string> _ids = [];

    public AppAudioSessionRegistry(Func<string>? newId = null) =>
        _newId = newId ?? CustomAppRules.NewId;

    public int Count => _ids.Count;

    /// <summary>The id of every session in one successful reading: the
    /// id it already wore, or a fresh random one. Sessions the reading
    /// does not hold are forgotten here, so the map is only ever the
    /// device as it last read, however long the agent runs.</summary>
    public IReadOnlyDictionary<AppAudioSessionKey, string> Reconcile(
        IReadOnlyCollection<AppAudioSessionKey> present)
    {
        var held = present.Distinct().ToHashSet();
        foreach (var key in _ids.Keys.Where(k => !held.Contains(k)).ToList())
        {
            _ids.Remove(key);
        }

        foreach (var key in held)
        {
            if (_ids.ContainsKey(key))
            {
                continue;
            }

            string id;
            do
            {
                id = _newId();
            }
            while (!CustomAppRules.IsValidId(id) || _ids.ContainsValue(id));

            _ids[key] = id;
        }

        return new Dictionary<AppAudioSessionKey, string>(_ids);
    }
}

/// <summary>What a session row is called.</summary>
public static class AppAudioNames
{
    public const string SystemSounds = "System sounds";

    /// <summary>The label for a session nothing readable names. It claims
    /// nothing beyond what is true, and the row still works.</summary>
    public const string Fallback = "App";

    // Long enough for any real program, with room for the "(2)" a
    // duplicate wears.
    private const int MaxLength = 60;

    /// <summary>
    /// A session's name: system sounds said plainly, then the display
    /// name the app gave Windows when it is one a person would read,
    /// then the process named as the media switcher names it (Chrome,
    /// Edge, Spotify), then <see cref="Fallback"/>.
    ///
    /// A display name is the app's own string, so it is cleaned like
    /// every name another program supplied — and refused whole when it
    /// is not a name at all: the resource references Windows itself
    /// stores ("@%SystemRoot%\System32\AudioSrv.Dll,-202"), a path, an
    /// executable, a URL. Showing one of those would be leaking a path
    /// onto the panel and calling it a label.
    /// </summary>
    public static string Display(bool systemSounds, string? displayName, string? processName)
    {
        if (systemSounds)
        {
            return SystemSounds;
        }

        if (Usable(displayName) is { } usable)
        {
            return usable;
        }

        var process = MediaAppName.Display(processName);
        return process == MediaAppName.Fallback ? Fallback : process;
    }

    private static string? Usable(string? raw)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text)
            || text.StartsWith('@')
            || text.Contains('\\') || text.Contains('/')
            || text.Contains("://", StringComparison.Ordinal)
            || text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || text.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var cleaned = Validation.CleanDisplayName(text, MaxLength);
        return cleaned is not null && cleaned.Any(char.IsLetterOrDigit) ? cleaned : null;
    }
}

/// <summary>One session as the Windows half read it, before duplicates
/// are told apart and the rows are ordered.</summary>
public sealed record AppAudioSessionReading(
    string Id, string Name, int Level, bool Muted, bool Active);

public static class AppAudioRules
{
    /// <summary>Enough sessions for any desk, and a bound a misbehaving
    /// device cannot grow the state past.</summary>
    public const int MaxSessions = 128;

    /// <summary>
    /// The rows the phone sees: one per session, never grouped, because
    /// a slider that moved two sessions while naming one app would be
    /// lying about both. Sessions sharing a name are told apart with a
    /// number, assigned by id so a row keeps its number while it lives
    /// whatever the other session does, and active sessions stand first
    /// — the sound a person is reaching for — then the name, then the
    /// id, so the order is fully decided and never the order Windows
    /// happened to enumerate in.
    /// </summary>
    public static IReadOnlyList<AppAudioSessionState> Order(
        IReadOnlyList<AppAudioSessionReading> sessions)
    {
        var named = new List<AppAudioSessionState>();
        foreach (var group in sessions.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
        {
            var rows = group.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                named.Add(new AppAudioSessionState(
                    row.Id,
                    i == 0 ? row.Name : $"{row.Name} ({i + 1})",
                    Math.Clamp(row.Level, 0, 100),
                    row.Muted,
                    row.Active));
            }
        }

        return named
            .OrderByDescending(s => s.Active)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();
    }
}
