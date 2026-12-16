using System.Globalization;

namespace RayedDeck.Core;

/// <summary>
/// When the agent measures, as one pure rule: continuously, as it did
/// in v0.7.0. CPU, network and GPU every one-second tick and processes
/// every second tick, whether or not a phone has polled or an editor
/// is open, so the histories are already filled when the phone
/// connects and no reading waits for somebody to be watching.
///
/// v0.7.1 cut this down to save agent CPU — GPU, processes and ping
/// only while a phone had polled in the last half minute or an editor
/// was open, processes every three seconds, DXGI and the adapter list
/// cached for a half minute, disks for ten seconds, the GPU
/// temperature for three — and the user asked for those changes to be
/// undone, whole. They are: this cadence has no notion of a watcher,
/// the caches are gone from the Windows half, and agent CPU returns to
/// roughly its v0.7.0 level. The ping keeps its own ten-second
/// interval, which predates v0.7.1 (it is the ICMP rate limit, not a
/// sampling cut), and a GPU query Windows has taken away is still
/// retried every half minute rather than reopened every second for
/// ever, which is also v0.7.0's own behaviour.
/// </summary>
public static class SamplingCadence
{
    /// <summary>One sampler tick.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    /// <summary>Processes are enumerated on every second tick, so a
    /// process CPU delta covers two seconds.</summary>
    public const int ProcessesEveryTicks = 2;

    /// <summary>CPU, network and GPU are measured on every tick, with
    /// no watcher to consult.</summary>
    public static bool SystemOnTick(long tick) => tick >= 1;

    /// <summary>Whether this tick also enumerates processes. Ticks are
    /// counted from one, after the baseline.</summary>
    public static bool ProcessesOnTick(long tick) =>
        tick >= 1 && tick % ProcessesEveryTicks == 0;

    /// <summary>The tick to run next, given how long the sampler has
    /// been running and the tick that just finished. Normally the very
    /// next one, on its one-second boundary. When a sample overran its
    /// second — a saturated PC making the counter collection itself
    /// slow — the boundaries already missed are skipped, never run
    /// back to back: a PeriodicTimer hands an overrun tick its next
    /// one immediately, so a slow sample became a sampler with no idle
    /// at all, feeding the saturation that slowed it. The cadence is
    /// unchanged whenever a sample fits its second; an overrun costs
    /// the missed reading, which no longer exists to take anyway.</summary>
    public static long NextTickAfter(TimeSpan elapsed, long finished)
    {
        var boundary = elapsed.Ticks / Tick.Ticks + 1;
        return Math.Max(finished + 1, boundary);
    }
}

/// <summary>
/// Why the GPU reading is what it is, in fixed words and counts only:
/// a reason from this code's own list, the PDH status codes Windows
/// answered with, and how many counter instances there were, how many
/// carried a valid status, how many parsed, and how many adapters
/// DXGI described. There is no field here for an instance name, a
/// process id, an adapter name or a path, so the log line made from
/// this cannot carry one — a GPU counter instance name contains a
/// process id, which is exactly why none is ever kept.
/// </summary>
public sealed record GpuDiagnostic(
    string Reason,
    uint CollectStatus = 0,
    uint ArrayStatus = 0,
    int Instances = 0,
    int ValidInstances = 0,
    int ParsedEngines = 0,
    int CatalogueAdapters = 0)
{
    public const string Ok = "ok";
    public const string QueryOpenFailed = "query-open-failed";
    public const string EngineCounterFailed = "engine-counter-failed";
    public const string BaselineCollectFailed = "baseline-collect-failed";
    public const string CollectFailed = "collect-failed";
    public const string ArrayFailed = "array-failed";
    public const string NoValidEngines = "no-valid-engines";
    public const string NoParsedEngines = "no-parsed-engines";
    public const string LibraryMissing = "library-missing";

    private static readonly string[] Reasons =
    [
        Ok, QueryOpenFailed, EngineCounterFailed, BaselineCollectFailed,
        CollectFailed, ArrayFailed, NoValidEngines, NoParsedEngines,
        LibraryMissing,
    ];

    /// <summary>The log detail: the fixed reason (anything else is
    /// replaced, never written), status codes in hex, and counts.</summary>
    public string Format() => string.Create(CultureInfo.InvariantCulture,
        $"reason={(Reasons.Contains(Reason) ? Reason : "unknown")} "
        + $"collect=0x{CollectStatus:X8} array=0x{ArrayStatus:X8} "
        + $"instances={Instances} valid={ValidInstances} "
        + $"parsed={ParsedEngines} dxgi={CatalogueAdapters}");
}
