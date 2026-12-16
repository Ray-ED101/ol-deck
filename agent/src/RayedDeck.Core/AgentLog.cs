using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RayedDeck.Core;

public enum AgentLogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// A small rotating log under the agent's data folder, so "it did not
/// pair last night" has something to look at besides memory.
///
/// Two bounds, both hard: one file never grows past
/// <see cref="DefaultMaxBytes"/> and only <see cref="DefaultMaxFiles"/>
/// files are kept, the oldest going away at rotation. Routine polls are
/// never logged at all — only starts, stops, pairing outcomes, setup
/// warnings and failures — so the log is a short history, not a firehose.
///
/// Nothing secret or personal is ever handed to this class by its
/// callers: no pairing codes, tokens, authorization headers, media
/// titles or artists, device names, or custom app paths or labels, only
/// fixed event names with counts, versions and outcomes. The redaction
/// in <see cref="Redact"/> is a second line of defence for a future
/// caller who forgets, not the reason the log is safe. A failure to log
/// is always swallowed: diagnostics must never take the agent down.
/// </summary>
public sealed partial class AgentLog
{
    public const long DefaultMaxBytes = 256 * 1024;
    public const int DefaultMaxFiles = 3;

    /// <summary>One event is one short line, whatever a caller passes.</summary>
    public const int MaxDetailLength = 200;

    private readonly object _gate = new();
    private readonly string _directory;
    private readonly long _maxBytes;
    private readonly int _maxFiles;
    private readonly Func<DateTimeOffset> _clock;

    /// <param name="clock">A parameter so tests can pin the timestamps.</param>
    public AgentLog(
        string directory,
        long maxBytes = DefaultMaxBytes,
        int maxFiles = DefaultMaxFiles,
        Func<DateTimeOffset>? clock = null)
    {
        _directory = directory;
        _maxBytes = Math.Max(512, maxBytes);
        _maxFiles = Math.Max(1, maxFiles);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private string CurrentPath => Path.Combine(_directory, "agent.log");

    private string RotatedPath(int index) => Path.Combine(_directory, $"agent.{index}.log");

    /// <summary>Appends one event. The name is a fixed word from the
    /// agent's own code ("agent-started", "custom-app-launch-failed");
    /// anything shaped unlike one is replaced rather than written. The
    /// detail, when there is one, is a count, a version or an outcome,
    /// and is redacted and capped on the way in regardless.</summary>
    public void Write(AgentLogLevel level, string eventName, string? detail = null)
    {
        try
        {
            var name = EventName().IsMatch(eventName ?? string.Empty) ? eventName : "event";
            var cleaned = Redact(detail);
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{_clock().ToUniversalTime():yyyy-MM-ddTHH:mm:ssZ} {level.ToString().ToLowerInvariant()} {name}")
                + (cleaned.Length == 0 ? string.Empty : " " + cleaned)
                + "\n";
            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                RotateIfNeededLocked(Encoding.UTF8.GetByteCount(line));
                File.AppendAllText(CurrentPath, line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            // A full disk or a locked folder costs the log line, never
            // the thing the line was about.
        }
    }

    /// <summary>The most recent lines, oldest first, for the diagnostics
    /// the user can copy. Bounded twice — lines and characters — and
    /// empty when there is no log to read.</summary>
    public IReadOnlyList<string> RecentLines(int maxLines = 80)
    {
        try
        {
            lock (_gate)
            {
                var lines = new List<string>();
                // Rotated files first, oldest kept to newest, so a
                // rotation a minute ago does not blank the history.
                for (var index = _maxFiles - 1; index >= 1; index--)
                {
                    AddLines(RotatedPath(index), lines);
                }

                AddLines(CurrentPath, lines);
                return lines.TakeLast(Math.Max(0, maxLines)).ToList();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    private static void AddLines(string path, List<string> lines)
    {
        if (File.Exists(path))
        {
            lines.AddRange(File.ReadLines(path)
                .Where(line => line.Length > 0)
                .Select(line => line.Length <= 512 ? line : line[..512]));
        }
    }

    private void RotateIfNeededLocked(int incomingBytes)
    {
        if (!File.Exists(CurrentPath)
            || new FileInfo(CurrentPath).Length + incomingBytes <= _maxBytes)
        {
            return;
        }

        if (_maxFiles == 1)
        {
            File.Delete(CurrentPath);
            return;
        }

        // The oldest goes, each other file takes the next name, and the
        // current log becomes agent.1.log. Nothing is ever renamed over
        // a file that still has somewhere to go.
        File.Delete(RotatedPath(_maxFiles - 1));
        for (var index = _maxFiles - 2; index >= 1; index--)
        {
            if (File.Exists(RotatedPath(index)))
            {
                File.Move(RotatedPath(index), RotatedPath(index + 1));
            }
        }

        File.Move(CurrentPath, RotatedPath(1));
    }

    /// <summary>
    /// One line, capped, with anything secret-shaped replaced: bearer
    /// credentials and named secrets, Windows and UNC paths, long
    /// token-or-id shaped runs, and a standalone six-digit number, which
    /// is the shape of a pairing code. Counts, ports and versions pass
    /// through, because those are what details are for. Callers never
    /// pass the real thing in the first place; this exists so one
    /// careless future detail cannot put it on disk.
    /// </summary>
    public static string Redact(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return string.Empty;
        }

        var line = string.Join(" ", detail.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        line = NamedTrack().Replace(line, "$1=[redacted]");
        line = NamedSecret().Replace(line, "$1=[redacted]");
        line = Bearer().Replace(line, "[redacted]");
        line = WindowsPath().Replace(line, "[path]");
        line = TokenShaped().Replace(line, "[redacted]");
        line = PairingCodeShaped().Replace(line, "[redacted]");
        return line.Length <= MaxDetailLength ? line : line[..MaxDetailLength].TrimEnd();
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,63}$")]
    private static partial Regex EventName();

    // A track named as one. A title or artist can hold spaces, so it
    // takes the rest of the line with it.
    [GeneratedRegex(@"\b(title|artist)\s*[:=].*", RegexOptions.IgnoreCase)]
    private static partial Regex NamedTrack();

    // A secret named as one, to the end of its value: token=..., code: ...
    [GeneratedRegex(
        @"\b(token|code|password|authorization|secret|path)\s*[:=]\s*\S+",
        RegexOptions.IgnoreCase)]
    private static partial Regex NamedSecret();

    [GeneratedRegex(@"\bBearer\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Bearer();

    // A path can hold spaces ("Program Files"), so it takes the rest of
    // the line: over-redacting a careless detail is the safe direction.
    [GeneratedRegex(@"(?:[A-Za-z]:\\|\\\\)[^""']*")]
    private static partial Regex WindowsPath();

    // 32 or more token characters in a row: a bearer token, a hash, an
    // opaque id. Ordinary words, versions and counts are far shorter.
    [GeneratedRegex(@"[A-Za-z0-9_-]{32,}")]
    private static partial Regex TokenShaped();

    [GeneratedRegex(@"\b\d{6}\b")]
    private static partial Regex PairingCodeShaped();
}

/// <summary>What the diagnostics report may contain, and by construction
/// all it may contain: versions, counts and states. There is no field
/// here for an address, a PC or device name, a code, a token, a track or
/// an app, so the text the user copies cannot carry one.</summary>
public sealed record AgentDiagnostics(
    string Version,
    string OperatingSystem,
    string Architecture,
    int Port,
    long UptimeSeconds,
    int PairedDeviceCount,
    int CustomAppCount,
    bool AutoStartEnabled,
    NetworkCategory NetworkCategory,
    IReadOnlyList<string> RecentLogLines,
    LiveDiagnostics? Live = null)
{
    /// <summary>The report as plain text for the clipboard. The two
    /// strings Windows supplied are redacted and flattened like a log
    /// detail, and the log lines are already bounded and redacted.</summary>
    public string Format()
    {
        var lines = new List<string>
        {
            "ol-DeckAgent diagnostics",
            $"Version: {AgentLog.Redact(Version)}",
            $"Windows: {AgentLog.Redact(OperatingSystem)} ({AgentLog.Redact(Architecture)})",
            $"Port: {Port}",
            $"Agent uptime: {UptimeSeconds} seconds",
            $"Paired devices: {PairedDeviceCount}",
            $"PC apps: {CustomAppCount}",
            $"Start with Windows: {(AutoStartEnabled ? "on" : "off")}",
            $"Network category: {NetworkCategory}",
        };
        // Always, log or no log: the mode, the latest recording
        // reading, the last close and the slow summary are the lines
        // a report is copied for, and the real PC's log had lost
        // every one of them to slow warnings.
        lines.AddRange(DiagnosticsState.FormatLines(Live));
        lines.AddRange(
        [
            string.Empty,
            "Recent log (no codes, tokens, titles or paths are ever logged):",
        ]);
        lines.AddRange(RecentLogLines.Count == 0 ? ["(empty)"] : RecentLogLines);
        return string.Join("\n", lines);
    }
}
