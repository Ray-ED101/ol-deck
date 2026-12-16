namespace RayedDeck.Core;

/// <summary>Game Bar recording as it can be proven: true or false
/// where Windows' own capture service says so by what it is doing,
/// null where what can be observed cannot tell a manual recording
/// from the background buffer, and a fixed diagnostic word for the
/// log. The word names a category only — never a folder, a clip's
/// name or a process id.</summary>
public sealed record RecordingReading(bool? Active, string Diagnostic);

/// <summary>What one reading observed, each signal nullable where
/// Windows would not give it. <see cref="ClipGrowing"/> is a Captures
/// MP4 larger than it was at the last reading; <see
/// cref="EncodePercent"/> is the capture service's own GPU video
/// encode use in the sampler's latest engine reading; <see
/// cref="WriteBytesPerSecond"/> is that service's I/O write rate
/// since the last reading; <see cref="BackgroundEnabled"/> is the
/// "record what happened" setting, because the rolling buffer
/// encodes and may write exactly as a manual clip does.</summary>
public sealed record RecordingEvidence(
    bool ServiceRunning,
    bool? ClipGrowing,
    double? EncodePercent,
    double? WriteBytesPerSecond,
    bool? BackgroundEnabled,
    CaptureProcesses? Processes = null,
    bool? CaptureDisabled = null,
    bool? CapturesFolderPresent = null,
    string? Foreground = null);

/// <summary>Which of Game Bar's own processes one reading saw, by
/// fixed name only — no process id, path or session number has a
/// field here. <see cref="BroadcastDvr"/> is bcastdvr.exe, the
/// Broadcast DVR server Microsoft's per-user Game DVR service does
/// the recording in, in this session (or the service session, which
/// is no other person's desktop); one in another person's session
/// is named separately and never attributed. GameBar is the overlay
/// and GameBarFTServer its full-trust server: neither is documented
/// as the recorder, but a build that moved the work into one of them
/// must not read as nothing running, so their encode and writes are
/// measured too. GameBarPresenceWriter only publishes that a game is
/// in front, so it is reported and never attributed — its presence
/// says Game Bar is alive, never that anything is recording.</summary>
public sealed record CaptureProcesses(
    bool BroadcastDvr,
    bool BroadcastDvrOtherSession,
    bool GameBar,
    bool GameBarFullTrust,
    bool GameBarPresenceWriter)
{
    public static CaptureProcesses None { get; } =
        new(false, false, false, false, false);

    /// <summary>Whether a process a recording's encode and writes may
    /// be attributed to is running here.</summary>
    public bool AnyAttributable => BroadcastDvr || GameBar || GameBarFullTrust;

    /// <summary>The processes seen, for the copied diagnostics: fixed
    /// names, or none.</summary>
    public string Words() => Present(
        (BroadcastDvr, "bcastdvr"),
        (BroadcastDvrOtherSession, "bcastdvr (other session)"),
        (GameBar, "GameBar"),
        (GameBarFullTrust, "GameBarFTServer"),
        (GameBarPresenceWriter, "GameBarPresenceWriter")) is { Count: > 0 } words
            ? string.Join(", ", words)
            : "none";

    /// <summary>The same, short enough for one bounded log line.</summary>
    public string LogWords() => Present(
        (BroadcastDvr, "bcastdvr"),
        (BroadcastDvrOtherSession, "bcastdvr-other"),
        (GameBar, "gamebar"),
        (GameBarFullTrust, "ft"),
        (GameBarPresenceWriter, "presence")) is { Count: > 0 } words
            ? string.Join("+", words)
            : "none";

    private static IReadOnlyList<string> Present(
        params (bool Present, string Name)[] processes) =>
        processes.Where(p => p.Present).Select(p => p.Name).ToList();
}

/// <summary>
/// Whether Game Bar is recording, without guessing.
///
/// Microsoft offers an unpackaged desktop program no recording state
/// at all: the app-capture services need a specially provisioned
/// package capability, AppCapture is the calling view's own, and the
/// Game Bar widget recording manager needs a widget. The registry's
/// capture values are settings, not a state, and the capture
/// service merely running proves nothing — background recording
/// ("record what happened"), an opened overlay or a game in front
/// all keep it alive.
///
/// v0.7.8 first asked the Restart Manager whether that service held
/// a Captures MP4 open. On the real PC the tile never lit while a
/// recording ran, so that premise — the final MP4 present, locked,
/// and reported for a per-user service — is dead, and the question
/// was the expensive kind besides: a Restart Manager list walks the
/// machine's handles, asked every two seconds for as long as the
/// service existed. What a manual recording cannot help doing,
/// observably and cheaply, is encode video on the GPU and write the
/// encoded bytes somewhere, and very often grow its MP4 in Captures
/// while it does. So those are the signals, none of them alone:
///
/// - No capture process at all, and no clip growing, is a real no —
///   but every signal is still read and reported first. Gating them
///   all on bcastdvr.exe alone is what the real PC disproved as
///   diagnostics: command follow-ups at 0, 3 and 7 seconds said only
///   "service-not-running" with encode, writes, clip and background
///   all unknown, so a hotkey that started nothing, Game Bar turned
///   off, a desktop in front and a recorder under another of Game
///   Bar's process names were indistinguishable. The clip baseline
///   also went with the service each reading, so growth could never
///   be seen across its absence.
/// - A Captures MP4 growing while a capture process encodes or writes at
///   a video rate is a real yes, background setting or not: the
///   rolling buffer is not a clip in Captures, and only saving the
///   last moments writes one, for the seconds that takes.
/// - Encoding and writing together, with background recording off,
///   is a yes wherever the clip is being written. With the buffer
///   on, or its setting unreadable, the same work could be the
///   buffer alone, so it is null — no highlight claimed, and the
///   diagnostic word says why.
/// - One signal without the other — encoding with no writes (a
///   broadcast, a buffer kept in memory), writes with no encode (a
///   screenshot, a save finishing) — is null, not a guess.
/// - Neither, both really measured, is a real no. A signal Windows
///   would not give is null where it was needed, never a zero.
///
/// The thresholds are floors, not bitrate claims: an idle service
/// encodes nothing at all, and a clip's encoded video and audio
/// pass <see cref="WritingFloorBytesPerSecond"/> at any quality
/// Game Bar offers, while its logs do not sustain it. Nothing here
/// is ever inferred from a tap this panel sent, so a recording
/// started or stopped at the keyboard is seen the same way. Two
/// honest limits: a software-encoded recording with no GPU encode
/// engine reads null unless its clip grows in Captures, and a
/// manual recording on a PC with background recording on whose
/// clip only appears in Captures at the end reads null rather than
/// a false yes. The fixed diagnostic word, with the observed encode
/// and write figures beside it in the log, names which world a PC
/// is in.
/// </summary>
public static class ScreenRecordingRules
{
    /// <summary>GPU video encode use that counts as encoding: an
    /// idle capture service has no encode work at all, and even a
    /// still screen recorded at a fixed rate keeps the encoder
    /// measurably busy.</summary>
    public const double EncodingFloorPercent = 0.1;

    /// <summary>The capture service's write rate that counts as
    /// writing video: half a megabit a second, under any clip Game
    /// Bar writes and over anything its logs sustain.</summary>
    public const double WritingFloorBytesPerSecond = 64 * 1024;

    /// <summary>The most clips one reading measures: the newest ones,
    /// because a clip being written is among them and a Captures
    /// folder of years must not make a poll expensive.</summary>
    public const int MaxClipsMeasured = 8;

    public static bool Encoding(double? encodePercent) =>
        encodePercent is { } percent && double.IsFinite(percent)
            && percent >= EncodingFloorPercent;

    public static bool Writing(double? writeBytesPerSecond) =>
        writeBytesPerSecond is { } rate && double.IsFinite(rate)
            && rate >= WritingFloorBytesPerSecond;

    /// <summary>Whether a GPU engine type is the video encoder,
    /// however the driver spelled it: the counters write
    /// <c>VideoEncode</c>, and a space, hyphen or underscore in it is
    /// the same engine, not another one.</summary>
    public static bool IsEncodeEngine(string engineType) =>
        string.Concat(engineType.Where(char.IsAsciiLetterOrDigit))
            .Equals("VideoEncode", StringComparison.OrdinalIgnoreCase);

    public static RecordingReading Evaluate(RecordingEvidence evidence)
    {
        // Encode and writes count only where a process they can be
        // attributed to is running; a figure with nobody behind it
        // is not evidence, however it was measured. A reading with
        // no process list at all (an older caller) stands on the
        // service alone, as it always did.
        var attributable = evidence.Processes?.AnyAttributable
            ?? evidence.ServiceRunning;
        var encoding = attributable && Encoding(evidence.EncodePercent);
        var writing = attributable && Writing(evidence.WriteBytesPerSecond);
        if (evidence.ClipGrowing == true)
        {
            return encoding || writing
                ? new RecordingReading(true, "recording-clip-growing")
                : new RecordingReading(null, "clip-growing-unattributed");
        }

        if (!attributable)
        {
            // A real no either way; the word says whether a setting
            // already explains a shortcut that started nothing.
            return evidence.CaptureDisabled == true
                ? new RecordingReading(false, "capture-disabled")
                : new RecordingReading(false, "no-capture-process");
        }

        if (encoding && writing)
        {
            return evidence.BackgroundEnabled switch
            {
                false => new RecordingReading(true, "recording-encoding"),
                true => new RecordingReading(null, "encoding-background-possible"),
                null => new RecordingReading(null, "encoding-background-unknown"),
            };
        }

        if (encoding)
        {
            return new RecordingReading(null, "encoding-only");
        }

        if (writing)
        {
            return new RecordingReading(null, "writing-only");
        }

        // A no needs both signals really measured. The first reading
        // of a run has no write baseline yet, and a PC whose GPU
        // counters are gone has no encode figure; neither is an idle
        // service, however quiet the other signal looks.
        return evidence.EncodePercent is not null
                && evidence.WriteBytesPerSecond is not null
            ? new RecordingReading(false, "service-idle")
            : new RecordingReading(null, "signals-unavailable");
    }

    /// <summary>One process's write rate between two I/O counter
    /// readings, or null where there is nothing honest to divide: no
    /// baseline, a counter that went backwards (the process is not
    /// the one the baseline belonged to), or an interval too short
    /// or so long that its average describes the past rather than
    /// now. A poll nobody made for a minute must not turn a recording
    /// that ended in the gap into a rate still being written.</summary>
    public static double? WriteRate(
        ulong? before, ulong? after, TimeSpan elapsed) =>
        before is { } start && after is { } end && end >= start
                && elapsed >= TimeSpan.FromMilliseconds(250)
                && elapsed <= TimeSpan.FromSeconds(15)
            ? (end - start) / elapsed.TotalSeconds
            : null;

    /// <summary>Whether a measured clip grew since the last reading,
    /// or null where there is no baseline an honest answer can stand
    /// on: none yet, or one so old that growth in the gap describes
    /// the past rather than now — the write rate's own bound, which
    /// the clip signal used to lack, so a first poll after an hour
    /// could call a clip finished long ago growing. A folder read
    /// with no clip larger is a real still.</summary>
    public static bool? ClipGrew(
        IReadOnlyDictionary<string, long>? before,
        IReadOnlyDictionary<string, long> after,
        TimeSpan elapsed) =>
        before is null || elapsed < TimeSpan.Zero
                || elapsed > TimeSpan.FromSeconds(15)
            ? null
            : after.Any(clip => before.TryGetValue(clip.Key, out var was)
                && clip.Value > was);

    /// <summary>Whether a capture setting is explicitly off: any of
    /// the values read (the per-user capture and Game DVR switches,
    /// the machine policy) at zero is off, none of them at zero is
    /// not off — absent is Windows' default, not a refusal — and a
    /// value that could not be read, with none explicitly off, is
    /// unknown rather than a guess. A setting is all this is; it
    /// explains a shortcut that started nothing and never outvotes
    /// a clip really growing.</summary>
    public static bool? CaptureSettingDisabled(
        IReadOnlyList<bool?> explicitValues, bool unreadable) =>
        explicitValues.Any(value => value == false)
            ? true
            : unreadable ? null : false;

    /// <summary>What was in front, as a fixed category and nothing
    /// more: Game Bar will not record the desktop or File Explorer,
    /// so that much explains a shortcut that did nothing, and no
    /// window title or program name is ever kept to say it. Null is
    /// no window at all; an unreadable name is unknown.</summary>
    public static string ForegroundWord(string? processName, bool hasWindow) =>
        !hasWindow
            ? "none"
            : string.IsNullOrWhiteSpace(processName)
                ? "unknown"
                : processName.Equals("explorer", StringComparison.OrdinalIgnoreCase)
                    ? "desktop-or-explorer"
                    : "app";

    /// <summary>A foreground word a report may carry: the fixed
    /// categories above, anything else unknown, so a future caller
    /// cannot put a title or a program into diagnostics by mistake.
    /// </summary>
    public static string KnownForeground(string? word) =>
        word is "none" or "app" or "desktop-or-explorer" ? word : "unknown";

    /// <summary>The clips worth measuring, newest first and bounded:
    /// a clip's own latest stamp decides, because a long recording's
    /// creation is old while its writing is now, and a tie keeps the
    /// enumeration's order rather than a name's.</summary>
    public static IReadOnlyList<string> ClipsToMeasure(
        IReadOnlyList<(string Path, long LatestTicks)> clips) =>
        clips
            .Select((clip, index) => (clip.Path, clip.LatestTicks, index))
            .OrderByDescending(clip => clip.LatestTicks)
            .ThenBy(clip => clip.index)
            .Take(MaxClipsMeasured)
            .Select(clip => clip.Path)
            .ToList();
}
