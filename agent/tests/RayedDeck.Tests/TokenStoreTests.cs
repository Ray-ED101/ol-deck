using RayedDeck.Core;

namespace RayedDeck.Tests;

public class TokenStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("rayed-deck-tests-").FullName;
    private string FilePath => Path.Combine(_dir, "paired-devices.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void IssuedTokenVerifiesAndOthersDoNot()
    {
        var store = new TokenStore(FilePath);
        var token = store.Issue("Spare phone");

        Assert.True(token.Length >= 43); // 32 random bytes, base64url
        Assert.True(store.IsValid(token));
        Assert.False(store.IsValid(token + "x"));
        Assert.False(store.IsValid(""));
        Assert.False(store.IsValid(null));
    }

    [Fact]
    public void OnlyTheHashIsPersistedAndItSurvivesRestart()
    {
        var token = new TokenStore(FilePath).Issue("Spare phone");

        var onDisk = File.ReadAllText(FilePath);
        Assert.DoesNotContain(token, onDisk);
        Assert.Contains(TokenStore.Hash(token), onDisk);
        Assert.Contains("Spare phone", onDisk);

        Assert.True(new TokenStore(FilePath).IsValid(token));
    }

    [Fact]
    public void MultipleDevicesAndRevokeOnlyRemovesTheCaller()
    {
        var store = new TokenStore(FilePath);
        var first = store.Issue("Phone one");
        var second = store.Issue("Phone two");
        Assert.NotEqual(first, second);

        Assert.True(store.Revoke(first));
        Assert.False(store.IsValid(first));
        Assert.True(store.IsValid(second));
        Assert.False(store.Revoke(first));
    }

    [Fact]
    public void CorruptStoreMeansNoPairedDevicesInsteadOfCrashing()
    {
        File.WriteAllText(FilePath, "not json {");
        var store = new TokenStore(FilePath);
        Assert.False(store.IsValid("anything"));
        Assert.True(store.IsValid(store.Issue("Phone")));
    }

    [Fact]
    public void LegacyStoreLoadsKeepsPairingsAndGainsStableIds()
    {
        // Exactly the pre-v0.3 shape: hash, name, pairing time, nothing else.
        File.WriteAllText(FilePath, $$"""
            [
              {
                "TokenHash": "{{TokenStore.Hash("legacy-token-one")}}",
                "DeviceName": "SM-A145F",
                "CreatedAt": "2026-12-13T09:15:00+00:00"
              },
              {
                "TokenHash": "{{TokenStore.Hash("legacy-token-two")}}",
                "DeviceName": "SM-A145F",
                "CreatedAt": "2026-12-13T12:40:00+00:00"
              }
            ]
            """);

        var store = new TokenStore(FilePath);
        Assert.True(store.IsValid("legacy-token-one"));
        Assert.True(store.IsValid("legacy-token-two"));

        var devices = store.Devices;
        Assert.Equal(2, devices.Count);
        Assert.All(devices, d => Assert.NotEqual(Guid.Empty, d.Id));
        Assert.NotEqual(devices[0].Id, devices[1].Id);
        Assert.Equal(new DateTimeOffset(2026, 12, 13, 9, 15, 0, TimeSpan.Zero), devices[0].PairedAt);
        // Not heard from since the upgrade, and the window can say so.
        Assert.All(devices, d => Assert.Null(d.LastSeenAt));

        // The assigned ids were persisted: a restart sees the same devices.
        var reloaded = new TokenStore(FilePath);
        Assert.Equal(devices.Select(d => d.Id), reloaded.Devices.Select(d => d.Id));
        Assert.True(reloaded.IsValid("legacy-token-one"));
    }

    [Fact]
    public void UnusableEntriesAreDroppedAndRepeatedIdsReassigned()
    {
        var repeated = Guid.NewGuid();
        File.WriteAllText(FilePath, $$"""
            [
              { "TokenHash": "not-a-hash", "DeviceName": "Ghost",
                "CreatedAt": "2026-12-13T09:15:00+00:00" },
              { "TokenHash": "{{TokenStore.Hash("one")}}", "DeviceName": "One",
                "CreatedAt": "2026-12-13T09:15:00+00:00", "Id": "{{repeated}}" },
              { "TokenHash": "{{TokenStore.Hash("two")}}", "DeviceName": "",
                "CreatedAt": "2026-12-13T09:15:00+00:00", "Id": "{{repeated}}" }
            ]
            """);

        var store = new TokenStore(FilePath);
        Assert.Equal(2, store.Devices.Count);
        Assert.Equal(repeated, store.Devices[0].Id);
        Assert.NotEqual(repeated, store.Devices[1].Id);
        Assert.Equal("Android", store.Devices[1].Name);
        Assert.True(store.IsValid("one"));
        Assert.True(store.IsValid("two"));
    }

    [Fact]
    public void RemoveByIdRevokesImmediatelyAndUnknownIdsDoNothing()
    {
        var store = new TokenStore(FilePath);
        var first = store.Issue("Phone one");
        var second = store.Issue("Phone two");
        var firstId = store.Devices[0].Id;

        Assert.False(store.Remove(Guid.NewGuid()));
        Assert.True(store.Remove(firstId));

        Assert.False(store.IsValid(first));
        Assert.Null(store.Authenticate(first));
        Assert.True(store.IsValid(second));
        Assert.False(store.Remove(firstId));
        // The removal reached the disk, not just this run.
        Assert.False(new TokenStore(FilePath).IsValid(first));
        Assert.Single(new TokenStore(FilePath).Devices);
    }

    [Fact]
    public void ContactUpdatesLastSeenAndAUsableNameOnly()
    {
        var now = new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero);
        var store = new TokenStore(FilePath, () => now);
        var token = store.Issue("Android");
        Assert.Equal(now, store.Devices[0].LastSeenAt); // pairing is contact

        now += TimeSpan.FromMinutes(5);
        Assert.Equal(store.Devices[0].Id, store.Authenticate(token, "  SM-A145F "));
        Assert.Equal("SM-A145F", store.Devices[0].Name);
        Assert.Equal(now, store.Devices[0].LastSeenAt);

        // Blank, garbled and generic headers never lose the known name.
        foreach (var header in new[] { null, "", "   ", "\u0001\u0002", "Android" })
        {
            now += TimeSpan.FromSeconds(1);
            Assert.NotNull(store.Authenticate(token, header));
            Assert.Equal("SM-A145F", store.Devices[0].Name);
            Assert.Equal(now, store.Devices[0].LastSeenAt);
        }

        Assert.Null(store.Authenticate("someone-elses-token", "Intruder"));
        Assert.Equal("SM-A145F", store.Devices[0].Name);
    }

    [Fact]
    public void LastSeenWritesAreCoalescedButNamesAndFlushAreNot()
    {
        var start = new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero);
        var now = start;
        var store = new TokenStore(FilePath, () => now);
        var token = store.Issue("SM-A145F");

        // The phone polls every second; the disk does not hear about it.
        now = start + TimeSpan.FromSeconds(30);
        store.Authenticate(token);
        Assert.Equal(now, store.Devices[0].LastSeenAt);
        Assert.Equal(start, new TokenStore(FilePath).Devices[0].LastSeenAt);

        // A minute after the last save, last-seen reaches the disk again.
        now = start + TimeSpan.FromSeconds(61);
        store.Authenticate(token);
        Assert.Equal(now, new TokenStore(FilePath).Devices[0].LastSeenAt);

        // A changed name saves at once, throttle or not.
        now += TimeSpan.FromSeconds(5);
        store.Authenticate(token, "Galaxy A14");
        Assert.Equal("Galaxy A14", new TokenStore(FilePath).Devices[0].Name);

        // And shutdown flushes whatever the throttle was still holding.
        now += TimeSpan.FromSeconds(5);
        store.Authenticate(token);
        Assert.NotEqual(now, new TokenStore(FilePath).Devices[0].LastSeenAt);
        store.Flush();
        Assert.Equal(now, new TokenStore(FilePath).Devices[0].LastSeenAt);
    }
}
