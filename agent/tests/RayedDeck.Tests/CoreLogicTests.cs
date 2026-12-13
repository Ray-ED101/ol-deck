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
    public void ActionAllowlistIsExactlyTheFixedSet()
    {
        string[] expected =
        [
            "chrome", "vscode", "files", "premiere", "lock-pc", "task-manager",
            "settings", "mute-volume", "media-previous", "media-play-pause", "media-next",
        ];
        Assert.Equal(expected, DeckActions.All);
        Assert.All(expected, id => Assert.True(DeckActions.IsKnown(id)));

        // Nothing a phone could use to run its own command gets through.
        foreach (var bad in new[] { "shutdown", "cmd", "C:\\Windows\\System32\\cmd.exe", "chrome ", "CHROME", "", null })
        {
            Assert.False(DeckActions.IsKnown(bad));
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
            new NetworkState(6025000.0, 1200000.0, [1000.0, 2000.0]),
            [new DiskState("C:", "Windows", 500000000000, 182000000000)],
            [new ProcessState("chrome", 12.3, 900000000)],
            new VolumeState(true, 64, false),
            new MediaState(true, null, null, false),
            [new ActionState("chrome", true), new ActionState("premiere", false)]);

        var json = JsonSerializer.Serialize(
            state, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal(
            ["hostName", "uptimeSeconds", "cpuPercent", "cpuHistory", "memory", "network",
             "disks", "processes", "volume", "media", "actions"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal(17179869184, root.GetProperty("memory").GetProperty("totalBytes").GetInt64());
        Assert.Equal(6025000.0, root.GetProperty("network").GetProperty("downBytesPerSecond").GetDouble());
        Assert.Equal(2, root.GetProperty("network").GetProperty("historyDownBytesPerSecond").GetArrayLength());
        Assert.Equal("C:", root.GetProperty("disks")[0].GetProperty("name").GetString());
        Assert.Equal(182000000000, root.GetProperty("disks")[0].GetProperty("freeBytes").GetInt64());
        Assert.Equal(900000000, root.GetProperty("processes")[0].GetProperty("memoryBytes").GetInt64());
        Assert.Equal(64, root.GetProperty("volume").GetProperty("level").GetInt32());
        Assert.False(root.GetProperty("volume").GetProperty("muted").GetBoolean());
        // Nothing playing: explicit nulls, not missing fields or fake text.
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("media").GetProperty("artist").ValueKind);
        Assert.False(root.GetProperty("media").GetProperty("isPlaying").GetBoolean());
        Assert.True(root.GetProperty("actions")[0].GetProperty("available").GetBoolean());
    }
}
