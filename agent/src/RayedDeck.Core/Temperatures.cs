namespace RayedDeck.Core;

/// <summary>
/// Temperature sanity and matching, pure. The sources themselves are
/// the Windows half's business (see the agent's NVML reader); what
/// lives here is the refusal to show a number that cannot be a
/// component temperature, and which vendor device may speak for the
/// adapter the panel is showing.
///
/// CPU temperature has no trustworthy non-admin source on Windows —
/// the ACPI WMI thermal zones are absent or frozen on most machines
/// and are not the CPU package where they exist, and the real sensors
/// need a kernel driver, elevation or a vendor service this agent
/// will not install — so the wire carries null and the panel says so
/// honestly. The field exists so a future trustworthy source is a
/// value, not a protocol change.
/// </summary>
public static class TemperatureRules
{
    public const double MinimumCelsius = 0;
    public const double MaximumCelsius = 125;

    /// <summary>A temperature inside 0..125 C, rounded to one decimal,
    /// or null. Zero from a vendor library is "no sensor" in practice,
    /// but the contract's bound is 0..125 and a genuinely cold reading
    /// is not this function's to second-guess; the readers drop their
    /// own no-sensor answers before here.</summary>
    public static double? Sane(double? celsius) =>
        celsius is { } value && double.IsFinite(value)
        && value >= MinimumCelsius && value <= MaximumCelsius
            ? Math.Round(value, 1)
            : null;

    /// <summary>NVML's whole degrees Celsius, sanity-checked. NVML
    /// reports the GPU die sensor; an answer past the bound is a
    /// driver gone wrong, not a hot GPU.</summary>
    public static double? FromNvml(uint celsius) => Sane(celsius);

    /// <summary>
    /// Which NVML device may speak for the shown adapter, by name, or
    /// null. An exact name match (case and spacing aside) wins; a name
    /// one side spells with extra words still matches when one contains
    /// the other and only one device does; and a single NVML device may
    /// speak for an adapter whose DXGI name is plainly an NVIDIA one.
    /// Anything ambiguous — two identical cards, an integrated GPU
    /// shown beside an NVIDIA one, no name at all — is no temperature
    /// rather than the wrong GPU's.
    /// </summary>
    public static int? MatchNvmlDevice(string? adapterName, IReadOnlyList<string> deviceNames)
    {
        if (string.IsNullOrWhiteSpace(adapterName) || deviceNames.Count == 0)
        {
            return null;
        }

        var wanted = Normalise(adapterName);
        var exact = deviceNames
            .Select((name, index) => (Name: Normalise(name), Index: index))
            .Where(d => d.Name == wanted)
            .ToList();
        if (exact.Count == 1)
        {
            return exact[0].Index;
        }

        if (exact.Count > 1)
        {
            return null; // Two of the same card: which one is shown is unknowable here.
        }

        var containing = deviceNames
            .Select((name, index) => (Name: Normalise(name), Index: index))
            .Where(d => d.Name.Length > 0
                && (wanted.Contains(d.Name, StringComparison.Ordinal)
                    || d.Name.Contains(wanted, StringComparison.Ordinal)))
            .ToList();
        if (containing.Count == 1)
        {
            return containing[0].Index;
        }

        return deviceNames.Count == 1 && LooksNvidia(adapterName) ? 0 : null;
    }

    public static bool LooksNvidia(string? name) =>
        name is not null && new[] { "NVIDIA", "GEFORCE", "QUADRO", "TESLA", "RTX", "GTX" }
            .Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static string Normalise(string name) =>
        string.Join(' ', name.ToUpperInvariant()
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>How a bounded stop ended.</summary>
public enum ShutdownOutcome
{
    Completed,
    TimedOut,
    Failed,
}

/// <summary>
/// Quitting, coordinated: begun once however many doors ask (tray,
/// window, --quit, session ending), and the server stop bounded so a
/// host that will not finish — a phone holding a connection open, a
/// sampler mid-call into a driver — can never leave a headless process
/// behind for Task Manager to find. Pure timing logic, tested without
/// a window or a server; the program owns what a timeout then does
/// (exit anyway, said in the log), because the stores are written as
/// they change and there is no unsaved state a longer wait would save.
/// </summary>
public sealed class ShutdownCoordinator
{
    private int _begun;

    public bool Begun => Volatile.Read(ref _begun) != 0;

    /// <summary>True only for the first caller, from any thread.</summary>
    public bool TryBegin() => Interlocked.Exchange(ref _begun, 1) == 0;

    /// <summary>
    /// Runs a stop on a thread-pool thread — never the caller's, so a
    /// WPF dispatcher that has already shut down cannot strand its
    /// continuations — and waits at most <paramref name="timeout"/>.
    /// A stop that throws is Failed, not an exception out of quitting.
    /// </summary>
    public static async Task<ShutdownOutcome> StopBoundedAsync(
        Func<Task> stop, TimeSpan timeout)
    {
        try
        {
            await Task.Run(stop).WaitAsync(timeout).ConfigureAwait(false);
            return ShutdownOutcome.Completed;
        }
        catch (TimeoutException)
        {
            return ShutdownOutcome.TimedOut;
        }
        catch (Exception)
        {
            return ShutdownOutcome.Failed;
        }
    }
}

