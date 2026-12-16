namespace RayedDeck.Core;

/// <summary>
/// One external monitor's brightness changes, latest-wins.
///
/// A slider drag is a stream of levels, and DDC/CI over a monitor
/// cable is the one brightness route that must not be hammered: a
/// monitor asked too often stops answering, which is a worse tile
/// than one that moves a beat behind the finger. So changes to one
/// display start at most once in <see cref="MinimumInterval"/>, and
/// there is exactly one pending slot rather than a queue: a level
/// that arrives while a change is running or waiting replaces the
/// pending one whole, so a stale level from halfway through a drag
/// can never be applied after the finger has left it. Everyone whose
/// level was replaced is answered with the change that really
/// happened — the display read back, or null where the monitor would
/// not move — never with the level they asked for.
///
/// The apply itself is the agent's DDC/CI call, blocking and on this
/// throttle's own worker; the clock and the wait are parameters so
/// the rules are tested without a monitor. An internal panel's WMI
/// route is not throttled here at all: it goes as fast as requests
/// arrive.
/// </summary>
public sealed class LatestWinsThrottle
{
    /// <summary>The shortest time between the starts of two DDC/CI
    /// changes to one monitor. A tenth of a second is ten real
    /// backlight moves a second at most — close enough to the finger
    /// to feel instant beside an optimistic slider, and bounded
    /// enough that a drag can never become a flood down the cable. A
    /// monitor whose own answer takes longer than this simply paces
    /// itself.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromMilliseconds(100);

    private readonly object _gate = new();
    private readonly TimeSpan _interval;
    private readonly Func<int, int?> _apply;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<TimeSpan, Task> _delay;
    private int? _pending;
    private List<TaskCompletionSource<int?>> _waiters = [];
    private bool _running;
    private DateTimeOffset? _lastStarted;

    public LatestWinsThrottle(
        Func<int, int?> apply,
        TimeSpan? interval = null,
        Func<DateTimeOffset>? clock = null,
        Func<TimeSpan, Task>? delay = null)
    {
        _apply = apply;
        _interval = interval ?? MinimumInterval;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Offers one level. The answer is the level the display
    /// read back from the change this offer became part of — its own,
    /// or the later one that replaced it before anything was sent —
    /// or null where that change failed.</summary>
    public Task<int?> Submit(int level)
    {
        lock (_gate)
        {
            _pending = level;
            var waiter = new TaskCompletionSource<int?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add(waiter);
            if (!_running)
            {
                _running = true;
                _ = Task.Run(RunAsync);
            }

            return waiter.Task;
        }
    }

    private async Task RunAsync()
    {
        while (true)
        {
            TimeSpan wait;
            lock (_gate)
            {
                if (_pending is null)
                {
                    _running = false;
                    return;
                }

                wait = _lastStarted is { } started
                    ? started + _interval - _clock()
                    : TimeSpan.Zero;
            }

            if (wait > TimeSpan.Zero)
            {
                // The pending slot stays open through the wait, so the
                // level that finally goes down the cable is the newest
                // one the finger asked for, not the one that began it.
                await _delay(wait).ConfigureAwait(false);
            }

            int level;
            List<TaskCompletionSource<int?>> batch;
            lock (_gate)
            {
                if (_pending is not { } pending)
                {
                    _running = false;
                    return;
                }

                level = pending;
                _pending = null;
                batch = _waiters;
                _waiters = [];
                _lastStarted = _clock();
            }

            int? result;
            try
            {
                result = _apply(level);
            }
            catch (Exception)
            {
                // The monitor boundary: a driver that throws something
                // nobody listed costs this change alone, answered
                // honestly, and the next drag starts clean.
                result = null;
            }

            foreach (var waiter in batch)
            {
                waiter.TrySetResult(result);
            }
        }
    }
}
