namespace RayedDeck.Core;

/// <summary>
/// The media session's one-snapshot cache, kept as pure timing logic here
/// so its rules can be tested without the Windows media API.
///
/// The phone polls about once a second, so a cache that lived anywhere
/// near that long was the delay the user could see: pause on the panel,
/// and the next poll could still be answered with the track as it was
/// before the tap. The lifetime is therefore only long enough to fold a
/// burst of near-simultaneous polls (a second phone, a retry) into one
/// reading; an ordinary poll always reads the session fresh. That reading
/// is cheap because the thumbnail is cached separately, by track
/// identity, and is never part of what this cache holds or drops.
///
/// A media action needs more than dropping the snapshot. The playing app
/// takes a little while to tell Windows it paused or changed track, so a
/// poll that lands immediately after the tap can honestly read the old
/// state — and caching that reading would keep serving it. Reads that
/// begin shortly after an action are therefore served but never stored,
/// so every poll in that window asks Windows again until the app catches
/// up. A generation count covers the remaining race: a read that began
/// before the action, however slowly it finishes, can never store its
/// pre-action snapshot afterwards.
///
/// Thread-safe: polls, the action endpoint and the seek may all arrive at
/// once, and every operation here is a short locked step. Serialising the
/// readings themselves stays with the caller.
/// </summary>
public sealed class MediaCache<T> where T : class
{
    /// <summary>How long a reading may answer another poll. Well under
    /// the phone's roughly one-second poll, on purpose.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMilliseconds(250);

    /// <summary>How long after a media action readings are served but not
    /// stored, while the playing app may still be reporting the state the
    /// action just changed.</summary>
    public static readonly TimeSpan UncachedAfterAction = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private T? _value;
    private DateTimeOffset _readAt;
    private DateTimeOffset _uncachedUntil = DateTimeOffset.MinValue;
    private long _generation;

    /// <summary>The generation a reading starting now belongs to. Hand it
    /// back to <see cref="Store"/> so an action taken mid-read can refuse
    /// the result.</summary>
    public long CurrentGeneration
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    /// <summary>The stored snapshot, if one is still young enough to
    /// answer for the session. A clock that stepped backwards makes the
    /// reading unusable rather than fresh forever.</summary>
    public T? TryGet(DateTimeOffset now)
    {
        lock (_gate)
        {
            var age = now - _readAt;
            return _value is not null && age >= TimeSpan.Zero && age < Lifetime
                ? _value
                : null;
        }
    }

    /// <summary>
    /// Offers a reading that began at <paramref name="readAt"/> in
    /// <paramref name="generation"/>. It is stored only if no action has
    /// happened since it began, it did not begin in the uncached window
    /// after one, and nothing read later is already here. The lifetime
    /// runs from when the reading began, not when it finished, so a slow
    /// reading never buys itself extra time.
    /// </summary>
    public void Store(T value, DateTimeOffset readAt, long generation)
    {
        lock (_gate)
        {
            if (generation != _generation || readAt < _uncachedUntil ||
                (_value is not null && readAt < _readAt))
            {
                return;
            }

            _value = value;
            _readAt = readAt;
        }
    }

    /// <summary>A media action succeeded: the snapshot is dropped, any
    /// reading already under way is refused when it finishes, and
    /// readings that begin in the next <see cref="UncachedAfterAction"/>
    /// are served without being stored. A further action starts that
    /// window again.</summary>
    public void InvalidateAfterAction(DateTimeOffset now)
    {
        lock (_gate)
        {
            _value = null;
            _generation++;
            _uncachedUntil = now + UncachedAfterAction;
        }
    }
}
