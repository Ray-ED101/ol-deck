using System.Runtime.InteropServices;
using System.Text.Json;
using RayedDeck.Agent;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.7 sections 1 to 3 on the agent side, where they are
/// pure: which fixed actions are apps, the new wire fields, location's
/// gates, night light's exact two shapes and every refusal beside
/// them, focus assist's profiles, the VPN choice, the RAS layouts'
/// sizes, and the DDC/CI throttle's latest-wins rule. The Windows
/// calls themselves — registry, COM, RAS, DDC/CI, process windows —
/// are not proven by any of this; Linux is not Windows runtime proof,
/// and the real PC is.</summary>
public class V077Tests
{
    private const string Opaque = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void TheAppActionsAreTheAppsAndNothingElse()
    {
        Assert.Equal(
            ["chrome", "brave", "edge", "vscode", "files", "premiere",
             "photoshop", "notepad", "calculator", "task-manager", "settings"],
            DeckActions.AppIds);
        Assert.All(DeckActions.AppIds, id => Assert.True(DeckActions.IsApp(id)));
        // A control of the PC has no app to close.
        foreach (var id in new[]
                 {
                     "mute-volume", "lock-pc", "sleep-pc", "display-off",
                     "media-previous", "media-play-pause", "media-next", "shutdown",
                 })
        {
            Assert.False(DeckActions.IsApp(id));
        }

        Assert.False(DeckActions.IsApp(null));
        Assert.All(DeckActions.AppIds, id => Assert.Contains(id, DeckActions.All));
    }

    [Fact]
    public void TheNewWireFieldsSerializeByTheirContractNames()
    {
        var state = new StateResponse(
            "PC", 1, 1, [], new MemoryState(1, 1),
            new NetworkState(0, 0, [], null), [], [],
            new VolumeState(false, 0, false, null),
            new MediaState(false, null, null, false, null, null, null, false),
            [new ActionState("chrome", true, true), new ActionState("mute-volume", true)],
            null, null, null, null,
            WindowsControls:
            [
                new WindowsControlState("vpn", true, true, "Home"),
                new WindowsControlState("network", false, null, "Unavailable"),
                new WindowsControlState("project", true, null),
            ],
            PcApps: [new PcAppState(Opaque, "OBS", true)]);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(state,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var root = doc.RootElement;
        Assert.Equal(["id", "label", "running"],
            root.GetProperty("pcApps")[0].EnumerateObject().Select(p => p.Name));
        Assert.True(root.GetProperty("pcApps")[0].GetProperty("running").GetBoolean());
        Assert.Equal(["id", "available", "running"],
            root.GetProperty("actions")[0].EnumerateObject().Select(p => p.Name));
        Assert.True(root.GetProperty("actions")[0].GetProperty("running").GetBoolean());
        // Not an app is null, never a guessed false.
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("actions")[1].GetProperty("running").ValueKind);
        Assert.Equal(["id", "available", "active", "detail"],
            root.GetProperty("windowsControls")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Home",
            root.GetProperty("windowsControls")[0].GetProperty("detail").GetString());
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("windowsControls")[2].GetProperty("active").ValueKind);
        // The legacy taskbar field is still in the shape.
        Assert.Equal(JsonValueKind.Null, root.GetProperty("taskbarApps").ValueKind);

        static List<string> Names<T>(T value)
        {
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(value,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            return json.RootElement.EnumerateObject().Select(p => p.Name).ToList();
        }

        Assert.Equal(["ok", "id", "running", "message"],
            Names(new CustomAppToggleResponse(false, Opaque, true, "still running")));
        Assert.Equal(["ok", "message", "active"],
            Names(new WindowsControlResponse(true, "on", true)));
        Assert.Equal(["ok", "message", "running"],
            Names(new ActionResponse(false, "still running", true)));
    }

    [Fact]
    public void NoCatalogueOffersATaskbarTileAndEveryAppSaysItToggles()
    {
        var all = TileCatalogue.All(DeckActions.DefaultHomeShortcutIds, ["C:"],
            [TileCatalogue.PcApp(Opaque, "OBS", "obs64.exe")]);
        Assert.DoesNotContain(all, e => e.Kind == TileKind.TaskbarApp);
        Assert.DoesNotContain(all, e =>
            e.Detail.Contains("taskbar", StringComparison.OrdinalIgnoreCase));
        var apps = all.Where(e => e.Kind == TileKind.Action
            && DeckActions.IsApp(e.Config.ActionId)).ToList();
        Assert.Equal(DeckActions.AppIds.Count, apps.Count);
        Assert.All(apps, e => Assert.Contains("closes it gracefully", e.Detail));
        Assert.Contains("closes it gracefully",
            all.Single(e => e.Kind == TileKind.PcApp).Detail);
        // A saved taskbar tile is still a tile validation accepts.
        Assert.NotNull(PanelLayoutRules.ValidTile(new PanelTile(
            "t", TileKind.TaskbarApp, new GridRect(0, 0, 12, 12),
            new TileConfig { TaskbarId = Opaque, TaskbarLabel = "Chrome" })));
    }

    [Fact]
    public void LocationMovesOnlyWherePolicyAndDeviceAllowIt()
    {
        Assert.Equal(new ToggleReading(true, true),
            LocationRules.Evaluate(null, null, "Allow", "Allow"));
        Assert.Equal(new ToggleReading(true, false),
            LocationRules.Evaluate(0, 0, "Allow", "Deny"));
        // Policy locks, with only the state the lock itself proves.
        Assert.Equal(new ToggleReading(false, false, "Policy locked", "policy-locked"),
            LocationRules.Evaluate(1, null, "Allow", "Allow"));
        Assert.Equal(new ToggleReading(false, false, "Policy locked", "policy-locked"),
            LocationRules.Evaluate(null, 2, "Allow", "Allow"));
        Assert.Equal(true, LocationRules.Evaluate(null, 1, "Allow", "Deny").Active);
        Assert.Equal(false, LocationRules.Evaluate(null, 1, "Deny", "Allow").Active);
        Assert.Null(LocationRules.Evaluate(null, 1, null, "Allow").Active);
        Assert.All(
            new[]
            {
                LocationRules.Evaluate(1, null, "Allow", "Allow"),
                LocationRules.Evaluate(null, 1, "Allow", "Allow"),
                LocationRules.Evaluate(null, 2, "Allow", "Allow"),
            },
            reading => Assert.False(reading.Available));
        // The device switch is an administrator's.
        Assert.Equal(new ToggleReading(false, false, "Device off", "device-off"),
            LocationRules.Evaluate(null, null, "Deny", "Allow"));
        // Missing, wrong-typed and unrecognised are cannot-say, whole.
        foreach (var reading in new[]
                 {
                     LocationRules.Evaluate(null, null, null, "Allow"),
                     LocationRules.Evaluate(null, null, "Allow", null),
                     LocationRules.Evaluate(null, null, "Allow", "Maybe"),
                     LocationRules.Evaluate(null, null, "allow", "Allow"),
                     LocationRules.Evaluate(null, null, "Allow", 1),
                     LocationRules.Evaluate("1", null, "Allow", "Allow"),
                     LocationRules.Evaluate(null, 7, "Allow", "Allow"),
                     LocationRules.Evaluate(null, 1L, "Allow", "Allow"),
                 })
        {
            Assert.False(reading.Available);
            Assert.Null(reading.Active);
        }

        Assert.Equal("Allow", LocationRules.ConsentWord(true));
        Assert.Equal("Deny", LocationRules.ConsentWord(false));
    }

    private static byte[] NightBlob(bool on)
    {
        var data = new byte[on ? 43 : 41];
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(i + 1);
        }

        data[18] = on ? (byte)0x15 : (byte)0x13;
        data[22] = 0x00;
        if (on)
        {
            data[23] = 0x10;
            data[24] = 0x00;
        }

        return data;
    }

    [Fact]
    public void NightLightTurnsOneKnownShapeIntoTheOtherWhole()
    {
        var off = NightBlob(false);
        Assert.Equal(false, NightLightBlob.Active(off));
        var turnedOn = NightLightBlob.Toggle(off);
        Assert.Equal(true, turnedOn.Target);
        var on = turnedOn.Data!;
        Assert.Equal(43, on.Length);
        Assert.Equal(true, NightLightBlob.Active(on));
        Assert.Equal((0x15, 0x00, 0x10, 0x00), (on[18], on[22], on[23], on[24]));
        // Every other byte preserved: the head, the tail behind the
        // inserted field, and only the change counter nudged.
        Assert.Equal(off[..10], on[..10]);
        Assert.Equal(off[10] + 1, on[10]);
        Assert.Equal(off[11..18], on[11..18]);
        Assert.Equal(off[19..22], on[19..22]);
        Assert.Equal(off[23..41], on[25..43]);

        var known = NightBlob(true);
        Assert.Equal(true, NightLightBlob.Active(known));
        var turnedOff = NightLightBlob.Toggle(known);
        Assert.Equal(false, turnedOff.Target);
        var back = turnedOff.Data!;
        Assert.Equal(41, back.Length);
        Assert.Equal(false, NightLightBlob.Active(back));
        Assert.Equal((0x13, 0x00), (back[18], back[22]));
        Assert.Equal(known[..10], back[..10]);
        Assert.Equal(known[10] + 1, back[10]);
        Assert.Equal(known[11..18], back[11..18]);
        Assert.Equal(known[19..22], back[19..22]);
        Assert.Equal(known[25..43], back[23..41]);

        // The counter is the first of its five bytes with room to move.
        var full = NightBlob(false);
        full[10] = 0xFF;
        full[11] = 0xFF;
        full[12] = 5;
        var nudged = NightLightBlob.Toggle(full).Data!;
        Assert.Equal(((byte)0xFF, (byte)0xFF, (byte)6), (nudged[10], nudged[11], nudged[12]));
        Assert.Equal(full[13..15], nudged[13..15]);
    }

    [Fact]
    public void NightLightRefusesEveryShapeItDoesNotUnderstand()
    {
        Assert.Equal("missing", NightLightBlob.Toggle(null).Diagnostic);
        Assert.Null(NightLightBlob.Active(null));
        var shapes = new List<byte[]>
        {
            Array.Empty<byte>(),
            new byte[40],
            new byte[42],
            new byte[44],
            // An older or copied blob of a known length, markers aside.
            new byte[41],
            new byte[43],
        };
        foreach (var (index, value) in new[]
                 {
                     (18, (byte)0x15), (22, (byte)1),
                 })
        {
            var broken = NightBlob(false);
            broken[index] = value;
            shapes.Add(broken);
        }

        foreach (var (index, value) in new[]
                 {
                     (18, (byte)0x13), (22, (byte)1), (23, (byte)0x11), (24, (byte)1),
                 })
        {
            var broken = NightBlob(true);
            broken[index] = value;
            shapes.Add(broken);
        }

        foreach (var shape in shapes)
        {
            Assert.Null(NightLightBlob.Active(shape));
            var refused = NightLightBlob.Toggle(shape);
            Assert.Null(refused.Data);
            Assert.Null(refused.Target);
            Assert.Equal("unknown-shape", refused.Diagnostic);
        }

        // A counter with nowhere to go is a refusal, not a carry.
        var exhausted = NightBlob(true);
        for (var i = 10; i <= 14; i++)
        {
            exhausted[i] = 0xFF;
        }

        Assert.Equal(true, NightLightBlob.Active(exhausted));
        Assert.Equal("counter-exhausted", NightLightBlob.Toggle(exhausted).Diagnostic);
        Assert.Null(NightLightBlob.Toggle(exhausted).Data);
    }

    [Fact]
    public void FocusAssistIsTheEffectiveProfileNamed()
    {
        Assert.Equal(new ToggleReading(true, false, "Off"),
            FocusAssistRules.Evaluate(FocusAssistRules.Unrestricted));
        Assert.Equal(new ToggleReading(true, true, "Priority only"),
            FocusAssistRules.Evaluate(FocusAssistRules.PriorityOnly));
        Assert.Equal(new ToggleReading(true, true, "Alarms only"),
            FocusAssistRules.Evaluate(FocusAssistRules.AlarmsOnly));
        foreach (var profile in new[] { null, "", "Microsoft.QuietHoursProfile.Other" })
        {
            var reading = FocusAssistRules.Evaluate(profile);
            Assert.False(reading.Available);
            Assert.Null(reading.Active);
        }

        // v0.7.8 cycles all three modes; the boolean tile this test
        // was written for could show alarms only but never ask for it.
        Assert.Equal(FocusAssistRules.PriorityOnly,
            FocusAssistRules.NextProfile(FocusAssistRules.Unrestricted));
        Assert.Equal(FocusAssistRules.AlarmsOnly,
            FocusAssistRules.NextProfile(FocusAssistRules.PriorityOnly));
        Assert.Equal(FocusAssistRules.Unrestricted,
            FocusAssistRules.NextProfile(FocusAssistRules.AlarmsOnly));
        Assert.True(FocusAssistRules.IsRestricted(FocusAssistRules.AlarmsOnly));
        Assert.False(FocusAssistRules.IsRestricted(FocusAssistRules.Unrestricted));
        Assert.False(FocusAssistRules.IsRestricted(null));
    }

    [Fact]
    public void TheVpnTileMeansOneDeterministicNamedConnection()
    {
        static VpnEntry Entry(string name, bool allUsers = false, string? book = null) =>
            new(name, allUsers, book ?? (allUsers ? "pc.pbk" : "user.pbk"));

        var none = VpnSelectionRules.Select([], [new VpnConnection(0, "Ghost", "user.pbk")]);
        Assert.Equal((false, (bool?)null, "No Windows VPN"),
            (none.Available, none.Active, none.Detail));

        // None connected: this account's first by name, named before
        // the tap, whatever order RAS enumerated them in.
        var chosen = VpnSelectionRules.Select(
            [Entry("Zulu"), Entry("Alpha", allUsers: true), Entry("Bravo")], []);
        Assert.Equal(("Bravo", (bool?)false, "Bravo"),
            (chosen.Target!.Name, chosen.Active, chosen.Detail));

        // A connected one is the target, and the first connected in
        // the same order where two are.
        var connected = VpnSelectionRules.Select(
            [Entry("Bravo"), Entry("Alpha")],
            [new VpnConnection(0, "Bravo", "user.pbk"),
             new VpnConnection(1, "Alpha", "user.pbk")]);
        Assert.Equal(("Alpha", (bool?)true, 1),
            (connected.Target!.Name, connected.Active, connected.Connection!.Index));

        // A whole-PC duplicate is qualified only where it must be.
        var duplicate = VpnSelectionRules.Select(
            [Entry("Home"), Entry("Home", allUsers: true)],
            [new VpnConnection(0, "Home", "pc.pbk")]);
        Assert.Equal("Home (this PC)", duplicate.Detail);
        Assert.True(duplicate.Target!.AllUsers);
        Assert.Equal("Home", VpnSelectionRules.Select(
            [Entry("Home", allUsers: true)], []).Detail);

        // No phonebook and one name matches; no phonebook and two
        // entries of the name, a phonebook nobody has, and a
        // connection that is no qualifying VPN are all ignored rather
        // than guessed at or hung up.
        Assert.Equal(true, VpnSelectionRules.Select(
            [Entry("Home")], [new VpnConnection(0, "Home", null)]).Active);
        Assert.Equal(false, VpnSelectionRules.Select(
            [Entry("Home"), Entry("Home", allUsers: true)],
            [new VpnConnection(0, "Home", null)]).Active);
        Assert.Equal(false, VpnSelectionRules.Select(
            [Entry("Home")], [new VpnConnection(0, "Home", "elsewhere.pbk")]).Active);
        Assert.Equal(false, VpnSelectionRules.Select(
            [Entry("Home")], [new VpnConnection(0, "Dial-up", "user.pbk")]).Active);
    }

    [Fact]
    public void TheRasLayoutsAreTheSdksWhole()
    {
        if (IntPtr.Size != 8)
        {
            return; // The agent ships win-x64; these are its sizes.
        }

        Assert.Equal(1048, Marshal.SizeOf<RasNative.EntryName>());
        Assert.Equal(520, (int)Marshal.OffsetOf<RasNative.EntryName>("Flags"));
        // Packed to four: the handle follows the size with no gap, and
        // every field behind it is where Windows put it.
        Assert.Equal(1388, Marshal.SizeOf<RasNative.Connection>());
        Assert.Equal(4, (int)Marshal.OffsetOf<RasNative.Connection>("Handle"));
        Assert.Equal(12, (int)Marshal.OffsetOf<RasNative.Connection>("Entry"));
        Assert.Equal(1340, (int)Marshal.OffsetOf<RasNative.Connection>("SubEntry"));
        Assert.Equal(1364, (int)Marshal.OffsetOf<RasNative.Connection>("Luid"));
        Assert.Equal(608, Marshal.SizeOf<RasNative.ConnectionStatus>());
        Assert.Equal(564, (int)Marshal.OffsetOf<RasNative.ConnectionStatus>("Local"));
        Assert.Equal(2120, Marshal.SizeOf<RasNative.DialParams>());
        Assert.Equal(2100, (int)Marshal.OffsetOf<RasNative.DialParams>("CallbackId"));
        Assert.Equal(2112,
            (int)Marshal.OffsetOf<RasNative.DialParams>("EncryptedPassword"));
        Assert.Equal(6724, Marshal.SizeOf<RasNative.Entry>());
        Assert.Equal(3496, (int)Marshal.OffsetOf<RasNative.Entry>("Type"));
        Assert.Equal(2u, RasNative.EntryTypeVpn);
        Assert.Equal(0x2000u, RasNative.StateConnected);
    }

    [Fact]
    public async Task ABrightnessDragAppliesTheNewestLevelNeverAStaleQueue()
    {
        var applied = new List<int>();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var throttle = new LatestWinsThrottle(level =>
        {
            lock (applied)
            {
                applied.Add(level);
            }

            if (level == 10)
            {
                started.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }

            return level - 1; // The monitor's readback, not the request.
        }, TimeSpan.Zero);
        var first = throttle.Submit(10);
        Assert.True(started.Wait(
            TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        // Halfway through the drag, then where the finger ended.
        var stale = throttle.Submit(20);
        var newest = throttle.Submit(30);
        release.Set();
        Assert.Equal(9, await first);
        // The replaced level is answered with the change that really
        // happened, and 20 never went down the cable at all.
        Assert.Equal(29, await stale);
        Assert.Equal(29, await newest);
        Assert.Equal([10, 30], applied);
    }

    [Fact]
    public async Task DdcChangesKeepTheirMinimumIntervalAndAFailureIsHonest()
    {
        var now = DateTimeOffset.UnixEpoch;
        var starts = new List<DateTimeOffset>();
        var fail = false;
        var throttle = new LatestWinsThrottle(level =>
        {
            starts.Add(now);
            return fail ? throw new InvalidOperationException() : level;
        },
            LatestWinsThrottle.MinimumInterval,
            () => now,
            wait =>
            {
                now += wait;
                return Task.CompletedTask;
            });
        Assert.Equal(10, await throttle.Submit(10));
        Assert.Equal(20, await throttle.Submit(20));
        Assert.Equal(
            [DateTimeOffset.UnixEpoch,
             DateTimeOffset.UnixEpoch + LatestWinsThrottle.MinimumInterval],
            starts);
        Assert.Equal(TimeSpan.FromMilliseconds(100), LatestWinsThrottle.MinimumInterval);

        fail = true;
        Assert.Null(await throttle.Submit(30));
        fail = false;
        Assert.Equal(40, await throttle.Submit(40));
    }
}
