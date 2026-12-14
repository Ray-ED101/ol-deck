using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The revision protocol between the phone and the PC editor:
/// nobody overwrites anybody quietly, a pending edit is not on the phone
/// until the phone says so, and one device's panel is never another's.</summary>
public class PanelConfigStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rayed-deck-tests-").FullName;
    private readonly Guid _phone = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();

    private string FilePath => Path.Combine(_dir, "panel-configs.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static PanelConfigDocument Named(string name) =>
        PanelConfigTests.Rich() with { Name = name };

    [Fact]
    public void ANeverSyncedDeviceIsRevisionZeroAndNothing()
    {
        var store = new PanelConfigStore(FilePath);
        var state = store.Get(_phone);
        Assert.Equal(0, state.Revision);
        Assert.Null(state.PendingRevision);
        Assert.Null(state.Config);
        Assert.Null(state.PendingConfig);
        var json = PanelConfigStore.StateJson(state);
        Assert.True(json.ContainsKey("pendingConfig"));
        Assert.Null(json["config"]);
        // The editor edits a real panel, so there is no pending before a
        // first sync, and revision 0 cannot be acknowledged.
        Assert.Equal(PanelConfigWriteStatus.Conflict,
            store.SavePending(_phone, Named("Rayed")).Status);
        Assert.Equal(PanelConfigWriteStatus.Conflict, store.Acknowledge(_phone, 0).Status);
    }

    [Fact]
    public void FirstSyncThenWritesOnTopOfTheCurrentRevision()
    {
        var store = new PanelConfigStore(FilePath);
        var first = store.PutFromPhone(_phone, 0, Named("Rayed"));
        Assert.Equal(PanelConfigWriteStatus.Accepted, first.Status);
        Assert.Equal(1, first.Revision);

        // A stale base, and one from the future, are conflicts carrying
        // the revisions the phone needs to decide.
        var stale = store.PutFromPhone(_phone, 0, Named("Other"));
        Assert.Equal(PanelConfigWriteStatus.Conflict, stale.Status);
        Assert.Equal(1, stale.Revision);
        Assert.Null(stale.PendingRevision);
        Assert.Equal(PanelConfigWriteStatus.Conflict,
            store.PutFromPhone(_phone, 9, Named("Other")).Status);
        Assert.Equal("Rayed", store.Get(_phone).Config!.Name);

        var second = store.PutFromPhone(_phone, 1, Named("Other"));
        Assert.Equal(2, second.Revision);
        Assert.Equal("Other", store.Get(_phone).Config!.Name);
    }

    [Fact]
    public void APendingPcEditBlocksThePhoneUntilItIsAcknowledged()
    {
        var store = new PanelConfigStore(FilePath);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        var saved = store.SavePending(_phone, Named("Desk"));
        Assert.Equal(PanelConfigWriteStatus.Accepted, saved.Status);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(2, saved.PendingRevision);
        // Still the phone's panel until the phone applies it.
        Assert.Equal("Rayed", store.Get(_phone).Config!.Name);
        Assert.Equal("Desk", store.Get(_phone).PendingConfig!.Name);

        // The phone editing on the current revision meanwhile is a
        // conflict, not a silent win for either side.
        var blocked = store.PutFromPhone(_phone, 1, Named("Phone"));
        Assert.Equal(PanelConfigWriteStatus.Conflict, blocked.Status);
        Assert.Equal(2, blocked.PendingRevision);

        // A second PC save replaces the waiting edit at the same revision.
        var again = store.SavePending(_phone, Named("Desk Two"));
        Assert.Equal(2, again.PendingRevision);
        Assert.Equal("Desk Two", store.Get(_phone).PendingConfig!.Name);

        Assert.Equal(PanelConfigWriteStatus.Conflict, store.Acknowledge(_phone, 3).Status);
        var acked = store.Acknowledge(_phone, 2);
        Assert.Equal(PanelConfigWriteStatus.Accepted, acked.Status);
        Assert.Equal(2, store.Get(_phone).Revision);
        Assert.Equal("Desk Two", store.Get(_phone).Config!.Name);
        Assert.Null(store.Get(_phone).PendingConfig);
        // A lost answer may be asked for twice.
        Assert.Equal(PanelConfigWriteStatus.Accepted, store.Acknowledge(_phone, 2).Status);
        Assert.Equal(PanelConfigWriteStatus.Conflict, store.Acknowledge(_phone, 1).Status);
    }

    [Fact]
    public void InvalidDocumentsNeverLandHoweverTheyArrive()
    {
        var store = new PanelConfigStore(FilePath);
        var bad = store.PutFromPhone(_phone, 0, Named("12345"));
        Assert.Equal(PanelConfigWriteStatus.Invalid, bad.Status);
        Assert.NotNull(bad.Error);
        Assert.Null(store.Get(_phone).Config);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        Assert.Equal(PanelConfigWriteStatus.Invalid,
            store.SavePending(_phone, Named("")).Status);
        Assert.Null(store.Get(_phone).PendingConfig);
    }

    [Fact]
    public void DevicesAreApartAndRemovalDropsTheConfig()
    {
        var store = new PanelConfigStore(FilePath);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        store.PutFromPhone(_other, 0, Named("Spare"));
        store.SavePending(_phone, Named("Desk"));
        Assert.Equal("Spare", store.Get(_other).Config!.Name);
        Assert.Null(store.Get(_other).PendingConfig);

        Assert.True(store.Remove(_phone));
        Assert.Equal(0, store.Get(_phone).Revision);
        Assert.False(store.Remove(_phone));
        Assert.Equal("Spare", new PanelConfigStore(FilePath).Get(_other).Config!.Name);
    }

    [Fact]
    public void TheStateSurvivesARestartWhole()
    {
        var store = new PanelConfigStore(FilePath);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        store.SavePending(_phone, Named("Desk"));
        var reopened = new PanelConfigStore(FilePath);
        Assert.Null(reopened.LoadWarning);
        var state = reopened.Get(_phone);
        Assert.Equal(1, state.Revision);
        Assert.Equal(2, state.PendingRevision);
        Assert.Equal("Desk", state.PendingConfig!.Name);
        Assert.Equal(PanelConfigTests.LogoId,
            state.Config!.Layout.Home.Tile("home.app")!.Config.LogoId);
    }

    [Fact]
    public void ACorruptFileIsKeptAndPhonesSyncAgain()
    {
        File.WriteAllText(FilePath, "{ not json");
        var store = new PanelConfigStore(FilePath);
        Assert.NotNull(store.LoadWarning);
        Assert.Equal("{ not json", File.ReadAllText(FilePath + ".corrupt"));
        Assert.Equal(PanelConfigWriteStatus.Accepted,
            store.PutFromPhone(_phone, 0, Named("Rayed")).Status);
    }

    [Fact]
    public void UnusableEntriesAreLeftOutAndSaidSo()
    {
        var store = new PanelConfigStore(FilePath);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        // A pending revision that is not the next one is not a state these
        // writes can make, so a hand-edited one is not served.
        var text = File.ReadAllText(FilePath).Replace(
            "\"pendingRevision\": null", "\"pendingRevision\": 7");
        File.WriteAllText(FilePath, text.Replace(
            "\"pendingConfig\": null",
            "\"pendingConfig\": " + PanelConfigCodec.ToJson(Named("Desk")).ToJsonString()));
        var reopened = new PanelConfigStore(FilePath);
        Assert.NotNull(reopened.LoadWarning);
        Assert.Null(reopened.Get(_phone).Config);
    }

    [Fact]
    public void APendingDuplicateLayoutWaitsWholeUntilThePhoneAcknowledgesIt()
    {
        // A phone that cannot show the new layout simply never
        // acknowledges it: the edit stays queued, whole and said so,
        // across a restart — never applied, dropped or trimmed by the
        // agent — and a phone that can show it takes the same document.
        var store = new PanelConfigStore(FilePath);
        store.PutFromPhone(_phone, 0, Named("Rayed"));
        var saved = store.SavePending(_phone, PanelConfigTests.Duplicates());
        Assert.Equal(PanelConfigWriteStatus.Accepted, saved.Status);
        Assert.Equal(2, saved.PendingRevision);

        var reopened = new PanelConfigStore(FilePath);
        var state = reopened.Get(_phone);
        Assert.Equal(1, state.Revision);
        Assert.Equal(2, state.PendingRevision);
        Assert.Equal(2, state.PendingConfig!.Layout.System.Tiles
            .Count(tile => tile.Kind == TileKind.Clock));
        Assert.Equal("- water\n- stretch\nplain\n\n-x",
            state.PendingConfig.Layout.System.Tile("note")!.Config.Note);
        Assert.Equal(PanelConfigCodec.ToJson(PanelConfigTests.Duplicates()).ToJsonString(),
            PanelConfigCodec.ToJson(state.PendingConfig).ToJsonString());

        Assert.Equal(PanelConfigWriteStatus.Accepted, reopened.Acknowledge(_phone, 2).Status);
        Assert.Equal(2, reopened.Get(_phone).Revision);
        Assert.Null(reopened.Get(_phone).PendingConfig);
        // And the phone may write the same kind of layout itself.
        Assert.Equal(PanelConfigWriteStatus.Accepted,
            reopened.PutFromPhone(_phone, 2, PanelConfigTests.Duplicates()).Status);
    }
}
