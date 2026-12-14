using System.Security.Cryptography;
using System.Text;

namespace RayedDeck.Core;

/// <summary>
/// What one Windows media session said about itself, without the Windows
/// object: which app it belongs to, the track it names, and whether it is
/// playing. Title and artist arrive trimmed, with blank already turned
/// into null by the caller.
/// </summary>
public sealed record MediaSessionReading(
    string SourceAppUserModelId, string? Title, string? Artist, bool IsPlaying)
{
    /// <summary>Whether there is a track here worth showing or switching
    /// to. A session that names neither a title nor an artist is left out
    /// of the panel's list entirely, rather than shown with invented
    /// text; it still counts as a session existing, which is what stops
    /// the controls falling back to a global media key.</summary>
    public bool HasUsableTrack =>
        !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Artist);
}

/// <summary>A media session reading with the opaque id the agent issued
/// for it. The id is the only part of a session's identity the phone ever
/// sees or sends back.</summary>
public sealed record MediaSessionEntry(string Id, MediaSessionReading Reading);

/// <summary>The two ways the shown media session can be chosen, spelled
/// as they go over the wire.</summary>
public static class MediaSessionMode
{
    public const string Auto = "auto";
    public const string Pinned = "pinned";
}

/// <summary>Which session is shown, and why: one of
/// <see cref="MediaSessionMode"/>, and the session's id, or null when
/// there is no usable session to show.</summary>
public sealed record MediaSessionSelection(string Mode, string? SelectedId);

/// <summary>
/// The opaque ids media sessions are known by on the wire.
///
/// Windows gives a media session no identity of its own: only the app it
/// belongs to (<c>SourceAppUserModelId</c>) and its place in the
/// enumeration, and an app with several tabs or windows playing has
/// several sessions under one app id. So a session's identity here is
/// its app id plus its occurrence among that app's sessions — the first
/// Chrome session, the second — counted over every session Windows
/// enumerated, including ones too blank to show, so a session gaining or
/// losing its title never renumbers the ones beside it. The track is
/// deliberately no part of it: a song changing must not break a pin.
///
/// What the phone receives is a salted hash of that identity, never the
/// app id itself, so the protocol carries no app ids, paths or anything
/// else a phone could aim a control at beyond a session the agent just
/// offered it. The salt is random per process; a restart returns the
/// selection to automatic anyway, so ids have no life worth keeping
/// across one.
///
/// The limits are the ones Windows leaves. Enumeration order is assumed
/// stable between readings, as it is in practice, but if one of two
/// sessions from the same app closes, the survivor takes the earlier
/// ordinal and so the earlier id: a pin on the closed one can land on
/// its sibling, and a pin on the survivor looks like it disappeared and
/// returns to automatic. Nothing in the API can tell those sessions
/// apart, so this is documented rather than papered over with the track
/// title, which would break on every song change instead.
/// </summary>
public sealed class MediaSessionIds
{
    /// <summary>How many hex characters an id has: 128 bits of the hash,
    /// far more than telling a handful of sessions apart needs.</summary>
    public const int IdLength = 32;

    private readonly byte[] _salt;

    public MediaSessionIds()
        : this(RandomNumberGenerator.GetBytes(32))
    {
    }

    /// <summary>The salt is a parameter so tests can ask for the same ids
    /// twice; the agent uses the random one above.</summary>
    public MediaSessionIds(byte[] salt)
    {
        ArgumentNullException.ThrowIfNull(salt);
        if (salt.Length == 0)
        {
            throw new ArgumentException("The salt must not be empty.", nameof(salt));
        }

        _salt = [.. salt];
    }

    /// <summary>One id per enumerated session, in enumeration order,
    /// from the app ids alone. Every session is counted, shown or not,
    /// for the reason given above; the caller drops the blank ones
    /// afterwards, ids and all.</summary>
    public IReadOnlyList<string> Assign(IReadOnlyList<string> sourceAppUserModelIds)
    {
        var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
        var ids = new List<string>(sourceAppUserModelIds.Count);
        foreach (var source in sourceAppUserModelIds)
        {
            var ordinal = occurrences.GetValueOrDefault(source);
            occurrences[source] = ordinal + 1;
            // Unit separators between the parts, so no app id can spell
            // its way into another app's identity, and the ordinal in
            // invariant digits whatever the PC's locale.
            var identity = Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"\u001f{source}\u001f{ordinal}"));
            var hash = SHA256.HashData([.. _salt, .. identity]);
            ids.Add(Convert.ToHexStringLower(hash.AsSpan(0, IdLength / 2)));
        }

        return ids;
    }

    /// <summary>A session id is exactly <see cref="IdLength"/> lowercase
    /// hex characters, the shape <see cref="Assign"/> produces. Anything
    /// else was never issued here, including an uppercase spelling of a
    /// real id.</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: IdLength } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}

/// <summary>
/// Which enumerated session, if any, is the one Windows calls current.
///
/// The API hands the current session over as a separate object with no
/// identity to compare, so it has to be recognised by what it says: the
/// same app naming the same title and artist. Playback only breaks a
/// tie between sessions that agree on all of that — two tabs on the same
/// video, one of them playing — because a pause landing between the two
/// readings should not lose a session that is otherwise unmistakable.
/// If the tie survives, or nothing matches (the track changed mid-read,
/// the current session is one of the blank ones left out of the list),
/// the answer is that the current session is unknown rather than a
/// guess: automatic selection has honest fallbacks for that poll.
/// </summary>
public static class MediaSessionMatcher
{
    /// <summary>The id of the session <paramref name="current"/> is, or
    /// null when it cannot be told apart with confidence.</summary>
    public static string? MatchCurrent(
        IReadOnlyList<MediaSessionEntry> sessions, MediaSessionReading? current)
    {
        if (current is null || !current.HasUsableTrack)
        {
            return null;
        }

        var sameTrack = sessions.Where(session =>
            session.Reading.SourceAppUserModelId == current.SourceAppUserModelId
            && session.Reading.Title == current.Title
            && session.Reading.Artist == current.Artist).ToList();
        if (sameTrack.Count <= 1)
        {
            return sameTrack.FirstOrDefault()?.Id;
        }

        var samePlayback = sameTrack
            .Where(session => session.Reading.IsPlaying == current.IsPlaying).ToList();
        return samePlayback.Count == 1 ? samePlayback[0].Id : null;
    }
}

/// <summary>
/// Which media session the panel shows, kept as a pure state machine
/// here so its rules can be tested without the Windows media API.
///
/// Windows' own current session is what caused the bug this replaces:
/// with several things playing it shows the latest, and pausing that
/// one hands the card back to the first, with no way to say which one
/// you meant. So there are two modes. Automatic, the default, prefers
/// Windows' current session while it is playing, then any playing
/// session in enumeration order — but when nothing is playing it stays
/// on the session last shown for as long as that session exists, so
/// pausing the thing you were watching never swaps the card to
/// something else. Only when the last shown session is gone does it
/// fall back to Windows' current, then the first session. Pinned is
/// the phone saying "this one": it stays, playing or paused, whatever
/// else starts, until the session disappears or the phone asks for
/// automatic again.
///
/// One selection for the whole agent, in memory only. There is one PC
/// and one panel in this design, and the media and artwork caches are
/// already shared the same way; a second phone sees and steers the same
/// card rather than the agent keeping a now-playing per device. A
/// restart is automatic again, which is also why the session ids need
/// no life across one.
///
/// Thread-safe: polls, controls and the selection endpoint may all
/// arrive at once, and every operation here is a short locked step.
/// Serialising the Windows readings themselves stays with the caller.
/// </summary>
public sealed class MediaSessionSelector
{
    private readonly object _gate = new();
    private string? _pinnedId;
    private string? _lastShownId;

    /// <summary>
    /// The session to show from this reading, given the usable sessions
    /// in enumeration order and the id of Windows' current session when
    /// it could be recognised. This is also where the state moves: a
    /// pinned session that has disappeared returns the selection to
    /// automatic, and whatever is shown becomes the last shown.
    /// </summary>
    public MediaSessionSelection Select(
        IReadOnlyList<MediaSessionEntry> sessions, string? currentId)
    {
        lock (_gate)
        {
            if (_pinnedId is not null)
            {
                if (sessions.Any(session => session.Id == _pinnedId))
                {
                    _lastShownId = _pinnedId;
                    return new MediaSessionSelection(MediaSessionMode.Pinned, _pinnedId);
                }

                // The pinned session closed. Automatic takes over from
                // this same reading, and the last shown is replaced by
                // whatever it chooses below rather than left pointing
                // at a session that no longer exists.
                _pinnedId = null;
            }

            if (sessions.Count == 0)
            {
                // Nothing to stay on. Forgetting the last shown too, so
                // an app reopened later under the same id is a new
                // session to choose on its merits, not a resurrection.
                _lastShownId = null;
                return new MediaSessionSelection(MediaSessionMode.Auto, null);
            }

            var current = sessions.FirstOrDefault(session => session.Id == currentId);
            var chosen =
                // Windows' current, while it is actually playing, is
                // the thing most recently started: the latest, as
                // before, for as long as it plays.
                (current?.Reading.IsPlaying == true ? current : null)
                // Then anything playing, first in enumeration order, so
                // the choice is never left to chance.
                ?? sessions.FirstOrDefault(session => session.Reading.IsPlaying)
                // Nothing playing: stay where the panel was. This is
                // the line that stops a pause swapping the card.
                ?? sessions.FirstOrDefault(session => session.Id == _lastShownId)
                ?? current
                ?? sessions[0];
            _lastShownId = chosen.Id;
            return new MediaSessionSelection(MediaSessionMode.Auto, chosen.Id);
        }
    }

    /// <summary>
    /// Pins a session from a fresh reading. An id that reading does not
    /// hold — stale, closed, or never issued — is refused and changes
    /// nothing, pin included. The pinned session is also the last
    /// shown, so asking for automatic later, with nothing playing,
    /// stays on it instead of jumping away.
    /// </summary>
    public bool TryPin(string id, IReadOnlyList<MediaSessionEntry> sessions)
    {
        lock (_gate)
        {
            if (!sessions.Any(session => session.Id == id))
            {
                return false;
            }

            _pinnedId = id;
            _lastShownId = id;
            return true;
        }
    }

    /// <summary>Back to automatic. The last shown is kept, so automatic
    /// starts from the card as it stands.</summary>
    public void UseAuto()
    {
        lock (_gate)
        {
            _pinnedId = null;
        }
    }
}
