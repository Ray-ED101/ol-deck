using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The per-app mixer without a sound card: the ids a session
/// wears and when they are forgotten, what a row is called, the order
/// rows stand in, and the one body a phone may send to move one.</summary>
public class AppAudioTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static AppAudioSessionKey Key(
        string instance = "instance-1", uint pid = 100, long? start = 12345,
        string device = "device-1", bool system = false) =>
        new(device, instance, pid, start, system);

    [Fact]
    public void ASessionKeepsItsIdWhileItLivesAndOnlyWhileItLives()
    {
        var registry = new AppAudioSessionRegistry();
        var spotify = Key();
        var chrome = Key("instance-2", pid: 200);
        var first = registry.Reconcile([spotify, chrome]);
        Assert.Equal(2, registry.Count);
        Assert.All(first.Values, id => Assert.True(CustomAppRules.IsValidId(id)));
        Assert.NotEqual(first[spotify], first[chrome]);

        // The same reading again is the same ids, in any order.
        var again = registry.Reconcile([chrome, spotify]);
        Assert.Equal(first[spotify], again[spotify]);
        Assert.Equal(first[chrome], again[chrome]);

        // Chrome closes: pruned at that reading, so the map is only ever
        // the device as it last read.
        var left = registry.Reconcile([spotify]);
        Assert.Equal(1, registry.Count);
        Assert.False(left.ContainsKey(chrome));
        Assert.Equal(first[spotify], left[spotify]);

        // And a session that comes back is a new session with a fresh id,
        // never the stale one a phone might still be holding.
        var back = registry.Reconcile([spotify, chrome]);
        Assert.NotEqual(first[chrome], back[chrome]);
    }

    [Fact]
    public void AReusedProcessIdOrANewDeviceIsADifferentSession()
    {
        var registry = new AppAudioSessionRegistry();
        var original = Key();
        var first = registry.Reconcile([original]);

        // The process id reused by a later process, the same instance
        // words on another device, and a new instance of the same app:
        // three other sessions, none of them the first.
        foreach (var other in new[]
        {
            Key(start: 99999),
            Key(device: "device-2"),
            Key("instance-9"),
            Key(system: true),
        })
        {
            var ids = registry.Reconcile([original, other]);
            Assert.Equal(first[original], ids[original]);
            Assert.NotEqual(first[original], ids[other]);
        }
    }

    [Fact]
    public void IdsAreRandomShapedAndNeverRepeated()
    {
        // A generator that collides, then offers a path, then behaves:
        // the registry takes only an unused id in the issued shape.
        var offered = new Queue<string>(
            [Id, Id, "C:\\Windows\\System32\\calc.exe", new string('b', 32)]);
        var registry = new AppAudioSessionRegistry(() => offered.Dequeue());
        var ids = registry.Reconcile([Key(), Key("instance-2", pid: 200)]);
        Assert.Equal([Id, new string('b', 32)], ids.Values.Order());
    }

    [Fact]
    public void RowsAreNamedPlainlyAndNeverByAPath()
    {
        Assert.Equal("System sounds", AppAudioNames.Display(
            true, @"@%SystemRoot%\System32\AudioSrv.Dll,-202", "svchost"));
        Assert.Equal("Spotify", AppAudioNames.Display(false, "Spotify", "Spotify"));
        Assert.Equal("Google Chrome", AppAudioNames.Display(false, " Google Chrome ", "chrome"));
        // A resource reference, a path, an executable and a URL are not
        // names: the process is named instead, as the switcher names it.
        Assert.Equal("Chrome", AppAudioNames.Display(
            false, @"@C:\Program Files\Chrome\chrome.exe,-123", "chrome"));
        Assert.Equal("Edge", AppAudioNames.Display(false, @"C:\edge\msedge.exe", "msedge"));
        Assert.Equal("Firefox", AppAudioNames.Display(false, "firefox.exe", "firefox"));
        Assert.Equal("VLC", AppAudioNames.Display(false, "https://example.com/vlc", "vlc"));
        Assert.Equal("Night Player", AppAudioNames.Display(false, "", "NightPlayer"));
        Assert.Equal("Night Player", AppAudioNames.Display(false, null, "NightPlayer"));
        // Nothing readable anywhere is a plain row that still works.
        Assert.Equal("App", AppAudioNames.Display(false, "!!!", null));
        Assert.Equal("App", AppAudioNames.Display(false, null, ""));
        // Another program's string is cleaned and capped, controls and
        // bidi overrides dropped.
        Assert.Equal("Spo tify", AppAudioNames.Display(false, "Spo\u0001\u202E tify", null));
        Assert.Equal(60, AppAudioNames.Display(false, new string('x', 200), null).Length);
    }

    [Fact]
    public void OneRowPerSessionDuplicatesToldApartActiveFirst()
    {
        var rows = AppAudioRules.Order(
        [
            new AppAudioSessionReading(new string('c', 32), "Chrome", 50, false, false),
            new AppAudioSessionReading(new string('a', 32), "Chrome", 80, false, false),
            new AppAudioSessionReading(new string('b', 32), "Spotify", 70, true, true),
            new AppAudioSessionReading(new string('d', 32), "System sounds", 100, false, false),
        ]);

        // The sounding session first, then the name; the two Chromes are
        // two rows with their own levels, never grouped into a slider
        // that would move both while naming one.
        Assert.Equal(["Spotify", "Chrome", "Chrome (2)", "System sounds"],
            rows.Select(r => r.Name));
        Assert.Equal(80, rows[1].Level);
        Assert.Equal(50, rows[2].Level);
        Assert.True(rows[0].Muted);

        // A duplicate keeps its number while it lives: the other session
        // starting to sound moves the rows, not the names.
        var sounding = AppAudioRules.Order(
        [
            new AppAudioSessionReading(new string('c', 32), "Chrome", 50, false, true),
            new AppAudioSessionReading(new string('a', 32), "Chrome", 80, false, false),
        ]);
        Assert.Equal(["Chrome (2)", "Chrome"], sounding.Select(r => r.Name));

        // A level outside the wire's range cannot reach the phone.
        Assert.Equal(100, AppAudioRules.Order(
            [new AppAudioSessionReading(Id, "App", 140, false, true)])[0].Level);
        Assert.Empty(AppAudioRules.Order([]));
    }

    private static bool Parse(string json, out AppVolumeRequest? request)
    {
        using var body = JsonDocument.Parse(json);
        return Validation.TryParseAppVolume(body.RootElement, out request);
    }

    [Fact]
    public void AVolumeBodyIsAnIdAndARealChange()
    {
        Assert.True(Parse($$"""{"id":"{{Id}}","level":40}""", out var level));
        Assert.Equal(new AppVolumeRequest(Id, 40, null), level);
        Assert.True(Parse($$"""{"id":"{{Id}}","muted":true}""", out var muted));
        Assert.Equal(new AppVolumeRequest(Id, null, true), muted);
        Assert.True(Parse($$"""{"id":"{{Id}}","level":0,"muted":false}""", out var both));
        Assert.Equal(new AppVolumeRequest(Id, 0, false), both);
        // Null is absent, for a writer that sends both fields always.
        Assert.True(Parse($$"""{"id":"{{Id}}","level":100,"muted":null}""", out var nulled));
        Assert.Equal(new AppVolumeRequest(Id, 100, null), nulled);
    }

    [Theory]
    [InlineData("""{"level":40}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":null,"muted":null}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":-1}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":101}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":40.5}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":"40"}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","muted":1}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","muted":"true"}""")]
    [InlineData("""{"id":100,"level":40}""")]
    [InlineData("""{"id":"100","level":40}""")]
    [InlineData("""{"id":"C:\\Windows\\calc.exe","level":40}""")]
    [InlineData("""{"id":"0123456789ABCDEF0123456789ABCDEF","level":40}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":40,"pid":100}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":40,"path":"x"}""")]
    [InlineData("""{"id":"0123456789abcdef0123456789abcdef","level":40,"level":50}""")]
    [InlineData("""[]""")]
    [InlineData("""null""")]
    [InlineData("""40""")]
    public void AVolumeBodyThatIsAnythingElseIsRefused(string json) =>
        Assert.False(Parse(json, out _));

    [Fact]
    public void TheAnswerSerializesAsTheSharedContract()
    {
        var json = JsonSerializer.Serialize(
            new AppVolumeResponse(true, Id, 40, true),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        Assert.Equal($$"""{"ok":true,"id":"{{Id}}","level":40,"muted":true}""", json);
    }
}
