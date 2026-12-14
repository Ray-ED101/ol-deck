using RayedDeck.Core;

namespace RayedDeck.Tests;

public class MediaTimelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A three-minute track, 65 seconds in, unless told otherwise.</summary>
    private static MediaTimeline? Evaluate(
        TimeSpan? start = null, TimeSpan? end = null, TimeSpan? position = null,
        DateTimeOffset? lastUpdated = null, bool isPlaying = false) =>
        MediaTimelineMath.Evaluate(
            start ?? TimeSpan.Zero,
            end ?? TimeSpan.FromMinutes(3),
            position ?? TimeSpan.FromSeconds(65),
            lastUpdated ?? Now,
            isPlaying,
            Now);

    [Fact]
    public void PausedIsTheReportedPositionHoweverOldTheStamp()
    {
        var timeline = Evaluate(lastUpdated: Now - TimeSpan.FromHours(1));
        Assert.Equal(new MediaTimeline(65000, 180000), timeline);
    }

    [Fact]
    public void PlayingCarriesThePositionForwardFromTheStamp()
    {
        // Apps often only update the timeline on a change, so a playing
        // track stamped ten seconds ago is ten seconds further on.
        var timeline = Evaluate(lastUpdated: Now - TimeSpan.FromSeconds(10), isPlaying: true);
        Assert.Equal(new MediaTimeline(75000, 180000), timeline);
    }

    [Fact]
    public void PositionIsMeasuredFromTheAppsOwnStart()
    {
        var timeline = Evaluate(
            start: TimeSpan.FromSeconds(30),
            end: TimeSpan.FromSeconds(210),
            position: TimeSpan.FromSeconds(95));
        Assert.Equal(new MediaTimeline(65000, 180000), timeline);
    }

    [Fact]
    public void InterpolationStopsAtTheEndOfTheTrack()
    {
        var timeline = Evaluate(
            position: TimeSpan.FromSeconds(170),
            lastUpdated: Now - TimeSpan.FromMinutes(5),
            isPlaying: true);
        Assert.Equal(new MediaTimeline(180000, 180000), timeline);
    }

    [Fact]
    public void APositionOutsideTheTrackIsClampedIntoIt()
    {
        Assert.Equal(0, Evaluate(position: TimeSpan.FromSeconds(-30))!.PositionMs);
        Assert.Equal(180000, Evaluate(position: TimeSpan.FromMinutes(9))!.PositionMs);
        Assert.Equal(0, Evaluate(
            start: TimeSpan.FromMinutes(1), end: TimeSpan.FromMinutes(4),
            position: TimeSpan.Zero)!.PositionMs);
    }

    [Fact]
    public void NoValidTimelineIsNothingToSend()
    {
        // Zeros, a live stream, an end before the start, and a track too
        // short to have a millisecond in it.
        Assert.Null(Evaluate(end: TimeSpan.Zero, position: TimeSpan.Zero));
        Assert.Null(Evaluate(start: TimeSpan.FromMinutes(3), end: TimeSpan.FromMinutes(3)));
        Assert.Null(Evaluate(start: TimeSpan.FromMinutes(3), end: TimeSpan.FromMinutes(1)));
        Assert.Null(Evaluate(end: TimeSpan.FromTicks(5000), position: TimeSpan.Zero));
    }

    [Fact]
    public void AbsurdTimelinesAreNothingToSendEither()
    {
        Assert.Null(MediaTimelineMath.Evaluate(
            TimeSpan.MinValue, TimeSpan.MaxValue, TimeSpan.Zero, Now, true, Now));
    }

    [Fact]
    public void ABrokenStampLeavesTheReportedPositionAlone()
    {
        // Default, far in the future, and older than a day are broken
        // clocks, not positions to extrapolate from.
        Assert.Equal(65000, Evaluate(lastUpdated: default(DateTimeOffset), isPlaying: true)!.PositionMs);
        Assert.Equal(65000, Evaluate(
            lastUpdated: Now + TimeSpan.FromHours(1), isPlaying: true)!.PositionMs);
        Assert.Equal(65000, Evaluate(
            lastUpdated: Now - TimeSpan.FromDays(2), isPlaying: true)!.PositionMs);
    }

    [Fact]
    public void ASmallClockSkewInterpolatesByZero()
    {
        Assert.Equal(65000, Evaluate(
            lastUpdated: Now + TimeSpan.FromSeconds(3), isPlaying: true)!.PositionMs);
    }

    [Fact]
    public void ALongTrackMayGoADayWithoutAnUpdate()
    {
        var timeline = Evaluate(
            end: TimeSpan.FromHours(48),
            position: TimeSpan.Zero,
            lastUpdated: Now - TimeSpan.FromHours(24),
            isPlaying: true);
        Assert.Equal(24L * 60 * 60 * 1000, timeline!.PositionMs);
    }

    [Fact]
    public void SeekTargetsLandInsideTheTrack()
    {
        Assert.Equal(0, MediaTimelineMath.ClampSeek(0, 180000));
        Assert.Equal(65000, MediaTimelineMath.ClampSeek(65000, 180000));
        Assert.Equal(180000, MediaTimelineMath.ClampSeek(180000, 180000));
        // A slider racing a track change can ask past the new end.
        Assert.Equal(180000, MediaTimelineMath.ClampSeek(long.MaxValue, 180000));
        Assert.Equal(0, MediaTimelineMath.ClampSeek(-1, 180000));
        Assert.Equal(0, MediaTimelineMath.ClampSeek(65000, 0));
    }
}
