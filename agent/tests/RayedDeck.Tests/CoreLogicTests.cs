using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

public class CoreLogicTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(64, true)]
    [InlineData(100, true)]
    [InlineData(-1, false)]
    [InlineData(101, false)]
    public void VolumeLevelMustBe0To100(int level, bool valid) =>
        Assert.Equal(valid, Validation.IsValidVolumeLevel(level));

    [Fact]
    public void MissingVolumeLevelIsInvalid() => Assert.False(Validation.IsValidVolumeLevel(null));

    [Theory]
    [InlineData("123456", true)]
    [InlineData("000000", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData("12345a", false)]
    [InlineData(" 12345", false)]
    [InlineData(null, false)]
    public void PairingCodeShape(string? code, bool valid) =>
        Assert.Equal(valid, Validation.IsValidPairingCode(code));

    [Fact]
    public void DeviceNameIsTrimmedCappedAndDefaulted()
    {
        Assert.Equal("Android", Validation.NormalizeDeviceName(null));
        Assert.Equal("Android", Validation.NormalizeDeviceName("  "));
        Assert.Equal("Galaxy", Validation.NormalizeDeviceName("  Galaxy\n"));
        Assert.Equal(64, Validation.NormalizeDeviceName(new string('a', 200)).Length);
    }

    [Fact]
    public void DeviceNameHeaderIsPrintableAsciiCappedOrNothing()
    {
        Assert.Equal("SM-A145F", Validation.CleanDeviceName("  SM-A145F "));
        Assert.Equal("Pixel 8 (Pro)", Validation.CleanDeviceName("Pixel 8 (Pro)"));
        // Control characters and anything past printable ASCII are dropped.
        Assert.Equal("Galaxy", Validation.CleanDeviceName("Gal\u0001axy\u2603\n"));
        Assert.Equal(64, Validation.CleanDeviceName(new string('a', 200))!.Length);
        // Nothing usable is null, never a fallback that could overwrite
        // a name the agent already knows.
        Assert.Null(Validation.CleanDeviceName(null));
        Assert.Null(Validation.CleanDeviceName(""));
        Assert.Null(Validation.CleanDeviceName("   "));
        Assert.Null(Validation.CleanDeviceName("\u0001\u2603"));
    }

    [Fact]
    public void ActionAllowlistIsExactlyTheFixedSet()
    {
        string[] expected =
        [
            "chrome", "brave", "edge", "vscode", "files", "premiere", "photoshop",
            "notepad", "calculator", "task-manager", "settings", "mute-volume",
            "lock-pc", "sleep-pc", "display-off",
            "media-previous", "media-play-pause", "media-next",
        ];
        Assert.Equal(expected, DeckActions.All);
        Assert.All(expected, id => Assert.True(DeckActions.IsKnown(id)));

        // Nothing a phone could use to run its own command gets through,
        // and neither do shutdown, restart or the deliberately absent
        // WhatsApp.
        foreach (var bad in new[]
                 {
                     "shutdown", "restart", "hibernate", "whatsapp", "cmd",
                     "C:\\Windows\\System32\\cmd.exe", "chrome ", "CHROME", "sleep", "", null,
                 })
        {
            Assert.False(DeckActions.IsKnown(bad));
        }
    }

    [Fact]
    public void OnlyTheThreeMediaKeysCountAsMediaActions()
    {
        // These are the actions after which the cached media snapshot is
        // dropped; mute changes the volume, which is never cached, and
        // nothing else changes what is playing.
        Assert.All(
            new[] { "media-previous", "media-play-pause", "media-next" },
            id => Assert.True(DeckActions.IsMediaKey(id)));
        Assert.All(
            DeckActions.All.Except(["media-previous", "media-play-pause", "media-next"]),
            id => Assert.False(DeckActions.IsMediaKey(id)));
        Assert.False(DeckActions.IsMediaKey(null));
        Assert.False(DeckActions.IsMediaKey("MEDIA-NEXT"));
    }

    [Fact]
    public void OutputDeviceNameKeepsRealUnicodeAndDropsTheRest()
    {
        Assert.Equal("Speakers (Realtek\u00ae Audio)",
            Validation.CleanOutputDeviceName("  Speakers\r\n\t(Realtek\u00ae   Audio)  "));
        // Device names are localized, so this is not the ASCII-only
        // cleaning the phone's header name gets.
        Assert.Equal("Haut-parleurs \u00e9", Validation.CleanOutputDeviceName("Haut-parleurs \u00e9"));
        // A driver supplied this string: control characters and a bidi
        // override do not reach the panel.
        Assert.Equal("Headphones", Validation.CleanOutputDeviceName("Head\u0001phones\u202e"));
        Assert.Null(Validation.CleanOutputDeviceName(null));
        Assert.Null(Validation.CleanOutputDeviceName("   "));
        Assert.Null(Validation.CleanOutputDeviceName("\u0001\u202e"));
    }

    [Fact]
    public void OutputDeviceNameIsCappedWithoutSplittingAPair()
    {
        Assert.Equal(64, Validation.CleanOutputDeviceName(new string('a', 200))!.Length);
        // An emoji that fits exactly stays; one that would straddle the
        // cap goes whole rather than leaving half a surrogate pair.
        Assert.Equal(new string('a', 62) + "\U0001F600",
            Validation.CleanOutputDeviceName(new string('a', 62) + "\U0001F600bc"));
        Assert.Equal(new string('a', 63),
            Validation.CleanOutputDeviceName(new string('a', 63) + "\U0001F600bc"));
    }

    [Theory]
    [InlineData("{\"positionMs\":0}", true, 0)]
    [InlineData("{\"positionMs\":65000}", true, 65000)]
    [InlineData("{\"positionMs\":9223372036854775807}", true, long.MaxValue)]
    [InlineData("{\"positionMs\":65000,\"extra\":1}", true, 65000)]
    [InlineData("{}", false, 0)]
    [InlineData("{\"positionMs\":-1}", false, 0)]
    [InlineData("{\"positionMs\":\"65000\"}", false, 0)]
    [InlineData("{\"positionMs\":\"soon\"}", false, 0)]
    [InlineData("{\"positionMs\":65.5}", false, 0)]
    [InlineData("{\"positionMs\":null}", false, 0)]
    [InlineData("{\"positionMs\":true}", false, 0)]
    [InlineData("{\"positionMs\":9223372036854775808}", false, 0)]
    [InlineData("{\"PositionMs\":65000}", false, 0)]
    [InlineData("[65000]", false, 0)]
    [InlineData("65000", false, 0)]
    public void SeekBodyMustBeAWholeNonNegativePosition(string json, bool valid, long expected)
    {
        using var body = JsonDocument.Parse(json);
        Assert.Equal(valid, Validation.TryParseSeekPositionMs(body.RootElement, out var positionMs));
        if (valid)
        {
            Assert.Equal(expected, positionMs);
        }
    }

    [Fact]
    public void HistoryBufferKeepsTheNewestSamplesOldestFirst()
    {
        var history = new HistoryBuffer(capacity: 3);
        Assert.Empty(history.Snapshot());
        history.Add(1);
        history.Add(2);
        history.Add(3);
        history.Add(4);
        Assert.Equal([2.0, 3.0, 4.0], history.Snapshot());
    }

    [Fact]
    public void SystemCpuPercentTreatsKernelTimeAsIncludingIdle()
    {
        // 100 total ticks (60 kernel incl. 50 idle, 40 user) -> 50% busy.
        Assert.Equal(50, CpuMath.SystemPercent(idleDelta: 50, kernelDelta: 60, userDelta: 40));
        Assert.Equal(0, CpuMath.SystemPercent(100, 100, 0));
        Assert.Equal(100, CpuMath.SystemPercent(0, 30, 70));
        Assert.Equal(0, CpuMath.SystemPercent(0, 0, 0));
    }

    [Fact]
    public void ProcessorUtilityIsCappedAt100LikeTaskManager()
    {
        // Boosting above base clock pushes % Processor Utility past 100;
        // Task Manager's headline stops at 100, and so does the panel's.
        Assert.Equal(100, CpuMath.UtilityPercent(137.5));
        Assert.Equal(100, CpuMath.UtilityPercent(100));
        Assert.Equal(42.5, CpuMath.UtilityPercent(42.5));
        Assert.Equal(0, CpuMath.UtilityPercent(0));
        Assert.Equal(0, CpuMath.UtilityPercent(-3));
        Assert.Equal(0, CpuMath.UtilityPercent(double.NaN));
    }

    [Fact]
    public void ProcessCpuPercentIsNormalizedByProcessorCount()
    {
        // One full core for one second on an 8-core machine = 12.5%.
        Assert.Equal(12.5, CpuMath.ProcessPercent(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), 8));
        Assert.Equal(0, CpuMath.ProcessPercent(TimeSpan.Zero, TimeSpan.FromSeconds(1), 8));
        Assert.Equal(0, CpuMath.ProcessPercent(TimeSpan.FromSeconds(1), TimeSpan.Zero, 8));
        Assert.Equal(100, CpuMath.ProcessPercent(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1), 8));
    }

    [Fact]
    public void NetworkRateHandlesCounterResets()
    {
        Assert.Equal(1000, CpuMath.BytesPerSecond(5000, 7000, TimeSpan.FromSeconds(2)));
        Assert.Equal(0, CpuMath.BytesPerSecond(7000, 100, TimeSpan.FromSeconds(1)));
        Assert.Equal(0, CpuMath.BytesPerSecond(0, 100, TimeSpan.Zero));
    }

    [Fact]
    public void StateSerializesWithTheExactCamelCaseContract()
    {
        var state = new StateResponse(
            "PC", 12345, 34.2, [12.0, 20.0],
            new MemoryState(17179869184, 10500000000),
            new NetworkState(6025000.0, 1200000.0, [1000.0, 2000.0], 23),
            [new DiskState("C:", "Windows", 500000000000, 182000000000)],
            [new ProcessState("chrome", 12.3, 900000000, 41.2)],
            new VolumeState(true, 64, false, "Speakers (Realtek Audio)"),
            new MediaState(true, null, null, false, null, null, null, false),
            [new ActionState("chrome", true), new ActionState("premiere", false)],
            new ProcessRankings(
                [new ProcessState("chrome", 12.3, 900000000, 41.2)],
                [
                    new ProcessState("Photoshop", 0.0, 2000000000, 0.0),
                    new ProcessState("chrome", 12.3, 900000000, 41.2),
                ],
                [new ProcessState("chrome", 12.3, 900000000, 41.2)]),
            new MediaSessionsState("auto", null, []),
            new GpuState(
                true, "NVIDIA GeForce RTX 4070", 63.5, [10.0, 63.5], "3D",
                4000000000, 12884901888, 500000000, 8589934592),
            new AppAudioState(
                true, "Speakers (Realtek Audio)",
                [new AppAudioSessionState(
                    "0123456789abcdef0123456789abcdef", "Spotify", 80, false, true)]));

        var json = JsonSerializer.Serialize(
            state, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(
            ["hostName", "uptimeSeconds", "cpuPercent", "cpuHistory", "memory", "network",
             "disks", "processes", "volume", "media", "actions",
             "processRankings", "mediaSessions", "gpu", "appAudio",
             "cpuTemperatureCelsius", "displays", "taskbarApps",
             "windowsControls", "audioDevices", "pcApps", "cpuName",
             "screenRecording", "agentAdmin"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(17179869184, root.GetProperty("memory").GetProperty("totalBytes").GetInt64());
        Assert.Equal(6025000.0, root.GetProperty("network").GetProperty("downBytesPerSecond").GetDouble());
        Assert.Equal(2, root.GetProperty("network").GetProperty("historyDownBytesPerSecond").GetArrayLength());
        Assert.Equal(23, root.GetProperty("network").GetProperty("pingMs").GetInt32());
        Assert.Equal(
            ["downBytesPerSecond", "upBytesPerSecond", "historyDownBytesPerSecond", "pingMs"],
            root.GetProperty("network").EnumerateObject().Select(p => p.Name));
        Assert.Equal("C:", root.GetProperty("disks")[0].GetProperty("name").GetString());
        Assert.Equal(182000000000, root.GetProperty("disks")[0].GetProperty("freeBytes").GetInt64());
        Assert.Equal(900000000, root.GetProperty("processes")[0].GetProperty("memoryBytes").GetInt64());
        Assert.Equal(64, root.GetProperty("volume").GetProperty("level").GetInt32());
        Assert.False(root.GetProperty("volume").GetProperty("muted").GetBoolean());
        Assert.Equal("Speakers (Realtek Audio)", root.GetProperty("volume").GetProperty("deviceName").GetString());
        Assert.Equal(
            ["available", "level", "muted", "deviceName"],
            root.GetProperty("volume").EnumerateObject().Select(p => p.Name));
        // Nothing playing: explicit nulls, not missing fields or fake text.
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("artist").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("artworkId").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("positionMs").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("durationMs").ValueKind);
        Assert.False(root.GetProperty("media").GetProperty("canSeek").GetBoolean());
        Assert.Equal(
            ["available", "title", "artist", "isPlaying", "artworkId",
             "positionMs", "durationMs", "canSeek"],
            root.GetProperty("media").EnumerateObject().Select(p => p.Name));
        Assert.False(root.GetProperty("media").GetProperty("isPlaying").GetBoolean());
        Assert.True(root.GetProperty("actions")[0].GetProperty("available").GetBoolean());
        // Appended after everything an older phone knows, the GPU list
        // after the two that were already there: still no network field
        // to be mistaken for data.
        var rankings = root.GetProperty("processRankings");
        Assert.Equal(["cpu", "ram", "gpu"], rankings.EnumerateObject().Select(p => p.Name));
        Assert.Equal(41.2, rankings.GetProperty("gpu")[0].GetProperty("gpuPercent").GetDouble());
        Assert.Equal("chrome", rankings.GetProperty("cpu")[0].GetProperty("name").GetString());
        Assert.Equal(12.3, rankings.GetProperty("cpu")[0].GetProperty("cpuPercent").GetDouble());
        Assert.Equal("Photoshop", rankings.GetProperty("ram")[0].GetProperty("name").GetString());
        Assert.Equal(2000000000, rankings.GetProperty("ram")[0].GetProperty("memoryBytes").GetInt64());
        Assert.Equal(
            ["name", "cpuPercent", "memoryBytes", "gpuPercent"],
            rankings.GetProperty("ram")[0].EnumerateObject().Select(p => p.Name));

        // Before the first process sample the field is an explicit null,
        // and the plain processes list an older phone reads is untouched.
        using var unsampled = JsonDocument.Parse(JsonSerializer.Serialize(
            state with { ProcessRankings = null },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Assert.Equal(
            JsonValueKind.Null,
            unsampled.RootElement.GetProperty("processRankings").ValueKind);
        Assert.Equal(1, unsampled.RootElement.GetProperty("processes").GetArrayLength());

        // Nothing playing is still the sessions object — automatic, no
        // selection, no rows — appended after everything an older phone
        // knows, so a newer phone can tell it from a media API that is
        // unavailable, which is the field's only null.
        var sessions = root.GetProperty("mediaSessions");
        Assert.Equal(["mode", "selectedId", "sessions"],
            sessions.EnumerateObject().Select(p => p.Name));
        Assert.Equal("auto", sessions.GetProperty("mode").GetString());
        Assert.Equal(JsonValueKind.Null, sessions.GetProperty("selectedId").ValueKind);
        Assert.Equal(0, sessions.GetProperty("sessions").GetArrayLength());
        using var unavailable = JsonDocument.Parse(JsonSerializer.Serialize(
            state with { MediaSessions = null },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Assert.Equal(
            JsonValueKind.Null,
            unavailable.RootElement.GetProperty("mediaSessions").ValueKind);

        // The GPU and the mixer, in the exact shared shape: the
        // temperature the vendor library can measure (null here), no
        // fan or clock it cannot,
        // and a session row with no process id or path in it anywhere.
        var gpu = root.GetProperty("gpu");
        Assert.Equal(
            ["available", "adapterName", "utilizationPercent", "history", "engineName",
             "dedicatedUsedBytes", "dedicatedTotalBytes",
             "sharedUsedBytes", "sharedTotalBytes", "temperatureCelsius"],
            gpu.EnumerateObject().Select(p => p.Name));
        Assert.True(gpu.GetProperty("available").GetBoolean());
        Assert.Equal("NVIDIA GeForce RTX 4070", gpu.GetProperty("adapterName").GetString());
        Assert.Equal(63.5, gpu.GetProperty("utilizationPercent").GetDouble());
        Assert.Equal(2, gpu.GetProperty("history").GetArrayLength());
        Assert.Equal("3D", gpu.GetProperty("engineName").GetString());
        Assert.Equal(12884901888, gpu.GetProperty("dedicatedTotalBytes").GetInt64());
        var appAudio = root.GetProperty("appAudio");
        Assert.Equal(["available", "deviceName", "sessions"],
            appAudio.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["id", "name", "level", "muted", "active"],
            appAudio.GetProperty("sessions")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(80, appAudio.GetProperty("sessions")[0].GetProperty("level").GetInt32());
        Assert.True(appAudio.GetProperty("sessions")[0].GetProperty("active").GetBoolean());
        // No trustworthy non-admin CPU sensor: an explicit null.
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("cpuTemperatureCelsius").ValueKind);
        Assert.Equal(JsonValueKind.Null, gpu.GetProperty("temperatureCelsius").ValueKind);

        // Unavailable is the objects with explicit nulls, not missing
        // fields: a newer phone tells this PC from an older agent, whose
        // absence is the shape's only null.
        using var none = JsonDocument.Parse(JsonSerializer.Serialize(
            state with
            {
                Gpu = new GpuState(false, null, null, [], null, null, null, null, null),
                AppAudio = new AppAudioState(false, null, []),
                ProcessRankings = state.ProcessRankings! with { Gpu = null },
            },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        Assert.False(none.RootElement.GetProperty("gpu").GetProperty("available").GetBoolean());
        Assert.Equal(JsonValueKind.Null,
            none.RootElement.GetProperty("gpu").GetProperty("utilizationPercent").ValueKind);
        Assert.Equal(0, none.RootElement.GetProperty("gpu").GetProperty("history").GetArrayLength());
        Assert.False(none.RootElement.GetProperty("appAudio").GetProperty("available").GetBoolean());
        Assert.Equal(JsonValueKind.Null,
            none.RootElement.GetProperty("processRankings").GetProperty("gpu").ValueKind);
    }
    [Fact]
    public void PlayingTimelineAndMissingPingSerializeAsTheContract()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        using var media = JsonDocument.Parse(JsonSerializer.Serialize(
            new MediaState(true, "Track", "Artist", true, null, 65000, 180000, true), options));
        Assert.Equal(65000, media.RootElement.GetProperty("positionMs").GetInt64());
        Assert.Equal(180000, media.RootElement.GetProperty("durationMs").GetInt64());
        Assert.True(media.RootElement.GetProperty("canSeek").GetBoolean());

        // No fresh ping and no device name are explicit nulls, so a newer
        // phone can tell "not measured" from a field an older agent lacks.
        using var network = JsonDocument.Parse(JsonSerializer.Serialize(
            new NetworkState(0, 0, [], null), options));
        Assert.Equal(JsonValueKind.Null, network.RootElement.GetProperty("pingMs").ValueKind);
        using var volume = JsonDocument.Parse(JsonSerializer.Serialize(
            new VolumeState(false, 0, false, null), options));
        Assert.Equal(JsonValueKind.Null, volume.RootElement.GetProperty("deviceName").ValueKind);
    }
}
