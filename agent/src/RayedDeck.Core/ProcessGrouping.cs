namespace RayedDeck.Core;

/// <summary>
/// Turns one row per sampled process into one row per app, the way Task
/// Manager presents browsers and other multi-process apps instead of
/// repeating chrome and brave down the list. Pure logic, kept out of the
/// Windows sampler: the sampler still works out each process's CPU delta
/// per PID, and only the resulting percents and memory are grouped here.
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
    public static IReadOnlyList<ProcessState> TopByApp(IEnumerable<ProcessState> sampled, int count)
    {
        if (count <= 0)
        {
            return [];
        }

        return sampled
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ProcessState(
                DisplayName(group),
                Math.Round(CpuMath.ClampPercent(group.Sum(p => CpuMath.ClampPercent(p.CpuPercent))), 1),
                group.Sum(p => Math.Max(0, p.MemoryBytes))))
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.MemoryBytes)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// The most common original casing in the group, so the panel shows the
    /// name as Windows usually spells it. GroupBy keeps first-appearance
    /// order and OrderByDescending is stable, so a tie keeps the casing
    /// seen first.
    /// </summary>
    private static string DisplayName(IEnumerable<ProcessState> group) =>
        group
            .GroupBy(p => p.Name, StringComparer.Ordinal)
            .OrderByDescending(casing => casing.Count())
            .First().Key;
}
