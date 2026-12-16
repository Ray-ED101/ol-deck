namespace RayedDeck.Core;

/// <summary>
/// The processor's name in the panel's words.
///
/// Windows names it once, in the registry's own processor description
/// — "AMD Ryzen 5 5600 6-Core Processor", "12th Gen Intel(R)
/// Core(TM) i5-12400F" — and that name is what the CPU cards should
/// say instead of a generic "Processor". Cleaning is deliberately
/// small and safe: the "(R)" and "(TM)" trademark marks a person
/// never says out loud come out, a trailing clock the name sometimes
/// carries after an "@" stays (it is part of what Windows calls it),
/// and everything else goes through the one display-name cleaner, so
/// control characters, doubled spaces and an unbounded string can
/// never reach the wire. Nothing is shortened by guessing which words
/// matter — the phone truncates gracefully where a tile is narrow —
/// and a PC where Windows gives no name answers null, never a model
/// nobody measured.
/// </summary>
public static class HardwareNames
{
    public const int MaxCpuNameLength = 96;

    public static string? CleanCpuName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var withoutMarks = raw
            .Replace("(R)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("®", string.Empty)
            .Replace("™", string.Empty);
        return Validation.CleanDisplayName(withoutMarks, MaxCpuNameLength);
    }
}
