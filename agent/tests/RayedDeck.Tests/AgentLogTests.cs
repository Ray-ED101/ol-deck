using RayedDeck.Core;

namespace RayedDeck.Tests;

public class AgentLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rayed-deck-tests-").FullName;
    private string LogDir => Path.Combine(_dir, "logs");

    private static readonly DateTimeOffset Now = new(2026, 12, 14, 1, 2, 3, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void EventsAreOneTimestampedLineEach()
    {
        var log = new AgentLog(LogDir, clock: () => Now);
        log.Write(AgentLogLevel.Info, "agent-started", "version=0.4.0");
        log.Write(AgentLogLevel.Warning, "public-network");
        log.Write(AgentLogLevel.Info, "not a fixed name!", "count=2");

        Assert.Equal([
            "2026-12-14T01:02:03Z info agent-started version=0.4.0",
            "2026-12-14T01:02:03Z warning public-network",
            "2026-12-14T01:02:03Z info event count=2",
        ], log.RecentLines());
    }

    [Theory]
    [InlineData("token=abc123", "token=[redacted]")]
    [InlineData("code: 483920", "code=[redacted]")]
    [InlineData("Authorization=BearerXYZ", "Authorization=[redacted]")]
    [InlineData("Bearer abcdefghij", "[redacted]")]
    [InlineData("483920", "[redacted]")] // a pairing code's shape
    [InlineData(@"C:\Program Files\obs\obs64.exe", "[path]")]
    [InlineData(@"C:\Tools\obs64.exe", "[path]")]
    [InlineData(@"\\nas\tools\obs64.exe", "[path]")]
    [InlineData("title=Some Song Or Other", "title=[redacted]")]
    [InlineData("artist: Some Singer", "artist=[redacted]")]
    [InlineData("0123456789abcdef0123456789abcdef", "[redacted]")] // an opaque id
    [InlineData("version=0.4.0 port=8767 count=24", "version=0.4.0 port=8767 count=24")]
    [InlineData("kind=port-in-use", "kind=port-in-use")]
    public void RedactionTakesSecretsAndKeepsFacts(string detail, string expected) =>
        Assert.Equal(expected, AgentLog.Redact(detail));

    [Fact]
    public void SecretsNeverReachTheFileEvenFromACarelessCaller()
    {
        var log = new AgentLog(LogDir, clock: () => Now);
        log.Write(AgentLogLevel.Info, "pairing-succeeded",
            @"token=supersecrettokenvalue code=483920 C:\Tools\obs64.exe title=A Song");
        var onDisk = File.ReadAllText(Path.Combine(LogDir, "agent.log"));
        Assert.DoesNotContain("supersecrettokenvalue", onDisk);
        Assert.DoesNotContain("483920", onDisk);
        Assert.DoesNotContain("obs64", onDisk);
        Assert.DoesNotContain("A Song", onDisk);
    }

    [Fact]
    public void DetailsAreOneLineAndCapped()
    {
        Assert.Equal("one two three", AgentLog.Redact("one\ntwo\r\n  three"));
        Assert.Equal(string.Empty, AgentLog.Redact(null));
        Assert.Equal(string.Empty, AgentLog.Redact("   "));
        Assert.True(AgentLog.Redact(string.Join(" ", Enumerable.Repeat("word", 200))).Length
            <= AgentLog.MaxDetailLength);
    }

    [Fact]
    public void TheLogRotatesAndStaysBounded()
    {
        var log = new AgentLog(LogDir, maxBytes: 512, maxFiles: 3, clock: () => Now);
        for (var i = 0; i < 200; i++)
        {
            log.Write(AgentLogLevel.Info, "agent-started", $"count={i}");
        }

        var files = Directory.GetFiles(LogDir);
        Assert.Equal(3, files.Length);
        Assert.All(files, file => Assert.True(new FileInfo(file).Length <= 512));
        // The newest event survived, the oldest is long gone, and the
        // history reads oldest first across the rotation.
        var lines = log.RecentLines(maxLines: 1000);
        Assert.Contains("count=199", lines[^1]);
        Assert.DoesNotContain(lines, line => line.EndsWith("count=0"));
        var counts = lines.Select(line => int.Parse(line.Split("count=")[1])).ToList();
        Assert.Equal(counts.OrderBy(c => c), counts);
    }

    [Fact]
    public void RecentLinesAreBoundedAndAnAbsentLogIsEmpty()
    {
        var log = new AgentLog(LogDir, clock: () => Now);
        Assert.Empty(log.RecentLines());
        for (var i = 0; i < 20; i++)
        {
            log.Write(AgentLogLevel.Info, "agent-started", $"count={i}");
        }

        var recent = log.RecentLines(maxLines: 5);
        Assert.Equal(5, recent.Count);
        Assert.Contains("count=19", recent[^1]);
    }

    [Fact]
    public void ALogThatCannotBeWrittenNeverCrashesTheAgent()
    {
        // A file where the log directory has to go.
        File.WriteAllText(LogDir, "not a directory");
        var log = new AgentLog(LogDir, clock: () => Now);
        log.Write(AgentLogLevel.Error, "startup-failed", "kind=port-in-use");
        Assert.Empty(log.RecentLines());
    }

    [Fact]
    public void DiagnosticsCarryCountsAndStatesOnly()
    {
        var report = new AgentDiagnostics(
            "0.4.0", "Microsoft Windows 11.0.26100", "X64", 8767,
            UptimeSeconds: 3600, PairedDeviceCount: 1, CustomAppCount: 3,
            AutoStartEnabled: true, NetworkCategory.Public,
            ["2026-12-14T01:02:03Z warning public-network"]).Format();

        Assert.Contains("Version: 0.4.0", report);
        Assert.Contains("Port: 8767", report);
        Assert.Contains("Paired devices: 1", report);
        Assert.Contains("PC apps: 3", report);
        Assert.Contains("Start with Windows: on", report);
        Assert.Contains("Network category: Public", report);
        Assert.Contains("public-network", report);
    }
}

public class NetworkCategoryTests
{
    private const string Ethernet = "{11111111-2222-3333-4444-555555555555}";
    private const string Vpn = "{aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee}";

    [Theory]
    [InlineData(0, NetworkCategory.Public)]
    [InlineData(1, NetworkCategory.Private)]
    [InlineData(2, NetworkCategory.Domain)]
    [InlineData(3, NetworkCategory.Unknown)]
    [InlineData(-1, NetworkCategory.Unknown)]
    public void WindowsCategoriesMapAndAnythingElseIsUnknown(int windows, NetworkCategory expected) =>
        Assert.Equal(expected, NetworkCategories.FromWindowsCategory(windows));

    [Fact]
    public void OnlyTheChosenAdaptersCategoryCounts()
    {
        // The real setup: a VPN on Public beside a Private home
        // connection is not a warning, and the other way round is.
        var readings = new[]
        {
            new AdapterNetworkCategory(Vpn, NetworkCategory.Public),
            new AdapterNetworkCategory(Ethernet, NetworkCategory.Private),
        };
        Assert.Equal(NetworkCategory.Private, NetworkCategories.ForAdapter(Ethernet, readings));
        Assert.Equal(NetworkCategory.Public, NetworkCategories.ForAdapter(Vpn, readings));
    }

    [Fact]
    public void AdapterIdsMatchAcrossBracesAndCase()
    {
        var readings = new[]
        {
            new AdapterNetworkCategory("11111111-2222-3333-4444-555555555555", NetworkCategory.Public),
        };
        Assert.Equal(NetworkCategory.Public, NetworkCategories.ForAdapter(Ethernet, readings));
        Assert.Equal(NetworkCategory.Public,
            NetworkCategories.ForAdapter(Ethernet.ToUpperInvariant(), readings));
    }

    [Fact]
    public void NoReadingIsUnknownNeverAWarning()
    {
        Assert.Equal(NetworkCategory.Unknown, NetworkCategories.ForAdapter(Ethernet, []));
        Assert.Equal(NetworkCategory.Unknown, NetworkCategories.ForAdapter(null,
            [new AdapterNetworkCategory(Ethernet, NetworkCategory.Public)]));
        Assert.Equal(NetworkCategory.Unknown, NetworkCategories.ForAdapter("Ethernet",
            [new AdapterNetworkCategory(Ethernet, NetworkCategory.Public)]));
    }

    [Fact]
    public void DisagreeingConnectionsOnOneAdapterSayPublicOutLoud()
    {
        var readings = new[]
        {
            new AdapterNetworkCategory(Ethernet, NetworkCategory.Private),
            new AdapterNetworkCategory(Ethernet, NetworkCategory.Public),
        };
        Assert.Equal(NetworkCategory.Public, NetworkCategories.ForAdapter(Ethernet, readings));
        Assert.Equal(NetworkCategory.Private, NetworkCategories.ForAdapter(Ethernet,
        [
            new AdapterNetworkCategory(Ethernet, NetworkCategory.Unknown),
            new AdapterNetworkCategory(Ethernet, NetworkCategory.Private),
        ]));
    }
}
