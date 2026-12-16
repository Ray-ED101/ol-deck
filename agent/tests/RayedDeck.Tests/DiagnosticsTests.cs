using RayedDeck.Core;

namespace RayedDeck.Tests;

public class DiagnosticsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 14, 33, 0, TimeSpan.Zero);

    [Fact]
    public void SlowSectionsAreCountedAndSummarisedOnceInTenMinutes()
    {
        var state = new DiagnosticsState();
        // A dozen slow sections a minute used to be a dozen log lines
        // a minute; now nothing is due until the ten minutes are up,
        // however much was slow.
        for (var minute = 0; minute < 10; minute++)
        {
            foreach (var section in new[] { "media", "displays", "taskbar", "gpu" })
            {
                Assert.Null(state.NoteSection(
                    section, TimeSpan.FromMilliseconds(500),
                    Now + TimeSpan.FromMinutes(minute)));
            }
        }

        var summary = state.NoteSection(
            "media", TimeSpan.FromMilliseconds(836), Now + TimeSpan.FromMinutes(10));
        Assert.NotNull(summary);
        Assert.Contains("sections=4", summary);
        Assert.Contains("media:max836ms", summary);
        // And not again a minute later.
        Assert.Null(state.NoteSection(
            "media", TimeSpan.FromMilliseconds(900), Now + TimeSpan.FromMinutes(11)));

        var slow = state.Snapshot("Non-admin", "medium", Now).SlowSections;
        Assert.Equal(4, slow.Count);
        Assert.Equal("media", slow[0].Section);
        Assert.Equal(12, slow[0].SlowCalls);
        Assert.Equal(900, slow[0].MaxMilliseconds);
    }

    [Fact]
    public void FastSectionsAndOddNamesNeverReachTheSummary()
    {
        var state = new DiagnosticsState();
        Assert.Null(state.NoteSection("media", TimeSpan.FromMilliseconds(99), Now));
        Assert.Null(state.NoteSection(
            @"C:\Tools\secret.exe", TimeSpan.FromSeconds(1), Now));
        var slow = state.Snapshot("Non-admin", "medium", Now).SlowSections;
        Assert.Equal("section", Assert.Single(slow).Section);
        // No slow reading in a window is no log line at its end.
        var quiet = new DiagnosticsState();
        Assert.Null(quiet.NoteSection("media", TimeSpan.FromMilliseconds(5), Now));
        Assert.Null(quiet.NoteSection(
            "media", TimeSpan.FromMilliseconds(5), Now + TimeSpan.FromMinutes(11)));
    }

    [Fact]
    public void TheReportAlwaysCarriesModeRecordingCloseAndSlowSummary()
    {
        var state = new DiagnosticsState();
        state.NoteSection("media", TimeSpan.FromMilliseconds(836), Now);
        state.NoteRecording(new RecordingDiagnostic(
            Now, null, "encoding-background-possible",
            ServiceRunning: true, ClipGrowing: false, EncodePercent: 12.3,
            WriteBytesPerSecond: 512 * 1024, BackgroundEnabled: true));
        // The proven real-PC close: Task Manager at high integrity,
        // the serving agent medium, UIPI's error 5.
        state.NoteClose(new AppCloseDiagnostic(
            Now, "refused", 5, "higher-integrity", 1, "high"));
        var report = new AgentDiagnostics(
            "0.7.8", "Microsoft Windows 10.0.19045", "X64", 8767,
            UptimeSeconds: 3918, PairedDeviceCount: 1, CustomAppCount: 3,
            AutoStartEnabled: false, NetworkCategory.Private, [],
            state.Snapshot("Non-admin", "medium", Now + TimeSpan.FromSeconds(30)))
            .Format();

        Assert.Contains("Agent mode: Non-admin (integrity medium", report);
        Assert.Contains("does not replace it", report);
        Assert.Contains("Recording: unknown (encoding-background-possible", report);
        Assert.Contains("service running", report);
        Assert.Contains("encode 12.3%", report);
        Assert.Contains("write 512 KiB/s", report);
        Assert.Contains("background on", report);
        Assert.Contains(
            "Last app close: refused error=5 reason=higher-integrity", report);
        Assert.Contains("target-integrity=high", report);
        Assert.Contains("Quit this agent first, then start the Admin agent", report);
        Assert.Contains("- media: 1 of 1 slow, max 836ms", report);
        Assert.Contains("not CPU", report);
    }

    [Fact]
    public void NothingYetSaysSoRatherThanLeavingLinesOut()
    {
        var report = new AgentDiagnostics(
            "0.7.8", "Windows", "X64", 8767, 10, 0, 0, false,
            NetworkCategory.Unknown, [],
            new DiagnosticsState().Snapshot("Admin", "high", Now)).Format();
        Assert.Contains("Agent mode: Admin (integrity high", report);
        Assert.Contains("Recording: unknown (no reading taken this run yet)", report);
        Assert.Contains("Last app close: none this run", report);
        Assert.Contains("Slow sections: none", report);

        var bare = new AgentDiagnostics(
            "0.7.8", "Windows", "X64", 8767, 10, 0, 0, false,
            NetworkCategory.Unknown, []).Format();
        Assert.Contains("Last app close: none this run", bare);
        Assert.Contains("Recording: unknown", bare);
    }

    [Fact]
    public void AClipBaselineTooOldProvesNothing()
    {
        var before = new Dictionary<string, long> { ["a.mp4"] = 100 };
        var after = new Dictionary<string, long> { ["a.mp4"] = 200 };
        Assert.True(ScreenRecordingRules.ClipGrew(
            before, after, TimeSpan.FromSeconds(2)));
        Assert.False(ScreenRecordingRules.ClipGrew(
            after, after, TimeSpan.FromSeconds(2)));
        // Growth in an hour's gap is the past, not a recording now,
        // and no baseline at all is unknown rather than still.
        Assert.Null(ScreenRecordingRules.ClipGrew(
            before, after, TimeSpan.FromHours(1)));
        Assert.Null(ScreenRecordingRules.ClipGrew(
            null, after, TimeSpan.FromSeconds(2)));
    }
}
