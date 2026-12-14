namespace RayedDeck.Core;

/// <summary>
/// The state behind the panel's ping number, without the ping itself:
/// when the next measurement may start, what the last one said, and when
/// that answer is too old to keep showing. The agent does the actual
/// ICMP work in the background and records it here; a state poll only
/// ever reads this, so a slow or blocked ping can never slow the panel.
///
/// A failed measurement replaces the last good one with nothing at once
/// — going offline must not leave a healthy-looking number on screen —
/// and a good one expires on its own if measurements stop landing, for
/// example across sleep.
/// </summary>
public sealed class PingCache
{
    /// <summary>Measurements start no more often than this.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>A result older than this is no longer shown. Three
    /// intervals, so one missed or slow measurement does not blink the
    /// number away, but a stalled loop cannot keep it alive.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private DateTimeOffset? _lastStartedAt;
    private DateTimeOffset? _recordedAt;
    private int? _milliseconds;

    /// <summary>Claims the next measurement if one is due at
    /// <paramref name="now"/>. The claim itself starts the interval, so
    /// a measurement that takes its full timeout still cannot be
    /// followed by another one early, and two callers cannot both go.</summary>
    public bool TryBegin(DateTimeOffset now)
    {
        lock (_gate)
        {
            // A clock set backwards must not stop measurements until it
            // catches up with itself, so only a real elapsed interval waits.
            if (_lastStartedAt is { } started && now >= started && now - started < Interval)
            {
                return false;
            }

            _lastStartedAt = now;
            return true;
        }
    }

    /// <summary>Records a finished measurement: the round trip, or null
    /// for offline, blocked, timed out or otherwise unanswered. A
    /// negative round trip is no answer at all.</summary>
    public void Record(int? milliseconds, DateTimeOffset now)
    {
        lock (_gate)
        {
            _milliseconds = milliseconds is >= 0 ? milliseconds : null;
            _recordedAt = now;
        }
    }

    /// <summary>The ping to report at <paramref name="now"/>: the last
    /// answer while it is still fresh, otherwise null.</summary>
    public int? Current(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_recordedAt is not { } recorded)
            {
                return null;
            }

            var age = now - recorded;
            return age >= TimeSpan.Zero && age <= MaxAge ? _milliseconds : null;
        }
    }
}
