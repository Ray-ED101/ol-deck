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
}
