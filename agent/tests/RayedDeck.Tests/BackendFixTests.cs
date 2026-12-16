using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The real PC's three v0.7.8 verdicts, where they are
/// pure: a recording tile that never lit, a close that blamed
/// administrator rights for every refusal, and the GPU aggregation
/// the CPU audit made one pass. None of this proves a Windows call —
/// the capture service's counters, UIPI and PDH are the real PC's to
/// prove, and the log now names what each observed.</summary>
public class BackendFixTests
{
    private const double Video = 2 * 1024 * 1024;

    private static RecordingReading Evidence(
        bool running = true, bool? clip = false, double? encode = 0,
        double? write = 0, bool? background = false) =>
        ScreenRecordingRules.Evaluate(
            new RecordingEvidence(running, clip, encode, write, background));

    [Fact]
    public void ARecordingIsEncodingAndWritingNeverOneSignal()
    {
        // No capture process is no longer a flat no over a growing
        // clip (see RecordingFixTests): unattributed, never claimed.
        Assert.Equal(new RecordingReading(null, "clip-growing-unattributed"),
            Evidence(running: false, clip: true, encode: 9, write: Video));
        // The ordinary PC: background recording off, the service
        // encoding and writing at a video rate, wherever the clip is.
        Assert.Equal(new RecordingReading(true, "recording-encoding"),
            Evidence(encode: 4.2, write: Video));
        Assert.Equal(new RecordingReading(false, "service-idle"), Evidence());
        // A broadcast or a buffer in memory encodes without writing;
        // a screenshot or a finishing save writes without encoding.
        // Neither is a recording claimed.
        Assert.Equal(new RecordingReading(null, "encoding-only"),
            Evidence(encode: 4.2));
        Assert.Equal(new RecordingReading(null, "writing-only"),
            Evidence(write: Video));
    }

    [Fact]
    public void TheBackgroundBufferIsNeverPassedOffAsAManualClip()
    {
        Assert.Equal(new RecordingReading(null, "encoding-background-possible"),
            Evidence(encode: 4.2, write: Video, background: true));
        Assert.Equal(new RecordingReading(null, "encoding-background-unknown"),
            Evidence(encode: 4.2, write: Video, background: null));
        // A clip growing in Captures is the manual one either way: the
        // rolling buffer is not a clip there.
        Assert.Equal(new RecordingReading(true, "recording-clip-growing"),
            Evidence(clip: true, encode: 4.2, write: Video, background: true));
        // Software-encoded, no GPU encode engine: the growing clip and
        // the writes still prove it.
        Assert.Equal(new RecordingReading(true, "recording-clip-growing"),
            Evidence(clip: true, encode: 0, write: Video, background: true));
        // A clip growing with the service doing neither is somebody
        // else's copy, not this tile's yes.
        Assert.Equal(new RecordingReading(null, "clip-growing-unattributed"),
            Evidence(clip: true));
    }

    [Fact]
    public void AMissingSignalIsUnknownNeverAZero()
    {
        // The first reading has no write baseline; a PC without GPU
        // counters has no encode figure. Quiet is not idle either way.
        Assert.Equal(new RecordingReading(null, "signals-unavailable"),
            Evidence(encode: 0, write: null));
        Assert.Equal(new RecordingReading(null, "signals-unavailable"),
            Evidence(encode: null, write: 0));
        Assert.Equal(new RecordingReading(null, "signals-unavailable"),
            Evidence(clip: null, encode: null, write: null, background: null));
        // Floors, exactly: under them is not encoding or writing, at
        // them is, and a wild figure is neither.
        Assert.False(ScreenRecordingRules.Encoding(
            ScreenRecordingRules.EncodingFloorPercent - 0.01));
        Assert.True(ScreenRecordingRules.Encoding(
            ScreenRecordingRules.EncodingFloorPercent));
        Assert.False(ScreenRecordingRules.Writing(
            ScreenRecordingRules.WritingFloorBytesPerSecond - 1));
        Assert.True(ScreenRecordingRules.Writing(
            ScreenRecordingRules.WritingFloorBytesPerSecond));
        Assert.False(ScreenRecordingRules.Encoding(double.NaN));
        Assert.False(ScreenRecordingRules.Writing(double.PositiveInfinity));
    }

    [Fact]
    public void AWriteRateDescribesNowOrNothing()
    {
        Assert.Equal(1024.0, ScreenRecordingRules.WriteRate(
            1000, 3048, TimeSpan.FromSeconds(2)));
        Assert.Null(ScreenRecordingRules.WriteRate(
            null, 3048, TimeSpan.FromSeconds(2)));
        // A counter backwards is another process wearing the id.
        Assert.Null(ScreenRecordingRules.WriteRate(
            3048, 1000, TimeSpan.FromSeconds(2)));
        // A gap nobody polled through must not average a recording
        // that ended in it into one still being written.
        Assert.Null(ScreenRecordingRules.WriteRate(
            0, 100_000_000, TimeSpan.FromMinutes(1)));
        Assert.Null(ScreenRecordingRules.WriteRate(
            0, 1000, TimeSpan.FromMilliseconds(10)));
    }

    [Fact]
    public void TheEncodeEngineIsItselfHoweverTheDriverSpelledIt()
    {
        Assert.True(ScreenRecordingRules.IsEncodeEngine("VideoEncode"));
        Assert.True(ScreenRecordingRules.IsEncodeEngine("video encode"));
        Assert.True(ScreenRecordingRules.IsEncodeEngine("Video_Encode"));
        Assert.False(ScreenRecordingRules.IsEncodeEngine("VideoDecode"));
        Assert.False(ScreenRecordingRules.IsEncodeEngine("3D"));
    }

    [Fact]
    public void ARefusedCloseKeepsWindowsOwnReason()
    {
        // UIPI from below is the admin agent's to answer; the same
        // error already admin is not, and must never say it is.
        Assert.Equal("higher-integrity", AppCloseRules.RefusalWord(5, false));
        Assert.Equal("denied-while-admin", AppCloseRules.RefusalWord(5, true));
        Assert.Equal("window-gone", AppCloseRules.RefusalWord(1400, true));
        Assert.Equal("window-gone", AppCloseRules.RefusalWord(1400, false));
        Assert.Equal("win32-error", AppCloseRules.RefusalWord(87, true));
        Assert.Equal("no-error-given", AppCloseRules.RefusalWord(0, false));
    }

    [Fact]
    public void IntegrityIsTheTokenNeverTheFileName()
    {
        Assert.Equal("unknown", AppCloseRules.IntegrityWord(null));
        Assert.Equal("low", AppCloseRules.IntegrityWord(0x1000));
        Assert.Equal("medium", AppCloseRules.IntegrityWord(0x2000));
        Assert.Equal("medium", AppCloseRules.IntegrityWord(0x2100));
        Assert.Equal("high", AppCloseRules.IntegrityWord(0x3000));
        Assert.Equal("system", AppCloseRules.IntegrityWord(0x4000));
        Assert.Null(AppCloseRules.AdminFromIntegrity(null));
        Assert.False(AppCloseRules.AdminFromIntegrity(0x2000));
        // The ordinary executable run as administrator.
        Assert.True(AppCloseRules.AdminFromIntegrity(0x3000));

        // A second launch is told it replaced nothing, whichever mode
        // is serving.
        foreach (var running in new bool?[] { true, false, null })
        {
            Assert.Contains("did not replace it",
                AgentModeRules.AlreadyRunningMessage(running));
            Assert.Contains("Quit the running agent first",
                AgentModeRules.AlreadyRunningMessage(running));
        }
    }

    [Fact]
    public void ARepeatedEngineInstanceStillCountsOnceAtItsLarger()
    {
        var key = new GpuAdapterKey(0, 0xF3A8, 0);
        var adapters = GpuAggregation.Adapters(
            [
                new GpuEngineReading(10, key, 0, "3D", 30),
                // The same instance again, the driver's other case and
                // the larger figure: one reading, not sixty-five.
                new GpuEngineReading(10, key, 0, "3d", 35),
                new GpuEngineReading(10, key, 0, "3D", 20),
                new GpuEngineReading(11, key, 0, "3D", 10),
            ],
            [], [], []);
        Assert.Equal(45.0, adapters[0].UtilizationPercent);
    }
}
