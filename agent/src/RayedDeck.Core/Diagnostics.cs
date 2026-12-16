using System.Globalization;

namespace RayedDeck.Core;

/// <summary>The latest recording reading whole: the answer, the fixed
/// category word and every signal behind it, so copied diagnostics
/// can say what Windows showed even where the log line for it has
/// rotated or been pushed out of the recent lines. Fixed words,
/// figures and times only — no folder, clip name or process id has a
/// field here.</summary>
public sealed record RecordingDiagnostic(
    DateTimeOffset At,
    bool? Active,
    string State,
    bool? ServiceRunning,
    bool? ClipGrowing,
    double? EncodePercent,
    double? WriteBytesPerSecond,
    bool? BackgroundEnabled,
    CaptureProcesses? Processes = null,
    bool? CaptureDisabled = null,
    bool? CapturesFolderPresent = null,
    string? Foreground = null);

/// <summary>The last graceful close this run, as Windows answered it:
/// the outcome, its own error and reason, how many windows were asked
/// and the target's integrity. No app, path, process id or handle.</summary>
public sealed record AppCloseDiagnostic(
    DateTimeOffset At,
    string State,
    int Error,
    string Reason,
    int Windows,
    string TargetIntegrity);

/// <summary>One section's slow readings since the agent started: how
/// often it was timed, how often it took a tenth of a second or more
/// of wall time, its worst and its latest slow reading. Wall time,
/// said plainly wherever this is shown: a monitor slow to answer
/// DDC/CI or a broker slow to reply waits without burning a core, so
/// this names where to look, never a CPU figure.</summary>
public sealed record SlowSection(
    string Section,
    long Calls,
    long SlowCalls,
    long MaxMilliseconds,
    long LastSlowMilliseconds,
    DateTimeOffset LastSlowAt);

/// <summary>What the diagnostics report always carries beside the
/// counts and the recent log: the serving agent's mode and integrity,
/// the latest recording reading, the last app close (or none) and
/// the slow-section summary. Kept in memory rather than dug out of
/// the log, because the real PC proved the log cannot be trusted to
/// still hold them: a slow-section line a minute a section pushed
/// agent-started, the recording state and the close out of the copied
/// lines entirely.</summary>
public sealed record LiveDiagnostics(
    string Mode,
    string Integrity,
    DateTimeOffset TakenAt,
    RecordingDiagnostic? Recording,
    AppCloseDiagnostic? LastClose,
    IReadOnlyList<SlowSection> SlowSections);

/// <summary>
/// The live diagnostics, gathered as the agent works.
///
/// Slow sections are counted here instead of logged one by one. The
/// old rule — at most one warning a minute a section — sounded
/// throttled and was not: a dozen sections on a saturated PC is a
/// dozen lines a minute, and the copied diagnostics' eighty lines
/// were all slow warnings inside ten minutes, with the start, the
/// recording state and the app close gone. Now every timed section
/// is counted, the report carries the summary whole, and the log
/// gets at most one summary line in ten minutes however many
/// sections are slow. Nothing is sampled less often for this: the
/// timings are the readings the agent already took.
/// </summary>
public sealed class DiagnosticsState
{
    /// <summary>A section eating a tenth of a second of wall time.</summary>
    public static readonly TimeSpan SlowFloor = TimeSpan.FromMilliseconds(100);

    /// <summary>The most often the log hears about slow sections, in
    /// total, not a section.</summary>
    public static readonly TimeSpan SummaryEvery = TimeSpan.FromMinutes(10);

    private sealed class Section
    {
        public long Calls;
        public long SlowCalls;
        public long MaxMilliseconds;
        public long LastSlowMilliseconds;
        public DateTimeOffset LastSlowAt;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Section> _sections = new(StringComparer.Ordinal);
    private RecordingDiagnostic? _recording;
    private AppCloseDiagnostic? _lastClose;
    private DateTimeOffset? _nextSummaryAt;
    private bool _slowSinceSummary;

    public void NoteRecording(RecordingDiagnostic recording)
    {
        lock (_gate)
        {
            _recording = recording;
        }
    }

    public void NoteClose(AppCloseDiagnostic close)
    {
        lock (_gate)
        {
            _lastClose = close;
        }
    }

    /// <summary>One timed section, fast or slow. Returns the log
    /// summary's detail where one is due — at most once in
    /// <see cref="SummaryEvery"/>, and only where something was
    /// actually slow since the last — and null the rest of the time,
    /// which is nearly always. The section name is a fixed word from
    /// the agent's own code; anything shaped unlike one is replaced
    /// rather than kept, as the log does with its event names.</summary>
    public string? NoteSection(string section, TimeSpan elapsed, DateTimeOffset now)
    {
        var name = section is { Length: > 0 and <= 32 }
                && section.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            ? section
            : "section";
        lock (_gate)
        {
            _nextSummaryAt ??= now + SummaryEvery;
            if (!_sections.TryGetValue(name, out var held))
            {
                _sections[name] = held = new Section();
            }

            held.Calls++;
            if (elapsed >= SlowFloor)
            {
                var milliseconds = (long)elapsed.TotalMilliseconds;
                held.SlowCalls++;
                held.MaxMilliseconds = Math.Max(held.MaxMilliseconds, milliseconds);
                held.LastSlowMilliseconds = milliseconds;
                held.LastSlowAt = now;
                _slowSinceSummary = true;
            }

            if (now < _nextSummaryAt)
            {
                return null;
            }

            _nextSummaryAt = now + SummaryEvery;
            if (!_slowSinceSummary)
            {
                return null;
            }

            _slowSinceSummary = false;
            // The worst few by their worst reading, since the start:
            // one short line a log detail can hold whole, where the
            // report itself carries every section.
            var slow = SlowLocked();
            var worst = slow.Take(3).Select(s => string.Create(
                CultureInfo.InvariantCulture,
                $"{s.Section}:max{s.MaxMilliseconds}ms x{s.SlowCalls}"));
            return $"sections={slow.Count} since-start " + string.Join(" ", worst);
        }
    }

    /// <summary>The live half of one report, taken whole so the mode,
    /// the recording, the close and the summary were all true at the
    /// same moment.</summary>
    public LiveDiagnostics Snapshot(string mode, string integrity, DateTimeOffset now)
    {
        lock (_gate)
        {
            return new LiveDiagnostics(
                mode, integrity, now, _recording, _lastClose, SlowLocked());
        }
    }

    // Slow sections alone, worst reading first, ties by name so the
    // order is the same every report.
    private List<SlowSection> SlowLocked() =>
        _sections
            .Where(entry => entry.Value.SlowCalls > 0)
            .Select(entry => new SlowSection(
                entry.Key, entry.Value.Calls, entry.Value.SlowCalls,
                entry.Value.MaxMilliseconds, entry.Value.LastSlowMilliseconds,
                entry.Value.LastSlowAt))
            .OrderByDescending(s => s.MaxMilliseconds)
            .ThenBy(s => s.Section, StringComparer.Ordinal)
            .ToList();

    /// <summary>The live lines of the report, always all of them: a
    /// recording never read and a close never attempted say so,
    /// rather than leaving a reader to wonder whether the line is
    /// missing or the thing never happened.</summary>
    public static IReadOnlyList<string> FormatLines(LiveDiagnostics? live)
    {
        if (live is null)
        {
            return
            [
                "Agent mode: unknown",
                "Recording: unknown (no reading in this report)",
                "Last app close: none this run",
                "Slow sections: none recorded",
            ];
        }

        var lines = new List<string>
        {
            $"Agent mode: {AgentLog.Redact(live.Mode)} "
                + $"(integrity {AgentLog.Redact(live.Integrity)}; this is the "
                + "copy already serving — starting another copy, as "
                + "administrator or not, does not replace it)",
            RecordingLine(live),
            CloseLine(live),
        };
        if (live.SlowSections.Count == 0)
        {
            lines.Add("Slow sections: none at or over 100ms since start");
            return lines;
        }

        lines.Add("Slow sections (wall time at or over 100ms since start; "
            + "waiting on a monitor, a broker or WMI is wall time, not CPU):");
        lines.AddRange(live.SlowSections.Select(s =>
            $"- {AgentLog.Redact(s.Section)}: {s.SlowCalls} of {s.Calls} slow, "
            + $"max {s.MaxMilliseconds}ms, last {s.LastSlowMilliseconds}ms "
            + $"{Ago(live.TakenAt, s.LastSlowAt)}"));
        return lines;
    }

    private static string RecordingLine(LiveDiagnostics live)
    {
        if (live.Recording is not { } recording)
        {
            return "Recording: unknown (no reading taken this run yet)";
        }

        var answer = recording.Active switch
        {
            true => "recording",
            false => "not recording",
            null => "unknown",
        };
        return $"Recording: {answer} ({AgentLog.Redact(recording.State)}; "
            + $"service {Word(recording.ServiceRunning, "running", "not running")}, "
            + $"encode {Figure(recording.EncodePercent, "0.0")}%, "
            + $"write {Figure(recording.WriteBytesPerSecond / 1024, "0")} KiB/s, "
            + $"clip {Word(recording.ClipGrowing, "growing", "still")}, "
            + $"background {Word(recording.BackgroundEnabled, "on", "off")}, "
            // What a service-not-running line used to leave unknowable:
            // which of Game Bar's processes were there at all, whether
            // a setting already forbids capture, whether Captures
            // exists to grow a clip in, and whether the thing in front
            // was a desktop Game Bar refuses to record. Fixed names
            // and categories only, as everywhere here.
            + $"processes {recording.Processes?.Words() ?? "unknown"}, "
            + "capture setting "
            + $"{Word(recording.CaptureDisabled, "disabled", "not disabled")}, "
            + "Captures folder "
            + $"{Word(recording.CapturesFolderPresent, "present", "absent")}, "
            + $"foreground {ScreenRecordingRules.KnownForeground(recording.Foreground)}; "
            + $"read {Ago(live.TakenAt, recording.At)})";
    }

    private static string CloseLine(LiveDiagnostics live)
    {
        if (live.LastClose is not { } close)
        {
            return "Last app close: none this run";
        }

        var line = $"Last app close: {AgentLog.Redact(close.State)} "
            + $"error={close.Error} reason={AgentLog.Redact(close.Reason)} "
            + $"windows={close.Windows} "
            + $"target-integrity={AgentLog.Redact(close.TargetIntegrity)} "
            + $"({Ago(live.TakenAt, close.At)})";
        // The proven real-PC case, said whole: Task Manager runs at
        // high integrity, the serving agent was medium, and Windows'
        // UIPI refuses the message with error 5 however politely it
        // is asked. No non-admin mechanism crosses that, and nothing
        // here force-kills; the answer is the Admin agent, reached by
        // quitting this copy first.
        return close.Reason == "higher-integrity"
            ? line + " — Windows will not let a non-admin agent close a "
                + "higher-integrity program (Task Manager is one). Quit "
                + "this agent first, then start the Admin agent; starting "
                + "it while this copy serves changes nothing."
            : line;
    }

    private static string Ago(DateTimeOffset now, DateTimeOffset at)
    {
        var seconds = Math.Max(0, (long)(now - at).TotalSeconds);
        return seconds < 120
            ? $"{seconds}s ago"
            : $"{seconds / 60}m ago";
    }

    private static string Figure(double? value, string format) =>
        value is { } number && double.IsFinite(number)
            ? number.ToString(format, CultureInfo.InvariantCulture)
            : "unknown";

    private static string Word(bool? value, string yes, string no) =>
        value switch { true => yes, false => no, null => "unknown" };
}
