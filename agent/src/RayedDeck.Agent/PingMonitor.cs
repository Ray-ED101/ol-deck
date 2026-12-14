using System.Net;
using System.Net.NetworkInformation;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// One ICMP echo to 1.1.1.1 in the background, no more often than every
/// ten seconds, so the panel can show whether the internet is actually
/// reachable and roughly how far away it is. The address is fixed here:
/// the phone cannot name a host, and there is no endpoint that pings on
/// request, so this can never be pointed at anything else.
///
/// It runs on its own loop, apart from the system sampler, and a state
/// poll only reads the cached answer (see Core's <see cref="PingCache"/>
/// for the interval and expiry rules). Offline, a router or provider
/// that drops ICMP, a firewall in the way: all of those are simply no
/// number, never a slow poll or a stale one.
/// </summary>
internal sealed class PingMonitor
{
    private static readonly IPAddress Target = IPAddress.Parse("1.1.1.1");
    private const int TimeoutMilliseconds = 2000;

    private readonly PingCache _cache = new();

    /// <summary>The ping to report now, or null when there is no fresh
    /// answer.</summary>
    public int? CurrentMs => _cache.Current(DateTimeOffset.UtcNow);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // The cache, not the timer, decides when a measurement is due, so
        // the first one happens at once and a delayed tick can never make
        // two of them land inside one interval.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                if (_cache.TryBegin(DateTimeOffset.UtcNow))
                {
                    _cache.Record(await MeasureAsync(cancellationToken), DateTimeOffset.UtcNow);
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException)
        {
            // Agent is shutting down.
        }
    }

    private static async Task<int?> MeasureAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(
                Target, TimeSpan.FromMilliseconds(TimeoutMilliseconds), null, null, cancellationToken);
            return reply.Status == IPStatus.Success
                ? (int)Math.Clamp(reply.RoundtripTime, 0, int.MaxValue)
                : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is PingException or System.Net.Sockets.SocketException
                                       or InvalidOperationException or NotSupportedException)
        {
            // No route, ICMP not allowed, adapter gone mid-measurement:
            // no answer, and the next interval tries again.
            return null;
        }
    }
}
