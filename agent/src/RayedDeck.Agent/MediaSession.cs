using RayedDeck.Core;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace RayedDeck.Agent;

/// <summary>The media half of one state poll: the selected session in the
/// shape the state has always carried, and the list it was selected
/// from. One reading produces both, so they can never disagree.</summary>
internal sealed record MediaReading(MediaState Media, MediaSessionsState? Sessions);

/// <summary>
/// Now playing from the Windows system media sessions (the same source as
/// the volume flyout), every one of them, and the controls the phone may
/// aim at the selected one.
///
/// Windows' own current session used to be the whole story, and it is
/// what the user ran into: several things playing, the latest on the
/// card, and pausing it handed the card back to the first, with no way
/// to say which one was meant. So every session is enumerated, the ones
/// naming a track are listed for the phone under opaque ids, and which
/// one is shown is Core's tested selection — automatic, staying put
/// when nothing plays, or pinned by the phone (see
/// <see cref="MediaSessionSelector"/>). Play/pause, next, previous,
/// seek, timeline and artwork all belong to that selected session and
/// are asked of it directly. A global media key is pressed only when
/// there is no session at all, or the API itself is unavailable: with a
/// session there, a global key would land on whichever app Windows
/// fancies, so a control the selected app disables, refuses or never
/// answers is an honest refusal instead.
///
/// Caching is only a quarter of a second — long enough to fold a burst
/// of polls into one reading, never long enough to answer an ordinary
/// poll with the past — and a media action or a change of selection
/// drops it and keeps the next second of readings uncached while the
/// playing app catches up (see <see cref="MediaCache{T}"/> in Core).
/// The timeline is re-worked from its reading on every poll, so even a
/// cached track never serves a position that stopped moving when it was
/// cached. If the API is unavailable the state says so; titles, artwork
/// and positions are never invented.
///
/// The thumbnail stream is only read when the selected track changes, or
/// every half minute while it stays the same — some apps attach artwork
/// a little after the title, and a same-title track can in principle
/// carry a different picture. The state carries just the artwork's id;
/// the bytes stay cached here for the artwork endpoint.
/// </summary>
internal sealed class MediaSession
{
    private static readonly TimeSpan ArtworkRecheck = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ThumbnailTimeout = TimeSpan.FromSeconds(2);

    // The app on the other end of a session answers these calls, so a
    // slow or stuck one may cost its own row, its control or its seek,
    // never the whole poll.
    private static readonly TimeSpan SessionCallTimeout = TimeSpan.FromSeconds(2);

    /// <summary>What the playing app said about its timeline, as it said
    /// it. Kept raw so Core can carry a playing position forward to
    /// whatever moment the phone asks.</summary>
    private sealed record TimelineReading(
        TimeSpan Start, TimeSpan End, TimeSpan Position,
        DateTimeOffset LastUpdated, bool IsPlaying, bool PositionEnabled);

    /// <summary>A state, the sessions it was selected from and the
    /// timeline reading that belongs to it, replaced together so a poll
    /// can never pair one track's title with another track's position,
    /// or a selection with a list it was not made from.</summary>
    private sealed record Snapshot(
        MediaState State, MediaSessionsState? Sessions, TimelineReading? Timeline);

    /// <summary>One session's own answers: its track, its playback, and
    /// the plain reading Core reasons about.</summary>
    private sealed record SessionDetails(
        GlobalSystemMediaTransportControlsSessionMediaProperties Properties,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo Playback,
        MediaSessionReading Reading);

    /// <summary>A usable session as this reading holds it: the Windows
    /// object a control is asked of, its opaque entry, and its
    /// details.</summary>
    private sealed record ListedSession(
        GlobalSystemMediaTransportControlsSession Session,
        MediaSessionEntry Entry,
        SessionDetails Details);

    /// <summary>One enumeration of the PC's media sessions. Enumerated
    /// counts every session Windows had, including blank or unreadable
    /// ones left out of Sessions, because that count — not the list —
    /// is what decides whether a global media key may be pressed.
    /// CurrentId is Windows' current session recognised among the
    /// listed ones, or null when it could not be told apart.</summary>
    private sealed record SessionsReading(
        bool Available, int Enumerated,
        IReadOnlyList<ListedSession> Sessions, string? CurrentId);

    // The gate serialises the readings themselves, the controls aimed by
    // them, and the artwork fields only they touch; the cache, the ids
    // and the selector each have their own rules, so nothing here waits
    // on more than the one reading ahead of it.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly MediaCache<Snapshot> _cache = new();
    private readonly MediaSessionIds _ids = new();
    private readonly MediaSessionSelector _selector = new();

    // Windows' session manager, asked for once and held: RequestAsync
    // is a broker round trip, and a poll a second was paying it to be
    // handed the same manager. The sessions themselves are enumerated
    // fresh every reading, exactly as before; a manager that stops
    // answering is dropped and the next reading asks again.
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private volatile Artwork? _artwork;
    private string? _artworkIdentity;
    private DateTimeOffset _artworkCheckedAt;

    /// <summary>The artwork the latest state named, if any. Replaced whole
    /// on a track change, so the endpoint thread always sees one consistent
    /// picture or none.</summary>
    public Artwork? CurrentArtwork => _artwork;

    public async Task<MediaReading> GetAsync()
    {
        if (_cache.TryGet(DateTimeOffset.UtcNow) is { } fresh)
        {
            return Render(fresh);
        }

        await _gate.WaitAsync();
        try
        {
            if (_cache.TryGet(DateTimeOffset.UtcNow) is { } cached)
            {
                return Render(cached);
            }

            // Generation and start time are taken before the reading, so
            // an action during it refuses the result, a reading begun
            // just after one is not stored, and a slow reading's lifetime
            // runs from when it began. Either way this poll is answered
            // with what was just read.
            var generation = _cache.CurrentGeneration;
            var readAt = DateTimeOffset.UtcNow;
            var snapshot = await ReadAsync();
            _cache.Store(snapshot, readAt, generation);
            return Render(snapshot);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A control, a seek or a change of selection succeeded, so
    /// the cached snapshot describes the moment before it: dropped, with
    /// the next second of readings served uncached while the playing app
    /// catches up. The artwork is not touched — it is keyed by session
    /// and track identity, so pausing never re-reads a thumbnail and a
    /// change is noticed by the next reading itself.</summary>
    private void InvalidateAfterAction() => _cache.InvalidateAfterAction(DateTimeOffset.UtcNow);

    /// <summary>The state with its timeline worked out for this moment.
    /// No reading, or one Core will not believe, is nulls and no seek.</summary>
    private static MediaReading Render(Snapshot snapshot)
    {
        if (snapshot.Timeline is not { } timeline ||
            Evaluate(timeline, DateTimeOffset.UtcNow) is not { } evaluated)
        {
            return new MediaReading(
                snapshot.State with { PositionMs = null, DurationMs = null, CanSeek = false },
                snapshot.Sessions);
        }

        return new MediaReading(
            snapshot.State with
            {
                PositionMs = evaluated.PositionMs,
                DurationMs = evaluated.DurationMs,
                CanSeek = timeline.PositionEnabled,
            },
            snapshot.Sessions);
    }

    private static MediaTimeline? Evaluate(TimelineReading timeline, DateTimeOffset now) =>
        MediaTimelineMath.Evaluate(
            timeline.Start, timeline.End, timeline.Position,
            timeline.LastUpdated, timeline.IsPlaying, now);

    /// <summary>
    /// Pins the session the phone named, or returns the selection to
    /// automatic when it named none. A pin is checked against a fresh
    /// reading, never the cache, so an id whose session has closed since
    /// the state that offered it is refused rather than pinned to
    /// nothing; the id's shape was already settled at the boundary, and
    /// this is the only thing a phone may name — no app id, no path, no
    /// command. Automatic needs no reading at all: it is this agent's
    /// own state, and it works even while the media API does not.
    /// Either success drops the cache, so the very next poll shows the
    /// newly selected session.
    /// </summary>
    public async Task<ActionResponse> SelectAsync(string? id)
    {
        await _gate.WaitAsync();
        try
        {
            if (id is null)
            {
                _selector.UseAuto();
                InvalidateAfterAction();
                return new ActionResponse(true, "Automatic media selection.");
            }

            var reading = await ReadSessionsAsync();
            if (!reading.Available || !_selector.TryPin(id, Entries(reading)))
            {
                return new ActionResponse(false, "That media session is no longer available.");
            }

            InvalidateAfterAction();
            return new ActionResponse(true, "Media session pinned.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// One of the three media controls, aimed at the selected session.
    /// The sessions are read fresh, so the control belongs to whatever
    /// is selected now, and it is asked of that session directly — the
    /// whole point of a pin is that pausing reaches the app on the card
    /// and not the one Windows would have chosen. Only a PC with no
    /// media session at all, or no media API, gets the global media key
    /// this used to be, because then there is no session to aim at and
    /// an app that never registered one may still answer the key. A
    /// session that exists but names no track, disables the control,
    /// refuses it or never answers is a refusal with its own reason:
    /// falling back to the global key there would hit the wrong app and
    /// call it a success.
    /// </summary>
    public async Task<ActionResponse> ControlAsync(string id)
    {
        await _gate.WaitAsync();
        try
        {
            var reading = await ReadSessionsAsync();
            if (!reading.Available || reading.Enumerated == 0)
            {
                Native.PressMediaKey(GlobalKey(id));
                InvalidateAfterAction();
                return new ActionResponse(true, ControlledMessage(id));
            }

            var (_, selected) = SelectFrom(reading);
            if (selected is null)
            {
                return new ActionResponse(false,
                    "The PC's media session does not report a track to control.");
            }

            if (!IsEnabled(selected, id))
            {
                return new ActionResponse(false, DisabledMessage(id));
            }

            bool done;
            try
            {
                done = await RunControlAsync(selected.Session, id)
                    .WaitAsync(SessionCallTimeout);
            }
            catch (TimeoutException)
            {
                return new ActionResponse(false, "The selected app did not answer that control.");
            }
            catch (Exception)
            {
                return new ActionResponse(false, "The selected app refused that control.");
            }

            if (!done)
            {
                return new ActionResponse(false, "The selected app refused that control.");
            }

            InvalidateAfterAction();
            return new ActionResponse(true, ControlledMessage(id));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Whether the selected app says this control can be used.
    /// No controls reported at all is disabled, not assumed.</summary>
    private static bool IsEnabled(ListedSession selected, string id)
    {
        var controls = selected.Details.Playback.Controls;
        return id switch
        {
            DeckActions.MediaPlayPause => controls?.IsPlayPauseToggleEnabled ?? false,
            DeckActions.MediaNext => controls?.IsNextEnabled ?? false,
            DeckActions.MediaPrevious => controls?.IsPreviousEnabled ?? false,
            _ => throw new ArgumentException("Not a media control.", nameof(id)),
        };
    }

    private static async Task<bool> RunControlAsync(
        GlobalSystemMediaTransportControlsSession session, string id) => id switch
        {
            DeckActions.MediaPlayPause => await session.TryTogglePlayPauseAsync(),
            DeckActions.MediaNext => await session.TrySkipNextAsync(),
            DeckActions.MediaPrevious => await session.TrySkipPreviousAsync(),
            _ => throw new ArgumentException("Not a media control.", nameof(id)),
        };

    private static byte GlobalKey(string id) => id switch
    {
        DeckActions.MediaPlayPause => Native.VkMediaPlayPause,
        DeckActions.MediaNext => Native.VkMediaNextTrack,
        DeckActions.MediaPrevious => Native.VkMediaPrevTrack,
        _ => throw new ArgumentException("Not a media control.", nameof(id)),
    };

    // The messages these controls have always answered with, whichever
    // way they were delivered.
    private static string ControlledMessage(string id) => id switch
    {
        DeckActions.MediaPlayPause => "Play/pause.",
        DeckActions.MediaNext => "Next track.",
        DeckActions.MediaPrevious => "Previous track.",
        _ => throw new ArgumentException("Not a media control.", nameof(id)),
    };

    private static string DisabledMessage(string id) => id switch
    {
        DeckActions.MediaPlayPause => "The selected app does not allow play/pause.",
        DeckActions.MediaNext => "The selected app does not allow skipping to the next track.",
        DeckActions.MediaPrevious =>
            "The selected app does not allow skipping to the previous track.",
        _ => throw new ArgumentException("Not a media control.", nameof(id)),
    };

    /// <summary>
    /// Moves the selected track to a position the phone asked for,
    /// clamped into the track. The sessions are read fresh rather than
    /// from the cache, so the clamp and the seek belong to whatever is
    /// selected now, and the cache is dropped afterwards (the next
    /// second of readings uncached, as after a control) so the next poll
    /// shows where the track really landed. Every way this can fail —
    /// nothing playing, no timeline, an app that will not be seeked, one
    /// that refuses or never answers — comes back as a refusal with its
    /// own reason, never as a success.
    /// </summary>
    public async Task<ActionResponse> SeekAsync(long requestedMs)
    {
        await _gate.WaitAsync();
        try
        {
            var reading = await ReadSessionsAsync();
            if (!reading.Available)
            {
                return new ActionResponse(false, "The media session is not available on this PC.");
            }

            var (_, selected) = SelectFrom(reading);
            if (selected is null)
            {
                return new ActionResponse(false, reading.Enumerated == 0
                    ? "Nothing is playing on the PC."
                    : "The PC's media session does not report a track to seek.");
            }

            var timeline = ReadTimeline(selected.Session, selected.Details.Playback);
            if (timeline is null || Evaluate(timeline, DateTimeOffset.UtcNow) is not { } evaluated)
            {
                return new ActionResponse(false, "The selected app does not report a track position.");
            }

            if (!timeline.PositionEnabled)
            {
                return new ActionResponse(false, "The selected app does not allow seeking.");
            }

            // The app's own clock again: its start, plus the clamped
            // position the phone asked for.
            var target = timeline.Start + TimeSpan.FromTicks(
                MediaTimelineMath.ClampSeek(requestedMs, evaluated.DurationMs)
                * TimeSpan.TicksPerMillisecond);
            bool moved;
            try
            {
                moved = await ChangePositionAsync(selected.Session, target)
                    .WaitAsync(SessionCallTimeout);
            }
            catch (TimeoutException)
            {
                return new ActionResponse(false, "The selected app did not answer the seek.");
            }
            catch (Exception)
            {
                return new ActionResponse(false, "The selected app refused to seek.");
            }

            if (!moved)
            {
                return new ActionResponse(false, "The selected app refused to seek.");
            }

            InvalidateAfterAction();
            return new ActionResponse(true, "Position changed.");
        }
        finally
        {
            _gate.Release();
        }
    }

    // The one place this API speaks raw 100-nanosecond ticks instead of
    // the TimeSpans its timeline properties use.
    private static async Task<bool> ChangePositionAsync(
        GlobalSystemMediaTransportControlsSession session, TimeSpan target) =>
        await session.TryChangePlaybackPositionAsync(target.Ticks);

    /// <summary>The session's timeline reading, or null when there is none
    /// worth believing: no timeline at all, a live stream, zeros, or an
    /// app that throws when asked. A missing timeline costs the progress
    /// bar, never the title.</summary>
    private static TimelineReading? ReadTimeline(
        GlobalSystemMediaTransportControlsSession session,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo playback)
    {
        try
        {
            var timeline = session.GetTimelineProperties();
            if (timeline is null)
            {
                return null;
            }

            var reading = new TimelineReading(
                timeline.StartTime, timeline.EndTime, timeline.Position,
                timeline.LastUpdatedTime,
                playback.PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                playback.Controls?.IsPlaybackPositionEnabled ?? false);
            return Evaluate(reading, DateTimeOffset.UtcNow) is null ? null : reading;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<Snapshot> ReadAsync()
    {
        var reading = await ReadSessionsAsync();
        if (!reading.Available)
        {
            // WinRT media sessions unavailable (old build, service off,
            // ...). The global media keys still work; only the titles
            // and the switcher are missing, and the sessions field is
            // null so the phone can tell this from nothing playing.
            ClearArtwork();
            return new Snapshot(
                new MediaState(false, null, null, false, null, null, null, false), null, null);
        }

        var (selection, selected) = SelectFrom(reading);
        var sessions = new MediaSessionsState(
            selection.Mode,
            selection.SelectedId,
            reading.Sessions.Select(session => new MediaSessionState(
                session.Entry.Id,
                MediaAppName.Display(session.Entry.Reading.SourceAppUserModelId),
                session.Entry.Reading.Title,
                session.Entry.Reading.Artist,
                session.Entry.Reading.IsPlaying)).ToList());
        if (selected is null)
        {
            ClearArtwork();
            // No usable session, so no track and no timeline either: a
            // position with nothing on the card would only confuse the
            // panel. The list beside it is honestly empty, automatic,
            // with nothing selected.
            return new Snapshot(
                new MediaState(true, null, null, false, null, null, null, false), sessions, null);
        }

        var track = selected.Entry.Reading;
        // What makes this picture this picture: the selected session,
        // then its title, artist and album, so two apps on the same song
        // never serve each other's artwork. Playback position and
        // play/pause are not in it, so pausing never re-reads the
        // thumbnail.
        var identity = string.Join('\u001f',
            selected.Entry.Id, track.Title ?? string.Empty, track.Artist ?? string.Empty,
            NullIfBlank(selected.Details.Properties.AlbumTitle) ?? string.Empty);
        var artworkId = await ArtworkIdAsync(identity, selected.Details.Properties.Thumbnail);
        // The timeline fields stay empty here; Render fills them from
        // the reading at the moment each poll is answered.
        return new Snapshot(
            new MediaState(
                true, track.Title, track.Artist, track.IsPlaying, artworkId, null, null, false),
            sessions,
            ReadTimeline(selected.Session, selected.Details.Playback));
    }

    /// <summary>Core's selection from this reading, and the session it
    /// names. Every path that shows or aims at a session goes through
    /// here, so a poll, a control and a seek can never mean different
    /// sessions by the selected one.</summary>
    private (MediaSessionSelection Selection, ListedSession? Selected) SelectFrom(
        SessionsReading reading)
    {
        var selection = _selector.Select(Entries(reading), reading.CurrentId);
        return (selection,
            reading.Sessions.FirstOrDefault(session => session.Entry.Id == selection.SelectedId));
    }

    private static IReadOnlyList<MediaSessionEntry> Entries(SessionsReading reading) =>
        reading.Sessions.Select(session => session.Entry).ToList();

    /// <summary>
    /// Every media session Windows has, as one reading. The API being
    /// unavailable is the manager or the enumeration itself failing;
    /// one app throwing, hanging or naming no track costs only its own
    /// row. Ids are assigned over the whole enumeration before the blank
    /// sessions are dropped, so a session gaining its title never
    /// renumbers its neighbours (see <see cref="MediaSessionIds"/>), and
    /// Windows' current session is recognised among the listed ones by
    /// what it says, or left unknown (see
    /// <see cref="MediaSessionMatcher"/>).
    /// </summary>
    private async Task<SessionsReading> ReadSessionsAsync()
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> enumerated;
        try
        {
            manager = _manager ??= await GlobalSystemMediaTransportControlsSessionManager
                .RequestAsync();
            enumerated = manager.GetSessions();
        }
        catch (Exception)
        {
            _manager = null;
            return new SessionsReading(false, 0, [], null);
        }

        var sources = enumerated.Select(SourceOf).ToList();
        var ids = _ids.Assign(sources);
        // Every session asked at once, in enumeration order still:
        // each answer is another program's broker round trip, and
        // one at a time a slow app held up the ones behind it as
        // well as itself — the media section's wall time was the
        // sum of the PC's sessions rather than the slowest. Each
        // keeps its own timeout and its own failure.
        var read = await Task.WhenAll(enumerated.Select(
            (session, i) => TryReadDetailsAsync(session, sources[i])));
        var sessions = new List<ListedSession>();
        for (var i = 0; i < enumerated.Count; i++)
        {
            if (read[i] is not { } details || !details.Reading.HasUsableTrack)
            {
                continue;
            }

            sessions.Add(new ListedSession(
                enumerated[i], new MediaSessionEntry(ids[i], details.Reading), details));
        }

        var current = await TryReadCurrentAsync(manager, sources, sessions);
        return new SessionsReading(
            true,
            enumerated.Count,
            sessions,
            MediaSessionMatcher.MatchCurrent(
                sessions.Select(session => session.Entry).ToList(), current));
    }

    /// <summary>Windows' current session as a plain reading, or null when
    /// there is none or it will not say: an unknown current is a poll
    /// automatic selection already knows how to answer, never a failed
    /// enumeration.</summary>
    private static async Task<MediaSessionReading?> TryReadCurrentAsync(
        GlobalSystemMediaTransportControlsSessionManager manager,
        IReadOnlyList<string> sources,
        IReadOnlyList<ListedSession> sessions)
    {
        GlobalSystemMediaTransportControlsSession? current;
        try
        {
            current = manager.GetCurrentSession();
        }
        catch (Exception)
        {
            return null;
        }

        if (current is null)
        {
            return null;
        }

        var source = SourceOf(current);
        // The one session of its app is the session just read: its
        // details are already in hand, and asking the broker again
        // every poll bought the same track twice. Several sessions
        // of one app still need the current one's own answers to be
        // told apart, exactly as before.
        if (sources.Count(s => s == source) == 1)
        {
            return sessions
                .FirstOrDefault(s => s.Entry.Reading.SourceAppUserModelId == source)
                ?.Entry.Reading;
        }

        var details = await TryReadDetailsAsync(current, source);
        return details?.Reading;
    }

    /// <summary>One session's track and playback, or null when the app
    /// behind it throws, hangs past the timeout, or reports neither.
    /// On a timeout the call runs on in the background and is simply
    /// not waited for.</summary>
    private static async Task<SessionDetails?> TryReadDetailsAsync(
        GlobalSystemMediaTransportControlsSession session, string source)
    {
        try
        {
            var properties = await GetPropertiesAsync(session).WaitAsync(SessionCallTimeout);
            var playback = session.GetPlaybackInfo();
            if (properties is null || playback is null)
            {
                return null;
            }

            return new SessionDetails(properties, playback, new MediaSessionReading(
                source,
                NullIfBlank(properties.Title),
                NullIfBlank(properties.Artist),
                playback.PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task<GlobalSystemMediaTransportControlsSessionMediaProperties?>
        GetPropertiesAsync(GlobalSystemMediaTransportControlsSession session) =>
        await session.TryGetMediaPropertiesAsync();

    /// <summary>The app a session belongs to, or empty when Windows will
    /// not say. Empty is still an identity of sorts — such sessions are
    /// told apart by their occurrence, and shown under the fallback
    /// name — rather than a reason to drop a playing track.</summary>
    private static string SourceOf(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.SourceAppUserModelId ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private void ClearArtwork()
    {
        _artwork = null;
        _artworkIdentity = null;
    }

    private async Task<string?> ArtworkIdAsync(string identity, IRandomAccessStreamReference? thumbnail)
    {
        if (identity == _artworkIdentity && DateTimeOffset.UtcNow - _artworkCheckedAt < ArtworkRecheck)
        {
            return _artwork?.Id;
        }

        if (identity != _artworkIdentity)
        {
            // A new track must never be served the old track's picture,
            // even while its own thumbnail is still being read.
            _artwork = null;
        }

        _artwork = thumbnail is null ? null : await TryReadThumbnailAsync(thumbnail);
        _artworkIdentity = identity;
        _artworkCheckedAt = DateTimeOffset.UtcNow;
        return _artwork?.Id;
    }

    private static async Task<Artwork?> TryReadThumbnailAsync(IRandomAccessStreamReference thumbnail)
    {
        try
        {
            // The app on the other end supplies this stream; a slow or stuck
            // one may cost the artwork, never the whole state poll. On a
            // timeout the read runs on in the background and still disposes
            // its streams when it finishes.
            return await ReadThumbnailAsync(thumbnail).WaitAsync(ThumbnailTimeout);
        }
        catch (Exception)
        {
            // Missing, corrupt, timed out, app gone: no artwork, and the
            // title the phone already has is unaffected.
            return null;
        }
    }

    private static async Task<Artwork?> ReadThumbnailAsync(IRandomAccessStreamReference thumbnail)
    {
        using var stream = await thumbnail.OpenReadAsync();
        if (stream.Size == 0 || stream.Size > MediaArtwork.MaxBytes)
        {
            return null;
        }

        using var reader = new DataReader(stream);
        var size = (uint)stream.Size;
        await reader.LoadAsync(size);
        if (reader.UnconsumedBufferLength < size)
        {
            return null;
        }

        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        // Format and id come from the bytes themselves, not from whatever
        // content type the playing app claimed.
        return MediaArtwork.FromBytes(bytes);
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
