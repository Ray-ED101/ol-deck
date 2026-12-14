using RayedDeck.Core;

namespace RayedDeck.Tests;

public class MediaCacheTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 12, 13, 20, 0, 0, TimeSpan.Zero);

    // The snapshot stands in for the agent's media reading; the cache
    // rules are about when it was read, never what it says.
    private sealed record Reading(string What);

    [Fact]
    public void AReadingAnswersOnlyABurstNeverAnOrdinaryPoll()
    {
        var cache = new MediaCache<Reading>();
        cache.Store(new Reading("playing"), Start, cache.CurrentGeneration);

        Assert.Equal("playing", cache.TryGet(Start)!.What);
        Assert.Equal("playing", cache.TryGet(Start + TimeSpan.FromMilliseconds(249))!.What);
        // The phone polls about once a second: by then, and well before,
        // the session is read fresh instead of answered with the past.
        Assert.Null(cache.TryGet(Start + TimeSpan.FromMilliseconds(250)));
        Assert.Null(cache.TryGet(Start + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void AnActionDropsTheSnapshotAtOnce()
    {
        var cache = new MediaCache<Reading>();
        cache.Store(new Reading("playing"), Start, cache.CurrentGeneration);

        cache.InvalidateAfterAction(Start + TimeSpan.FromMilliseconds(100));

        Assert.Null(cache.TryGet(Start + TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public void ReadingsJustAfterAnActionAreServedButNeverStored()
    {
        // The delay the user saw, one step later: the tap pauses the
        // video, an immediate poll can still honestly read "playing"
        // because the app has not told Windows yet, and caching that
        // reading would keep the wrong icon on the panel.
        var cache = new MediaCache<Reading>();
        cache.InvalidateAfterAction(Start);

        foreach (var after in new[] { 0, 50, 300, 999 })
        {
            var readAt = Start + TimeSpan.FromMilliseconds(after);
            cache.Store(new Reading("still playing, honestly"), readAt, cache.CurrentGeneration);
            Assert.Null(cache.TryGet(readAt));
        }

        // A second on, readings are stored again — for a quarter second.
        var settled = Start + TimeSpan.FromSeconds(1);
        cache.Store(new Reading("paused"), settled, cache.CurrentGeneration);
        Assert.Equal("paused", cache.TryGet(settled + TimeSpan.FromMilliseconds(100))!.What);
        Assert.Null(cache.TryGet(settled + TimeSpan.FromMilliseconds(250)));
    }

    [Fact]
    public void AReadingThatBeganBeforeTheActionCanNeverStoreAfterIt()
    {
        // A slow poll is mid-read when the tap lands. However it finishes,
        // its snapshot is the moment before the action.
        var cache = new MediaCache<Reading>();
        var generation = cache.CurrentGeneration;
        cache.InvalidateAfterAction(Start + TimeSpan.FromMilliseconds(100));

        cache.Store(new Reading("before the tap"), Start, generation);
        Assert.Null(cache.TryGet(Start + TimeSpan.FromMilliseconds(100)));

        // Not even once the uncached window has passed: the generation,
        // not the clock, is what refuses it.
        cache.Store(new Reading("before the tap"), Start, generation);
        Assert.Null(cache.TryGet(Start + TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void AFurtherActionStartsTheUncachedWindowAgain()
    {
        var cache = new MediaCache<Reading>();
        cache.InvalidateAfterAction(Start);
        // Next track, then next again before the first window ran out.
        cache.InvalidateAfterAction(Start + TimeSpan.FromMilliseconds(800));

        var readAt = Start + TimeSpan.FromMilliseconds(1700);
        cache.Store(new Reading("catching up"), readAt, cache.CurrentGeneration);
        Assert.Null(cache.TryGet(readAt));

        var settled = Start + TimeSpan.FromMilliseconds(1800);
        cache.Store(new Reading("the track"), settled, cache.CurrentGeneration);
        Assert.Equal("the track", cache.TryGet(settled)!.What);
    }

    [Fact]
    public void AnOlderReadingNeverReplacesANewerOneAndAClockStepExpires()
    {
        var cache = new MediaCache<Reading>();
        var generation = cache.CurrentGeneration;
        cache.Store(new Reading("newer"), Start + TimeSpan.FromMilliseconds(100), generation);
        cache.Store(new Reading("older"), Start, generation);
        Assert.Equal("newer", cache.TryGet(Start + TimeSpan.FromMilliseconds(100))!.What);

        // The clock stepped backwards past the reading: unusable, not
        // fresh until it catches up.
        Assert.Null(cache.TryGet(Start));
    }
}
