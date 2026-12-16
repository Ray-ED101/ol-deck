using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The real PC's service-not-running diagnostics, where they
/// are pure: no signal gated on bcastdvr.exe alone, a recording under
/// another of Game Bar's names still proven by what it does, and a
/// shortcut that started nothing explained by fixed words. Which
/// process Windows 10 19045 really records in, and whether Win+Alt+R
/// starts anything there, are the real PC's to prove.</summary>
public class RecordingFixTests
{
    private const double Video = 2 * 1024 * 1024;
    private static readonly DateTimeOffset Now =
        new(2026, 12, 16, 22, 0, 0, TimeSpan.Zero);

    private static CaptureProcesses Processes(
        bool broadcast = false, bool other = false, bool gameBar = false,
        bool fullTrust = false, bool presence = false) =>
        new(broadcast, other, gameBar, fullTrust, presence);

    private static RecordingReading Evaluate(
        CaptureProcesses processes, bool? clip = false, double? encode = 0,
        double? write = 0, bool? background = false,
        bool? disabled = false) =>
        ScreenRecordingRules.Evaluate(new RecordingEvidence(
            processes.BroadcastDvr, clip, encode, write, background,
            Processes: processes, CaptureDisabled: disabled));

    [Fact]
    public void BcastdvrAbsentIsNoLongerTheWholeAnswer()
    {
        // The overlay or its full-trust server doing the work, with no
        // bcastdvr anywhere: a growing clip, or encode and writes with
        // the background buffer off, is a recording exactly as before.
        Assert.Equal(new RecordingReading(true, "recording-clip-growing"),
            Evaluate(Processes(gameBar: true), clip: true, encode: 4.2));
        Assert.Equal(new RecordingReading(true, "recording-clip-growing"),
            Evaluate(Processes(fullTrust: true), clip: true, write: Video,
                background: true));
        Assert.Equal(new RecordingReading(true, "recording-encoding"),
            Evaluate(Processes(fullTrust: true), encode: 4.2, write: Video));
        // Nobody running and nothing growing is still a real no, and a
        // setting that forbids capture says why the shortcut did
        // nothing — but a clip really growing outvotes the setting.
        Assert.Equal(new RecordingReading(false, "no-capture-process"),
            Evaluate(CaptureProcesses.None));
        Assert.Equal(new RecordingReading(false, "capture-disabled"),
            Evaluate(CaptureProcesses.None, disabled: true));
        Assert.Equal(new RecordingReading(null, "clip-growing-unattributed"),
            Evaluate(CaptureProcesses.None, clip: true, disabled: true));
        // No Captures folder or no baseline yet, nobody running: no.
        Assert.Equal(new RecordingReading(false, "no-capture-process"),
            Evaluate(CaptureProcesses.None, clip: null, encode: null));
    }

    [Fact]
    public void PresenceAndAnotherSessionAreNeverAttributed()
    {
        // The presence writer only says a game is in front, and another
        // person's bcastdvr is not this panel's tile: figures with
        // nobody attributable behind them prove nothing.
        Assert.Equal(new RecordingReading(false, "no-capture-process"),
            Evaluate(Processes(presence: true), encode: 9, write: Video));
        Assert.Equal(new RecordingReading(false, "no-capture-process"),
            Evaluate(Processes(other: true), encode: 9, write: Video));
        Assert.Equal(new RecordingReading(null, "clip-growing-unattributed"),
            Evaluate(Processes(presence: true, other: true),
                clip: true, encode: 9, write: Video));
        // Game Bar merely open and idle is a measured no, not a guess.
        Assert.Equal(new RecordingReading(false, "service-idle"),
            Evaluate(Processes(gameBar: true, presence: true)));
        Assert.Equal(new RecordingReading(null, "signals-unavailable"),
            Evaluate(Processes(gameBar: true), encode: null, write: null));
    }

    [Fact]
    public void SettingsAndForegroundAreFixedWordsOnly()
    {
        Assert.True(ScreenRecordingRules.CaptureSettingDisabled(
            [true, false, null], unreadable: false));
        Assert.True(ScreenRecordingRules.CaptureSettingDisabled(
            [false], unreadable: true));
        // Absent is Windows' default, never a refusal.
        Assert.False(ScreenRecordingRules.CaptureSettingDisabled(
            [null, null, null], unreadable: false));
        Assert.Null(ScreenRecordingRules.CaptureSettingDisabled(
            [true, null], unreadable: true));

        Assert.Equal("desktop-or-explorer",
            ScreenRecordingRules.ForegroundWord("explorer", hasWindow: true));
        Assert.Equal("desktop-or-explorer",
            ScreenRecordingRules.ForegroundWord("Explorer", hasWindow: true));
        // A program's name never survives the category.
        Assert.Equal("app",
            ScreenRecordingRules.ForegroundWord("SomePrivateGame", hasWindow: true));
        Assert.Equal("none",
            ScreenRecordingRules.ForegroundWord("explorer", hasWindow: false));
        Assert.Equal("unknown",
            ScreenRecordingRules.ForegroundWord(null, hasWindow: true));
        Assert.Equal("unknown",
            ScreenRecordingRules.KnownForeground("SomePrivateGame - a title"));
        Assert.Equal("app", ScreenRecordingRules.KnownForeground("app"));
    }

    [Fact]
    public void DiagnosticsSayWhatWasThereEvenWithNoService()
    {
        Assert.Equal("none", CaptureProcesses.None.Words());
        Assert.Equal("none", CaptureProcesses.None.LogWords());
        var seen = Processes(other: true, gameBar: true, presence: true);
        Assert.Equal("bcastdvr (other session), GameBar, GameBarPresenceWriter",
            seen.Words());
        Assert.Equal("bcastdvr-other+gamebar+presence", seen.LogWords());

        var state = new DiagnosticsState();
        state.NoteRecording(new RecordingDiagnostic(
            Now, false, "no-capture-process",
            ServiceRunning: false, ClipGrowing: false, EncodePercent: 0,
            WriteBytesPerSecond: 0, BackgroundEnabled: false,
            Processes: Processes(presence: true), CaptureDisabled: false,
            CapturesFolderPresent: true, Foreground: "desktop-or-explorer"));
        var line = DiagnosticsState.FormatLines(
            state.Snapshot("Non-admin", "medium", Now))[1];
        Assert.Contains("service not running", line);
        Assert.Contains("encode 0.0%", line);
        Assert.Contains("write 0 KiB/s", line);
        Assert.Contains("clip still", line);
        Assert.Contains("background off", line);
        Assert.Contains("processes GameBarPresenceWriter", line);
        Assert.Contains("capture setting not disabled", line);
        Assert.Contains("Captures folder present", line);
        Assert.Contains("foreground desktop-or-explorer", line);

        // A caller that hands over a title cannot get it into the report.
        state.NoteRecording(new RecordingDiagnostic(
            Now, false, "capture-disabled",
            ServiceRunning: false, ClipGrowing: null, EncodePercent: null,
            WriteBytesPerSecond: 0, BackgroundEnabled: null,
            Processes: CaptureProcesses.None, CaptureDisabled: true,
            CapturesFolderPresent: false, Foreground: "A Private Title"));
        line = DiagnosticsState.FormatLines(
            state.Snapshot("Non-admin", "medium", Now))[1];
        Assert.Contains("processes none", line);
        Assert.Contains("capture setting disabled", line);
        Assert.Contains("Captures folder absent", line);
        Assert.Contains("foreground unknown", line);
        Assert.DoesNotContain("Private", line);
    }
}
