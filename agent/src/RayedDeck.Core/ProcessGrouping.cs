namespace RayedDeck.Core;

/// <summary>One sampled process, with the id that joins it to a GPU
/// engine reading. The id exists only inside the agent; the grouped
/// <see cref="ProcessState"/> the phone sees has no place for it.</summary>
public sealed record ProcessSample(
    int ProcessId, string Name, double CpuPercent, long MemoryBytes);

/// <summary>
/// Turns one row per sampled process into one row per app, the way Task
/// Manager presents browsers and other multi-process apps instead of
/// repeating chrome and brave down the list, and ranks those rows by CPU,
/// by memory or by GPU. Pure logic, kept out of the Windows sampler: the
/// sampler still works out each process's CPU delta per PID, and only the
/// resulting percents and memory are grouped here.
/// </summary>
public static class ProcessGrouping
{
    /// <summary>
    /// Sums every sampled process with the same name (case-insensitive)
    /// before ranking, so an app spread over many small processes can
    /// outrank a single larger one, then returns the top
    /// <paramref name="count"/> apps by CPU, then memory, then name.
    /// Grouping first is the whole point: merging only the rows that
    /// already made the list would undercount every multi-process app.
    /// Until the first CPU delta exists every percent is 0, so the memory
    /// tie-break ranks that first list by grouped memory. Percents are
    /// summed unrounded, clamped to 100 and rounded to one decimal, so
    /// many sub-0.1% helpers still add up instead of vanishing one by one.
    /// </summary>
    public static IReadOnlyList<ProcessState> TopByApp(IEnumerable<ProcessState> sampled, int count) =>
        count <= 0 ? [] : ByCpu(Group(Plain(sampled), null), count);

    /// <summary>
    /// The CPU and memory rankings of one sample with no GPU readings:
    /// the GPU list and every row's GPU percent are null, because not
    /// measured is not zero.
    /// </summary>
    public static ProcessRankings Rankings(IEnumerable<ProcessState> sampled, int count) =>
        Rankings(Plain(sampled), null, count);

    /// <summary>
    /// Every ranking of one sample: the top <paramref name="count"/> apps
    /// by CPU, the top <paramref name="count"/> by summed memory, and —
    /// when <paramref name="gpu"/> holds a valid engine reading — the top
    /// <paramref name="count"/> by GPU use on the adapter it names. The
    /// sample is grouped once and the lists are orderings of those same
    /// rows, so an app in any of them carries identical numbers, and a
    /// quiet app holding a great deal of memory can top the memory list
    /// without ever making the CPU one. Names are unique after grouping,
    /// so the name tie-break makes every order fully deterministic.
    ///
    /// The GPU join is by process id into this sample, and only into it:
    /// an engine instance for a process the sampler could not read CPU
    /// and memory for — a protected one, or one that closed between the
    /// two readings of the same tick — makes no row, because a row needs
    /// all its numbers and none of them may be invented. That is the same
    /// boundary the CPU and memory lists have always had, and it is why
    /// the apps are not promised to add up to the adapter's figure, which
    /// counts every process Windows reports.
    /// </summary>
    public static ProcessRankings Rankings(
        IReadOnlyList<ProcessSample> sampled, GpuProcessReadings? gpu, int count)
    {
        if (count <= 0)
        {
            return new ProcessRankings([], [], gpu is null ? null : []);
        }

        var grouped = Group(sampled, gpu);
        return new ProcessRankings(
            ByCpu(grouped, count),
            grouped
                .OrderByDescending(p => p.MemoryBytes)
                .ThenByDescending(p => p.CpuPercent)
                .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Take(count)
                .ToList(),
            gpu is null
                ? null
                : grouped
                    .OrderByDescending(p => p.GpuPercent ?? 0)
                    .ThenByDescending(p => p.CpuPercent)
                    .ThenByDescending(p => p.MemoryBytes)
                    .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(count)
                    .ToList());
    }

    /// <summary>Rows with no process ids and no GPU readings to join, for
    /// the plain CPU and memory shapes. The id is 0, which no engine
    /// instance can name.</summary>
    private static List<ProcessSample> Plain(IEnumerable<ProcessState> sampled) =>
        sampled.Select(p => new ProcessSample(0, p.Name, p.CpuPercent, p.MemoryBytes)).ToList();

    private static List<ProcessState> Group(
        IReadOnlyList<ProcessSample> sampled, GpuProcessReadings? gpu)
    {
        // The engine list is deduped and split by process once for this
        // sample, not once per app (see GpuAggregation.EnginesByProcess).
        var byProcess = gpu is null ? null : GpuAggregation.EnginesByProcess(gpu);
        return sampled
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProcessState(
                DisplayName(group),
                Math.Round(CpuMath.ClampPercent(group.Sum(p => CpuMath.ClampPercent(p.CpuPercent))), 1),
                group.Sum(p => Math.Max(0, p.MemoryBytes)),
                byProcess is null
                    ? null
                    : GpuAggregation.AppPercent(
                        byProcess, group.Select(p => p.ProcessId).ToHashSet())))
            .ToList();
    }

    private static IReadOnlyList<ProcessState> ByCpu(List<ProcessState> grouped, int count) =>
        grouped
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.MemoryBytes)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();

    /// <summary>
    /// The most common original casing in the group, so the panel shows the
    /// name as Windows usually spells it. GroupBy keeps first-appearance
    /// order and OrderByDescending is stable, so a tie keeps the casing
    /// seen first.
    /// </summary>
    private static string DisplayName(IEnumerable<ProcessSample> group) =>
        group
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .OrderByDescending(casing => casing.Count())
            .First().Key;
}
