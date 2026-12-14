namespace RayedDeck.Core;

/// <summary>A track timeline the phone can draw: both values in
/// milliseconds, the duration always positive and the position always
/// inside it.</summary>
public sealed record MediaTimeline(long PositionMs, long DurationMs);

/// <summary>
/// The timeline arithmetic behind the Windows media session, kept
/// platform-free so it can be tested without Windows. The playing app
/// reports a start, an end and a position on its own clock, plus when it
/// last updated them; many apps only update on a change, so a playing
/// position has to be carried forward by the time since that update or
/// the panel would show the moment the track started.
/// </summary>
public static class MediaTimelineMath
{
    /// <summary>How old an update stamp may be and still be believed.
    /// A track can legitimately go a long time without an update (a long
    /// video, an audiobook), but a stamp older than a day, a default
    /// stamp, or one from the future is a broken clock, not a position:
    /// the reported position is then used as it stands.</summary>
    public static readonly TimeSpan MaxInterpolationAge = TimeSpan.FromHours(24);

    /// <summary>A stamp a few seconds ahead is clock jitter between the
    /// app and the agent, not a broken clock; it interpolates by zero.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The timeline at <paramref name="now"/>, or null when the app
    /// reported none worth sending: an end at or before the start (live
    /// streams and apps that fill in zeros both look like that). The
    /// position is measured from the start, carried forward while
    /// playing if the stamp is sane, and clamped into the track either
    /// way, so a stale or over-eager app can never put the panel's
    /// progress outside the bar. Paused is always the reported position.
    /// </summary>
    public static MediaTimeline? Evaluate(
        TimeSpan start, TimeSpan end, TimeSpan position,
        DateTimeOffset lastUpdated, bool isPlaying, DateTimeOffset now)
    {
        try
        {
            return EvaluateChecked(start, end, position, lastUpdated, isPlaying, now);
        }
        catch (OverflowException)
        {
            return null; // Start/end/position too far apart to be a track.
        }
    }

    private static MediaTimeline? EvaluateChecked(
        TimeSpan start, TimeSpan end, TimeSpan position,
        DateTimeOffset lastUpdated, bool isPlaying, DateTimeOffset now)
    {
        var duration = end - start;
        if (duration <= TimeSpan.Zero)
        {
            return null;
        }

        var durationMs = ToMilliseconds(duration);
        if (durationMs <= 0)
        {
            return null; // A sub-millisecond track has no timeline to draw.
        }

        var elapsed = position - start;
        if (isPlaying && Interpolation(lastUpdated, now) is { } extra)
        {
            elapsed += extra;
        }

        return new MediaTimeline(
            Math.Clamp(ToMilliseconds(elapsed), 0, durationMs), durationMs);
    }

    /// <summary>A seek target inside the track. The phone's slider can
    /// legitimately ask for the very end, or race a track change and ask
    /// past it; both land on the end rather than being refused.</summary>
    public static long ClampSeek(long requestedMs, long durationMs) =>
        Math.Clamp(requestedMs, 0, Math.Max(0, durationMs));

    private static TimeSpan? Interpolation(DateTimeOffset lastUpdated, DateTimeOffset now)
    {
        if (lastUpdated == default)
        {
            return null;
        }

        var age = now - lastUpdated;
        if (age < -ClockSkew || age > MaxInterpolationAge)
        {
            return null;
        }

        return age < TimeSpan.Zero ? TimeSpan.Zero : age;
    }

    // Ticks, not TotalMilliseconds: no double rounding on long timelines,
    // and a negative position stays negative until the clamp above.
    private static long ToMilliseconds(TimeSpan value) => value.Ticks / TimeSpan.TicksPerMillisecond;
}
