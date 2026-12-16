using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Whether Game Bar is recording, observed the way Core's
/// <see cref="ScreenRecordingRules"/> lays out: Microsoft gives an
/// unpackaged desktop program no recording state, and the first
/// attempt — asking the Restart Manager whether the per-user
/// capture service held a Captures MP4 — never lit on the real PC
/// while a recording ran. So this watches what a recording cannot
/// help doing instead: the capture service in this session encoding
/// video on the GPU (the sampler's own engine reading, never a
/// counter collection of this reading's), that service writing at a
/// video rate (its documented I/O counters between readings), a
/// Captures MP4 growing between readings, and the background
/// "record what happened" setting that decides whether encoding and
/// writing alone can be a manual clip's.
///
/// Every signal is read every time, whatever is running: gating
/// them all on bcastdvr.exe is what left the real PC's diagnostics
/// saying only "service-not-running", encode, writes, clip and
/// background all unknown, 0, 3 and 7 seconds after the shortcut
/// twice — no way to tell a desktop in front, Game Bar turned off,
/// a shortcut Windows ignored and a recorder under another of Game
/// Bar's names apart, and a clip baseline thrown away each reading
/// besides. So one process snapshot names which of Game Bar's
/// processes are here, the attributable ones' encode and writes are
/// measured, and the clip, the settings and a fixed foreground
/// category are read regardless. Cheap still, because a state poll
/// asks it: one reading shared for two seconds, one snapshot rather
/// than a search a name, at most the newest clips Core allows
/// measured, and no Restart Manager at all — its handle walk every
/// two seconds was a pathology as well as a failed premise.
/// Fault-isolated the same way: a signal Windows will not give is a
/// null in the evidence, never a blank poll and never a zero. The
/// log gets a fixed category word when the reading changes, with
/// the observed encode and write figures beside it so a PC this
/// cannot prove can say what it saw — no folder, no clip's name, no
/// process id. A tap this panel sent is never evidence here, so
/// Win+Alt+R at the keyboard is seen exactly as the tile's own tap
/// is.
/// </summary>
internal sealed class GameBarRecording
{
    private readonly AgentLog _log;
    private readonly SystemSampler _sampler;
    private readonly DiagnosticsState _diagnostics;
    private readonly CachedReading<RecordingReading> _reading;
    private string? _lastDiagnostic;
    private int _followUp;

    // One reading at a time however it was asked for: the poll's
    // cache and a command follow-up share the baselines below.
    private readonly object _readGate = new();

    // This session, read once: it cannot change while the agent
    // runs, and asking Windows for the current process again every
    // reading (undisposed, as it was) was work for an answer held.
    private static readonly int Session = CurrentSession();

    private static int CurrentSession()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    // The last reading's baselines, replaced whole by each reading:
    // the service's write counters by process, when they were read,
    // and the measured clips' lengths. The cache's lock is the only
    // thread these are ever touched on.
    private IReadOnlyDictionary<int, ulong> _writes =
        new Dictionary<int, ulong>();
    private long _writesAt;
    private IReadOnlyDictionary<string, long>? _clips;
    private long _clipsAt;

    public GameBarRecording(
        AgentLog log, SystemSampler sampler, DiagnosticsState diagnostics)
    {
        _log = log;
        _sampler = sampler;
        _diagnostics = diagnostics;
        _reading = new CachedReading<RecordingReading>(TimeSpan.FromSeconds(2), Read);
    }

    /// <summary>The recording command's state, always named: Active
    /// null is this agent saying it cannot prove either answer.</summary>
    public ScreenRecordingState State() =>
        new(CommandRules.RecordingCommandId, _reading.Get()?.Active);

    /// <summary>After the recording shortcut was sent, the signals
    /// read again on their own — at once for a baseline, then a few
    /// seconds later twice — and each reading logged whether or not
    /// its category changed. The tap is still no evidence at all:
    /// nothing here says a recording started, only what the service,
    /// the encoder, the writes and the clip showed afterwards. The
    /// real PC is why: two recording shortcuts in the copied log and
    /// no recording line anywhere, because an unchanged category
    /// logged nothing and the first line had long been pushed out by
    /// slow warnings, so what Windows showed could not be known. A
    /// newer shortcut supersedes an older follow-up, and the state
    /// poll's own cache is what these readings go through, so a
    /// phone polling sees the same answers.</summary>
    public void ObserveAfterCommand()
    {
        var mine = Interlocked.Increment(ref _followUp);
        _ = Task.Run(async () =>
        {
            foreach (var wait in new[] { 0, 3, 4 })
            {
                if (wait > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(wait))
                        .ConfigureAwait(false);
                }

                if (Volatile.Read(ref _followUp) != mine)
                {
                    return;
                }

                _reading.Invalidate();
                _ = ReadLogged("command");
            }
        });
    }

    private RecordingReading Read() => ReadLogged(null);

    private RecordingReading ReadLogged(string? why)
    {
        lock (_readGate)
        {
            return ReadLocked(why);
        }
    }

    private RecordingReading ReadLocked(string? why)
    {
        RecordingReading reading;
        RecordingEvidence? evidence = null;
        try
        {
            var (processes, attributable, foreground) = ObserveProcesses();
            var (clipGrowing, capturesPresent) = ClipGrowing();
            evidence = new RecordingEvidence(
                ServiceRunning: processes.BroadcastDvr,
                ClipGrowing: clipGrowing,
                // Nobody attributable is a real zero where the GPU
                // counters answered at all, and no writes at all —
                // never the unknowns the old short-circuit reported.
                EncodePercent: _sampler.VideoEncodePercent(attributable),
                WriteBytesPerSecond: WriteRate(attributable),
                BackgroundEnabled: BackgroundEnabled(),
                Processes: processes,
                CaptureDisabled: CaptureDisabled(),
                CapturesFolderPresent: capturesPresent,
                Foreground: foreground);
            reading = ScreenRecordingRules.Evaluate(evidence);
        }
        catch (Exception ex)
        {
            // Named here rather than swallowed by the cache around
            // this: a reading that threw every time used to be a
            // null with no line and no word, indistinguishable from
            // a category that never changed. The type alone, as the
            // sampler's faults are logged.
            reading = new RecordingReading(null, "read-failed");
            _diagnostics.NoteRecording(new RecordingDiagnostic(
                DateTimeOffset.UtcNow, null, reading.Diagnostic,
                null, null, null, null, null));
            if (why is not null || reading.Diagnostic != _lastDiagnostic)
            {
                _lastDiagnostic = reading.Diagnostic;
                _log.Write(AgentLogLevel.Warning, "screen-recording",
                    $"state={reading.Diagnostic} kind={ex.GetType().Name}"
                    + (why is null ? string.Empty : $" why={why}"));
            }

            return reading;
        }

        // Every reading, changed or not: the report carries the
        // latest signals from memory, so they survive the log.
        _diagnostics.NoteRecording(new RecordingDiagnostic(
            DateTimeOffset.UtcNow, reading.Active, reading.Diagnostic,
            evidence.ServiceRunning, evidence.ClipGrowing,
            evidence.EncodePercent, evidence.WriteBytesPerSecond,
            evidence.BackgroundEnabled, evidence.Processes,
            evidence.CaptureDisabled, evidence.CapturesFolderPresent,
            evidence.Foreground));
        if (why is not null || reading.Diagnostic != _lastDiagnostic)
        {
            _lastDiagnostic = reading.Diagnostic;
            _log.Write(AgentLogLevel.Info, "screen-recording",
                $"state={reading.Diagnostic} "
                + $"encode={Figure(evidence.EncodePercent, "0.0")} "
                + $"write-kib-s={Figure(evidence.WriteBytesPerSecond / 1024, "0")} "
                + $"clip={Word(evidence.ClipGrowing, "growing", "still")} "
                + $"background={Word(evidence.BackgroundEnabled, "on", "off")} "
                + $"procs={evidence.Processes?.LogWords() ?? "unknown"} "
                + $"fg={ScreenRecordingRules.KnownForeground(evidence.Foreground)} "
                + $"disabled={Word(evidence.CaptureDisabled, "yes", "no")}"
                + (why is null ? string.Empty : $" why={why}"));
        }

        return reading;
    }

    private static string Figure(double? value, string format) =>
        value is { } number && double.IsFinite(number)
            ? number.ToString(format, CultureInfo.InvariantCulture)
            : "unknown";

    private static string Word(bool? value, string yes, string no) =>
        value switch { true => yes, false => no, null => "unknown" };

    /// <summary>Which of Game Bar's processes are here, the ones a
    /// recording may be attributed to, and what was in front as a
    /// fixed category — all from one process snapshot, because a
    /// search a name walks the whole list a name. This session alone,
    /// except bcastdvr in the service session, which is no other
    /// person's desktop; another person's bcastdvr is reported and
    /// never attributed, and the presence writer is reported and
    /// never attributed either (see Core's
    /// <see cref="CaptureProcesses"/>). The foreground program's name
    /// is read only to be reduced to Core's category here; it is
    /// never kept, logged or reported, and no title is asked for at
    /// all.</summary>
    private static (CaptureProcesses Processes, IReadOnlyList<int> Attributable,
        string Foreground) ObserveProcesses()
    {
        var window = GetForegroundWindow();
        var foregroundId = 0u;
        if (window != IntPtr.Zero)
        {
            _ = GetWindowThreadProcessId(window, out foregroundId);
        }

        bool broadcast = false, otherSession = false, gameBar = false,
            fullTrust = false, presence = false;
        var attributable = new List<int>();
        string? foregroundName = null;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var name = process.ProcessName;
                    if (foregroundId != 0 && process.Id == (int)foregroundId)
                    {
                        foregroundName = name;
                    }

                    // Only Game Bar's own names are asked their session.
                    if (!name.Equals("bcastdvr", StringComparison.OrdinalIgnoreCase)
                        && !name.StartsWith("GameBar", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var session = process.SessionId;
                    if (name.Equals("bcastdvr", StringComparison.OrdinalIgnoreCase))
                    {
                        if (session == Session || session == 0)
                        {
                            broadcast = true;
                            attributable.Add(process.Id);
                        }
                        else
                        {
                            otherSession = true;
                        }
                    }
                    else if (session != Session)
                    {
                        continue;
                    }
                    else if (name.Equals("GameBar", StringComparison.OrdinalIgnoreCase))
                    {
                        gameBar = true;
                        attributable.Add(process.Id);
                    }
                    else if (name.Equals(
                                 "GameBarFTServer", StringComparison.OrdinalIgnoreCase))
                    {
                        fullTrust = true;
                        attributable.Add(process.Id);
                    }
                    else if (name.Equals("GameBarPresenceWriter",
                                 StringComparison.OrdinalIgnoreCase))
                    {
                        presence = true;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException
                                               or System.ComponentModel.Win32Exception)
                {
                    // A process that ended mid-list records nothing.
                }
            }
        }

        return (new CaptureProcesses(
                    broadcast, otherSession, gameBar, fullTrust, presence),
            attributable,
            ScreenRecordingRules.ForegroundWord(
                foregroundName, window != IntPtr.Zero));
    }

    /// <summary>The attributable processes' I/O write rate since
    /// the last reading,
    /// summed over the processes both readings saw, or null where
    /// there is no baseline to divide by — the first reading, a
    /// service restarted between, a gap too long to describe now.
    /// I/O counters count every write the process made, not disk
    /// alone, which is why Core asks a video rate of them and never
    /// reads them by themselves.</summary>
    private double? WriteRate(IReadOnlyList<int> service)
    {
        if (service.Count == 0)
        {
            // Nobody to write is a real zero, and the baseline goes:
            // a process that starts again is a new one. The clips'
            // baseline stays, so growth across an absence is seen.
            _writes = new Dictionary<int, ulong>();
            return 0;
        }

        var now = Stopwatch.GetTimestamp();
        var writes = new Dictionary<int, ulong>();
        foreach (var processId in service)
        {
            if (WrittenBytes(processId) is { } written)
            {
                writes[processId] = written;
            }
        }

        var elapsed = Stopwatch.GetElapsedTime(_writesAt, now);
        var before = _writes;
        _writes = writes;
        _writesAt = now;
        double? rate = null;
        foreach (var (processId, written) in writes)
        {
            if (ScreenRecordingRules.WriteRate(
                    before.TryGetValue(processId, out var start) ? start : null,
                    written, elapsed) is { } one)
            {
                rate = (rate ?? 0) + one;
            }
        }

        return rate;
    }

    /// <summary>One process's I/O write counter, by the documented
    /// query a limited-information handle allows, or null where
    /// Windows will not open or answer it. No administrator rights:
    /// the capture service is this user's own.</summary>
    private static ulong? WrittenBytes(int processId)
    {
        var process = OpenProcess(
            0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)processId);
        if (process == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return GetProcessIoCounters(process, out var counters)
                ? counters.WriteTransferCount
                : null;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>Whether a Captures MP4 is larger than at the last
    /// reading, false where the folder was read and none is, null
    /// where there is no folder to read. A clip is measured through
    /// an open stream where Windows allows one, because a directory
    /// entry's size for a file still being written can lag the file
    /// itself; where the writer shares nothing, the entry is what
    /// there is. Nothing is ever opened for writing, and no lock is
    /// probed: a recording must not notice this panel.</summary>
    private (bool? Growing, bool? FolderPresent) ClipGrowing()
    {
        var (folder, present) = CapturesFolder();
        if (folder is null)
        {
            return (null, present);
        }

        List<string> clips;
        try
        {
            clips = ScreenRecordingRules.ClipsToMeasure(
                new DirectoryInfo(folder).EnumerateFiles("*.mp4")
                    .Select(file => (file.FullName, Math.Max(
                        file.CreationTimeUtc.Ticks, file.LastWriteTimeUtc.Ticks)))
                    .ToList()).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException)
        {
            return (null, true);
        }

        var lengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var clip in clips)
        {
            if (Length(clip) is { } length)
            {
                lengths[clip] = length;
            }
        }

        var now = Stopwatch.GetTimestamp();
        var growing = ScreenRecordingRules.ClipGrew(
            _clips, lengths, Stopwatch.GetElapsedTime(_clipsAt, now));
        _clips = lengths;
        _clipsAt = now;
        return (growing, true);
    }

    private static long? Length(string path)
    {
        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return stream.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                var file = new FileInfo(path);
                return file.Exists ? file.Length : null;
            }
            catch (Exception inner) when (inner is IOException
                                              or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>The "record what happened" setting: on or off where
    /// the value says so, off where there is no value at all —
    /// background recording is off until a person turns it on — and
    /// null where something else lives under that name, because a
    /// setting that cannot be read must not be guessed at. A setting
    /// is all this is; the registry holds no recording state.</summary>
    private static bool? BackgroundEnabled()
    {
        var (value, unreadable) = Dword(Registry.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\GameDVR",
            "HistoricalCaptureEnabled");
        return unreadable ? null : value ?? false;
    }

    /// <summary>Whether capture is explicitly turned off, by any of
    /// the switches Windows keeps for it: the per-user capture and
    /// Game DVR values Settings writes, and the machine policy that
    /// forbids Windows Game Recording outright. Read only, and only
    /// to explain a shortcut that started nothing — this agent never
    /// changes a Windows setting to make its tile work.</summary>
    private static bool? CaptureDisabled()
    {
        var readings = new[]
        {
            Dword(Registry.CurrentUser,
                @"Software\Microsoft\Windows\CurrentVersion\GameDVR",
                "AppCaptureEnabled"),
            Dword(Registry.CurrentUser,
                @"System\GameConfigStore", "GameDVR_Enabled"),
            Dword(Registry.LocalMachine,
                @"Software\Policies\Microsoft\Windows\GameDVR",
                "AllowGameDVR"),
        };
        return ScreenRecordingRules.CaptureSettingDisabled(
            readings.Select(reading => reading.Value).ToList(),
            readings.Any(reading => reading.Unreadable));
    }

    /// <summary>One DWORD setting: its answer where it is there and
    /// really a DWORD, no answer where it is absent (Windows' default
    /// is the caller's to name), and unreadable where something else
    /// lives under that name or the key will not open.</summary>
    private static (bool? Value, bool Unreadable) Dword(
        RegistryKey hive, string path, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            if (key is null
                || !key.GetValueNames().Contains(
                    name, StringComparer.OrdinalIgnoreCase))
            {
                return (null, false);
            }

            return key.GetValueKind(name) == RegistryValueKind.DWord
                    && key.GetValue(name) is int value
                ? (value != 0, false)
                : (null, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or System.Security.SecurityException)
        {
            return (null, true);
        }
    }

    /// <summary>The Captures known folder as Windows has it on this PC,
    /// relocated or not, and whether it is there at all: a folder
    /// Windows names but that does not exist is absent — nothing has
    /// ever been captured into it — and no folder named at all is
    /// unknown. The path itself is never logged or reported.</summary>
    private static (string? Path, bool? Present) CapturesFolder()
    {
        // FOLDERID_AppCaptures.
        var id = new Guid("EDC0FE71-98D8-4F4A-B920-C8DC133CB165");
        if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var pointer) != 0
            || pointer == IntPtr.Zero)
        {
            return (null, null);
        }

        try
        {
            if (Marshal.PtrToStringUni(pointer) is not { Length: > 0 } path)
            {
                return (null, null);
            }

            return Directory.Exists(path) ? (path, true) : (null, false);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }

    /// <summary>IO_COUNTERS: only the write transfer count is read,
    /// but the whole documented shape is what Windows fills.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        ref Guid id, uint flags, IntPtr token, out IntPtr path);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(
        uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(
        IntPtr process, out IoCounters counters);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetWindowThreadProcessId(
        IntPtr window, out uint processId);
}
