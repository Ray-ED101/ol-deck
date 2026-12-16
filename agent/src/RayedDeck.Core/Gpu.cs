using System.Globalization;

namespace RayedDeck.Core;

/// <summary>
/// The GPU figures, as pure logic: the names Windows gives its GPU
/// performance counter instances, parsed; one adapter's utilization
/// made from every process's engine readings; which adapter the panel
/// shows when a PC has more than one; and one app's share of that
/// adapter. The Windows half (PDH counters, DXGI) only hands readings
/// in, so every number the phone sees is unit tested without a GPU.
///
/// The aggregation is Task Manager's presentation, said plainly. A GPU
/// is not one thing that is busy or idle: it has engine types — 3D,
/// copy, video decode and the rest — and Windows reports each process's
/// use of each engine. Per adapter and engine type those process
/// percents are summed and capped at 100, and the adapter's utilization
/// is its busiest engine type, named, so a decode spike is never passed
/// off as 3D load and two half-busy types never add up to a whole busy
/// GPU. An app's percent is the same rule over its own processes: per
/// engine type summed and capped, then the busiest type.
///
/// Two honest limits live in that rule. An adapter with two physical
/// engines of one type (two copy engines, say) has them summed into the
/// one type before the cap, which is how the type is presented rather
/// than a claim about either engine. And the adapter figure includes
/// every process Windows reports, while the per-app list can only carry
/// processes the sampler could also read CPU and memory for, so the
/// apps are not promised to add up to the adapter.
/// </summary>
public readonly record struct GpuAdapterKey(uint LuidHigh, uint LuidLow, int Physical);

/// <summary>One process's use of one engine, from one
/// <c>\GPU Engine(*)\Utilization Percentage</c> instance. The process
/// id exists only inside the agent, to join the reading to the process
/// sample; it is never sent.</summary>
public sealed record GpuEngineReading(
    int ProcessId,
    GpuAdapterKey Adapter,
    int EngineIndex,
    string EngineType,
    double UtilizationPercent);

/// <summary>One adapter memory counter's bytes, dedicated or shared
/// according to which counter it came from.</summary>
public readonly record struct GpuMemoryReading(GpuAdapterKey Adapter, long Bytes);

/// <summary>One adapter as DXGI describes it: the LUID the counters are
/// keyed by, its name, and its memory pools. A total is null when DXGI
/// gave no pool to report. Software adapters never reach here; the
/// Windows half leaves them out of the catalogue.</summary>
public sealed record GpuAdapterDescription(
    uint LuidHigh,
    uint LuidLow,
    string? Name,
    long? DedicatedTotalBytes,
    long? SharedTotalBytes);

/// <summary>One adapter in one reading, ready to be chosen between and
/// shown. <see cref="CatalogueOrder"/> is DXGI's order, the last
/// tie-break there is; an adapter only the counters know sorts after
/// every described one.</summary>
public sealed record GpuAdapterReading(
    GpuAdapterKey Key,
    string? Name,
    double UtilizationPercent,
    string? EngineName,
    long? DedicatedUsedBytes,
    long? DedicatedTotalBytes,
    long? SharedUsedBytes,
    long? SharedTotalBytes,
    int CatalogueOrder);

/// <summary>The engine readings of the adapter the panel is showing,
/// from the tick a process sample is ranked with. Null in its place
/// means per-process GPU is unavailable, which is a different thing
/// from a valid reading in which an app used no GPU.</summary>
public sealed record GpuProcessReadings(
    GpuAdapterKey Adapter, IReadOnlyList<GpuEngineReading> Engines);

public static class GpuCounterNames
{
    // A bound, not a hardware claim: an instance naming a physical
    // adapter or an engine past this is not one Windows wrote.
    private const int MaxIndex = 1024;
    private const int MaxEngineTypeLength = 32;

    /// <summary>
    /// One <c>GPU Engine</c> instance —
    /// <c>pid_17408_luid_0x00000000_0x0000F3A8_phys_0_eng_0_engtype_3D</c>
    /// — and its value, or false. The spelling's case does not matter
    /// (drivers write both <c>3D</c> and <c>3d</c>), the LUID is the
    /// high part first as the counters write it, and anything that is
    /// not exactly this shape is refused rather than guessed at: a
    /// counter instance is another program's string, and a misread one
    /// would put a process's load on the wrong GPU. The tolerance is
    /// only where drivers really vary: case, surrounding space, and an
    /// engine type spelled with a hyphen, space or dot.
    /// </summary>
    public static bool TryParseEngine(
        string? instance, double utilizationPercent, out GpuEngineReading? reading)
    {
        reading = null;
        if (instance is null || !double.IsFinite(utilizationPercent))
        {
            return false;
        }

        var parts = instance.Trim().Split('_');
        if (parts.Length < 11
            || !Is(parts[0], "pid") || !Is(parts[2], "luid")
            || !Is(parts[5], "phys") || !Is(parts[7], "eng")
            || !Is(parts[9], "engtype")
            || !TryProcessId(parts[1], out var processId)
            || !TryHex(parts[3], out var high)
            || !TryHex(parts[4], out var low)
            || !TryIndex(parts[6], out var physical)
            || !TryIndex(parts[8], out var engine))
        {
            return false;
        }

        // The type is whatever is left, underscores kept, so a type this
        // agent has never heard of still reads as itself.
        var type = string.Join('_', parts[10..]);
        if (type.Length is 0 or > MaxEngineTypeLength
            || !type.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or ' ' or '.')
            || !type.Any(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        reading = new GpuEngineReading(
            processId, new GpuAdapterKey(high, low, physical), engine, type,
            utilizationPercent);
        return true;
    }

    /// <summary>One <c>GPU Adapter Memory</c> instance —
    /// <c>luid_0x00000000_0x0000F3A8_phys_0</c> — or false.</summary>
    public static bool TryParseAdapter(string? instance, out GpuAdapterKey key)
    {
        key = default;
        var parts = instance?.Trim().Split('_');
        if (parts is not { Length: 5 }
            || !Is(parts[0], "luid") || !Is(parts[3], "phys")
            || !TryHex(parts[1], out var high)
            || !TryHex(parts[2], out var low)
            || !TryIndex(parts[4], out var physical))
        {
            return false;
        }

        key = new GpuAdapterKey(high, low, physical);
        return true;
    }

    /// <summary>An engine type in the panel's words. The known types get
    /// their proper names whatever case the driver wrote; an unknown one
    /// is cleaned and shown as itself, because the busiest engine being
    /// one this agent cannot name is still the truth about the GPU.</summary>
    public static string EngineDisplayName(string engineType) =>
        engineType.ToLowerInvariant() switch
        {
            "3d" => "3D",
            "copy" => "Copy",
            "compute" => "Compute",
            "videodecode" => "Video decode",
            "videoencode" => "Video encode",
            "videoprocessing" => "Video processing",
            "video" => "Video",
            "security" => "Security",
            "overlay" => "Overlay",
            "vr" => "VR",
            _ => Validation.CleanDisplayName(engineType.Replace('_', ' '), 32) ?? "Engine",
        };

    private static bool Is(string part, string word) =>
        part.Equals(word, StringComparison.OrdinalIgnoreCase);

    private static bool TryProcessId(string part, out int processId) =>
        int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out processId)
        && processId > 0;

    private static bool TryIndex(string part, out int index) =>
        int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out index)
        && index is >= 0 and <= MaxIndex;

    /// <summary>One LUID half as the counters write it: <c>0x</c> and up
    /// to eight hex digits, the whole of a 32-bit part and no more.</summary>
    private static bool TryHex(string part, out uint value)
    {
        value = 0;
        return part.Length is >= 3 and <= 10
            && part.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(
                part[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }
}

public static class GpuAggregation
{
    /// <summary>
    /// Every adapter one reading knows, with its utilization and memory.
    ///
    /// When DXGI described any hardware, the catalogue is who exists:
    /// a described adapter with no engine instance in a valid reading
    /// is idle, a real zero with no engine to name, and a counter LUID
    /// DXGI does not describe — a software renderer's, an NPU's — never
    /// becomes a GPU on the panel. When DXGI described nothing at all,
    /// the counters' own adapters stand, unnamed and without totals,
    /// because a measured utilization with no name is still measured.
    /// And when DXGI described hardware but not one engine instance
    /// carries a described LUID — the two sources disagreeing about
    /// the LUIDs, which would otherwise pin the panel to a named,
    /// permanently idle card while the real load sat in the counters —
    /// the counters' engine adapters stand beside the described ones,
    /// unnamed and without totals, so the measured load is shown and
    /// only its name and pools are missing. The moment any described
    /// adapter matches an engine again, the catalogue is who exists
    /// once more and a software renderer's LUID is out as before.
    ///
    /// A LUID the counters split over several physical adapters keeps
    /// DXGI's name but loses its totals: the pools DXGI described belong
    /// to the whole LUID, and dividing them between the parts would be
    /// inventing hardware. A memory pool whose used bytes pass its own
    /// total loses both figures for the same reason — the two sources
    /// disagree, and the panel shows neither rather than a bar past its
    /// end.
    /// </summary>
    public static IReadOnlyList<GpuAdapterReading> Adapters(
        IReadOnlyList<GpuEngineReading> engines,
        IReadOnlyList<GpuMemoryReading> dedicatedUsed,
        IReadOnlyList<GpuMemoryReading> sharedUsed,
        IReadOnlyList<GpuAdapterDescription> catalogue)
    {
        var readings = Distinct(engines);
        var dedicated = ByAdapter(dedicatedUsed);
        var shared = ByAdapter(sharedUsed);
        var counterKeys = readings.Select(r => r.Adapter)
            .Concat(dedicated.Keys).Concat(shared.Keys)
            .Distinct().ToList();

        GpuAdapterReading Reading(
            GpuAdapterKey key, string? name, long? dedicatedTotal, long? sharedTotal,
            int order)
        {
            var (utilization, engine) = Busiest(readings.Where(r => r.Adapter == key));
            var (usedDedicated, totalDedicated) = Pool(
                dedicated.TryGetValue(key, out var d) ? d : null, dedicatedTotal);
            var (usedShared, totalShared) = Pool(
                shared.TryGetValue(key, out var s) ? s : null, sharedTotal);
            return new GpuAdapterReading(
                key, name, utilization, engine,
                usedDedicated, totalDedicated, usedShared, totalShared, order);
        }

        // One description per LUID: DXGI listing the same adapter twice
        // is one GPU, in the place it was first described.
        var described = new List<GpuAdapterDescription>();
        foreach (var adapter in catalogue)
        {
            if (described.All(a => a.LuidHigh != adapter.LuidHigh
                || a.LuidLow != adapter.LuidLow))
            {
                described.Add(adapter);
            }
        }

        if (described.Count == 0)
        {
            return counterKeys
                .OrderBy(k => k.LuidHigh).ThenBy(k => k.LuidLow).ThenBy(k => k.Physical)
                .Select(key => Reading(key, null, null, null, int.MaxValue))
                .ToList();
        }

        var adapters = new List<GpuAdapterReading>();
        for (var order = 0; order < described.Count; order++)
        {
            var adapter = described[order];
            var keys = counterKeys
                .Where(k => k.LuidHigh == adapter.LuidHigh && k.LuidLow == adapter.LuidLow)
                .OrderBy(k => k.Physical)
                .ToList();
            if (keys.Count == 0)
            {
                keys.Add(new GpuAdapterKey(adapter.LuidHigh, adapter.LuidLow, 0));
            }

            var split = keys.Count > 1;
            adapters.AddRange(keys.Select(key => Reading(
                key,
                adapter.Name,
                split ? null : adapter.DedicatedTotalBytes,
                split ? null : adapter.SharedTotalBytes,
                order)));
        }

        var describedLuids = described
            .Select(a => (a.LuidHigh, a.LuidLow)).ToHashSet();
        if (!readings.Any(r => describedLuids.Contains((r.Adapter.LuidHigh, r.Adapter.LuidLow))))
        {
            // No engine matched any described adapter: the LUIDs
            // disagree, so the measured engines stand on their own
            // rather than being discarded for a named zero.
            adapters.AddRange(readings.Select(r => r.Adapter).Distinct()
                .OrderBy(k => k.LuidHigh).ThenBy(k => k.LuidLow).ThenBy(k => k.Physical)
                .Select(key => Reading(key, null, null, null, int.MaxValue)));
        }

        return adapters;
    }

    /// <summary>One app's percent on one adapter: its processes' readings
    /// summed per engine type and capped, then the busiest type, rounded
    /// to one decimal as every percent here is. No instance at all in a
    /// valid reading is a real zero.</summary>
    public static double AppPercent(
        GpuProcessReadings readings, IReadOnlyCollection<int> processIds) =>
        AppPercent(EnginesByProcess(readings), processIds);

    /// <summary>One reading's distinct engines on its adapter, by
    /// process. Made once per process sample and thrown away with it —
    /// no reading is kept across ticks. This exists because asking
    /// <see cref="AppPercent(GpuProcessReadings, IReadOnlyCollection{int})"/>
    /// per app re-deduped and regrouped the whole wildcard engine list
    /// for every app on the PC: apps times engines of LINQ grouping
    /// every two seconds, measured at hundreds of milliseconds a sample
    /// with a few thousand instances, for exactly the numbers one pass
    /// gives.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<GpuEngineReading>>
        EnginesByProcess(GpuProcessReadings readings) =>
        Distinct(readings.Engines)
            .Where(r => r.Adapter == readings.Adapter)
            .GroupBy(r => r.ProcessId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<GpuEngineReading>)group.ToList());

    /// <summary>One app's percent from one sample's
    /// <see cref="EnginesByProcess"/>: the same rule and the same
    /// number as the whole-reading form, touching only this app's own
    /// engine readings.</summary>
    public static double AppPercent(
        IReadOnlyDictionary<int, IReadOnlyList<GpuEngineReading>> byProcess,
        IReadOnlyCollection<int> processIds) =>
        Busiest(processIds
            .Where(byProcess.ContainsKey)
            .SelectMany(id => byProcess[id])).UtilizationPercent;

    /// <summary>The busiest engine type in a set of readings and its name,
    /// or zero and no name when there are none. Each process's percent is
    /// clamped before the sum, so one wild counter cannot carry a type,
    /// and the type is capped at 100 after it. A tie goes to the type a
    /// person would expect to see named — 3D before copy — then to the
    /// name, so an idle GPU does not change its label every second.</summary>
    private static (double UtilizationPercent, string? EngineName) Busiest(
        IEnumerable<GpuEngineReading> readings)
    {
        var busiest = readings
            .Where(r => double.IsFinite(r.UtilizationPercent))
            .GroupBy(r => r.EngineType, StringComparer.OrdinalIgnoreCase)
            .Select(group => (
                Type: group.Key,
                Percent: CpuMath.ClampPercent(
                    group.Sum(r => CpuMath.ClampPercent(r.UtilizationPercent)))))
            .OrderByDescending(t => t.Percent)
            .ThenBy(t => Priority(t.Type))
            .ThenBy(t => t.Type, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return busiest.Type is null
            ? (0, null)
            : (Math.Round(busiest.Percent, 1), GpuCounterNames.EngineDisplayName(busiest.Type));
    }

    private static int Priority(string engineType) => engineType.ToLowerInvariant() switch
    {
        "3d" => 0,
        "compute" => 1,
        "videodecode" => 2,
        "videoencode" => 3,
        "videoprocessing" => 4,
        "video" => 5,
        "copy" => 6,
        _ => 7,
    };

    /// <summary>One reading per process and engine. The wildcard should
    /// never repeat an instance, but a repeated one summed twice would
    /// double a process's load, so the larger of a pair stands. One
    /// dictionary pass, because this runs over every engine instance
    /// every second: the grouping it replaced allocated a group, an
    /// upper-cased type and a tuple per instance to answer the same
    /// question, and a busy PC has thousands.</summary>
    private static List<GpuEngineReading> Distinct(IReadOnlyList<GpuEngineReading> engines)
    {
        var distinct = new List<GpuEngineReading>(engines.Count);
        var places = new Dictionary<EngineKey, int>(engines.Count);
        foreach (var reading in engines)
        {
            var key = new EngineKey(
                reading.ProcessId, reading.Adapter, reading.EngineIndex,
                reading.EngineType);
            if (places.TryGetValue(key, out var place))
            {
                if (CpuMath.ClampPercent(reading.UtilizationPercent)
                    > CpuMath.ClampPercent(distinct[place].UtilizationPercent))
                {
                    distinct[place] = reading;
                }
            }
            else
            {
                places[key] = distinct.Count;
                distinct.Add(reading);
            }
        }

        return distinct;
    }

    /// <summary>An engine instance's identity, its type compared the
    /// way drivers spell it — either case, no copy made to say so.</summary>
    private readonly record struct EngineKey(
        int ProcessId, GpuAdapterKey Adapter, int EngineIndex, string EngineType)
    {
        public bool Equals(EngineKey other) =>
            ProcessId == other.ProcessId && Adapter == other.Adapter
                && EngineIndex == other.EngineIndex
                && string.Equals(
                    EngineType, other.EngineType, StringComparison.OrdinalIgnoreCase);

        public override int GetHashCode() => HashCode.Combine(
            ProcessId, Adapter, EngineIndex,
            StringComparer.OrdinalIgnoreCase.GetHashCode(EngineType));
    }

    private static Dictionary<GpuAdapterKey, long> ByAdapter(
        IReadOnlyList<GpuMemoryReading> readings)
    {
        var byAdapter = new Dictionary<GpuAdapterKey, long>();
        foreach (var reading in readings)
        {
            // As with the engines, a repeated instance is one figure.
            byAdapter[reading.Adapter] = byAdapter.TryGetValue(reading.Adapter, out var held)
                ? Math.Max(held, reading.Bytes)
                : reading.Bytes;
        }

        return byAdapter;
    }

    /// <summary>One memory pool made trustworthy: no pool, no total; a
    /// negative used figure is none; and used past the total is two
    /// sources disagreeing, so neither is shown.</summary>
    private static (long? Used, long? Total) Pool(long? used, long? total)
    {
        var cleanUsed = used is >= 0 ? used : null;
        var cleanTotal = total is > 0 ? total : null;
        return cleanUsed is { } u && cleanTotal is { } t && u > t
            ? (null, null)
            : (cleanUsed, cleanTotal);
    }
}

/// <summary>
/// Which GPU the panel shows, sticky on purpose. A hybrid laptop's
/// integrated GPU is a little busy all day and its discrete one wakes
/// for a game; following the busiest adapter every second would flap
/// between them whenever the two are close, and the history graph would
/// be two GPUs' minutes stitched together. So the shown adapter keeps
/// the panel until another is clearly doing the work: at least
/// <see cref="SwitchMargin"/> points busier for
/// <see cref="SwitchSamples"/> readings in a row, or
/// <see cref="ImmediateMargin"/> points busier at once, which is a game
/// starting. The shown adapter disappearing — an eGPU unplugged, a
/// driver gone — switches immediately, because there is nothing to be
/// sticky to. The first reading, and every tie, goes to the busiest,
/// then the larger dedicated pool, then DXGI's own order. A change is
/// reported so the caller can clear the history before the new
/// adapter's first sample lands in it.
/// </summary>
public sealed class GpuAdapterSelector
{
    public const double SwitchMargin = 10;
    public const double ImmediateMargin = 25;
    public const int SwitchSamples = 2;

    private GpuAdapterKey? _current;
    private GpuAdapterKey? _challenger;
    private int _challengerSamples;

    public (GpuAdapterReading? Selected, bool Changed) Select(
        IReadOnlyList<GpuAdapterReading> adapters)
    {
        if (adapters.Count == 0)
        {
            var changed = _current is not null;
            _current = null;
            Forget();
            return (null, changed);
        }

        var best = adapters
            .OrderByDescending(a => a.UtilizationPercent)
            .ThenByDescending(a => a.DedicatedTotalBytes ?? -1)
            .ThenBy(a => a.CatalogueOrder)
            .ThenBy(a => a.Key.LuidHigh).ThenBy(a => a.Key.LuidLow)
            .ThenBy(a => a.Key.Physical)
            .First();
        var current = adapters.FirstOrDefault(a => a.Key == _current);
        if (current is null)
        {
            _current = best.Key;
            Forget();
            return (best, true);
        }

        if (best.Key == current.Key)
        {
            Forget();
            return (current, false);
        }

        var margin = best.UtilizationPercent - current.UtilizationPercent;
        if (margin < SwitchMargin)
        {
            Forget();
            return (current, false);
        }

        if (margin < ImmediateMargin)
        {
            _challengerSamples = _challenger == best.Key ? _challengerSamples + 1 : 1;
            _challenger = best.Key;
            if (_challengerSamples < SwitchSamples)
            {
                return (current, false);
            }
        }

        _current = best.Key;
        Forget();
        return (best, true);
    }

    /// <summary>Drops the shown adapter with the readings themselves, so
    /// a GPU that comes back after an unavailable stretch starts a fresh
    /// history rather than resuming an old one.</summary>
    public void Reset()
    {
        _current = null;
        Forget();
    }

    private void Forget()
    {
        _challenger = null;
        _challengerSamples = 0;
    }
}
