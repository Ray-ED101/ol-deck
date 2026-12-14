using RayedDeck.Core;

namespace RayedDeck.Tests;

public class PingCacheTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NothingMeasuredYetIsNoNumber()
    {
        Assert.Null(new PingCache().Current(Now));
    }

    [Fact]
    public void MeasurementsStartNoMoreOftenThanEveryTenSeconds()
    {
        var cache = new PingCache();
        Assert.True(cache.TryBegin(Now));
        Assert.False(cache.TryBegin(Now));
        Assert.False(cache.TryBegin(Now + TimeSpan.FromSeconds(9)));
        Assert.True(cache.TryBegin(Now + TimeSpan.FromSeconds(10)));
        Assert.False(cache.TryBegin(Now + TimeSpan.FromSeconds(19)));
        Assert.True(cache.TryBegin(Now + TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void ASlowMeasurementStillCountsFromItsStart()
    {
        var cache = new PingCache();
        Assert.True(cache.TryBegin(Now));
        // The full two-second timeout, unanswered.
        cache.Record(null, Now + TimeSpan.FromSeconds(2));
        Assert.False(cache.TryBegin(Now + TimeSpan.FromSeconds(9)));
        Assert.True(cache.TryBegin(Now + TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void AFreshAnswerIsShownAndThenExpires()
    {
        var cache = new PingCache();
        cache.Record(23, Now);
        Assert.Equal(23, cache.Current(Now));
        Assert.Equal(23, cache.Current(Now + TimeSpan.FromSeconds(30)));
        // Past three intervals with nothing landing — a stalled loop, a
        // machine just woken — the old number goes away on its own.
        Assert.Null(cache.Current(Now + TimeSpan.FromSeconds(31)));
        Assert.Null(cache.Current(Now + TimeSpan.FromHours(3)));
    }

    [Fact]
    public void GoingOfflineClearsTheNumberAtOnce()
    {
        var cache = new PingCache();
        cache.Record(23, Now);
        cache.Record(null, Now + TimeSpan.FromSeconds(10));
        Assert.Null(cache.Current(Now + TimeSpan.FromSeconds(10)));

        // And coming back is a new number, not the old one revived.
        cache.Record(41, Now + TimeSpan.FromSeconds(20));
        Assert.Equal(41, cache.Current(Now + TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void AZeroRoundTripIsAnAnswerAndANegativeOneIsNot()
    {
        var cache = new PingCache();
        cache.Record(0, Now);
        Assert.Equal(0, cache.Current(Now));
        cache.Record(-1, Now);
        Assert.Null(cache.Current(Now));
    }

    [Fact]
    public void AClockSetBackwardsStopsNothing()
    {
        var cache = new PingCache();
        Assert.True(cache.TryBegin(Now));
        cache.Record(23, Now);

        var earlier = Now - TimeSpan.FromHours(1);
        Assert.Null(cache.Current(earlier));
        Assert.True(cache.TryBegin(earlier));
    }
}
