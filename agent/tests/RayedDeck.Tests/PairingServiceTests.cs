using RayedDeck.Core;

namespace RayedDeck.Tests;

public class PairingServiceTests
{
    private DateTimeOffset _now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private readonly Queue<string> _codes = new(["111111", "222222", "333333", "444444"]);

    private PairingService Create() => new(() => _now, () => _codes.Dequeue());

    [Fact]
    public void CorrectCodePairsOnceAndRotates()
    {
        var pairing = Create();
        Assert.Equal("111111", pairing.Current.Code);

        Assert.Equal(PairAttempt.Success, pairing.TryPair("111111"));

        // Single use: the old code is gone and a fresh one is showing.
        Assert.Equal("222222", pairing.Current.Code);
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
    }

    [Fact]
    public void CodeExpiresAfterFifteenMinutes()
    {
        var pairing = Create();
        PairingCodeInfo? rotated = null;
        pairing.CodeChanged += info => rotated = info;

        _now += TimeSpan.FromMinutes(14);
        Assert.Equal("111111", pairing.Current.Code);

        _now += TimeSpan.FromMinutes(1);
        Assert.Equal("222222", pairing.Current.Code);
        Assert.Equal("222222", rotated?.Code);
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
    }

    [Fact]
    public void ExpiredCodeCannotPairEvenIfItWasCorrect()
    {
        var pairing = Create();
        _now += TimeSpan.FromMinutes(16);
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
    }

    [Fact]
    public void FifthFailedAttemptRotatesTheCode()
    {
        var pairing = Create();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        }

        Assert.Equal(PairAttempt.TooManyAttempts, pairing.TryPair("999999"));
        Assert.Equal("222222", pairing.Current.Code);

        // The failure counter resets with the new code.
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        Assert.Equal(PairAttempt.Success, pairing.TryPair("222222"));
    }

    [Fact]
    public void DefaultGeneratorMakesSixDigitCodes()
    {
        var pairing = new PairingService();
        Assert.True(Validation.IsValidPairingCode(pairing.Current.Code));
        Assert.True(pairing.Current.ExpiresAt > DateTimeOffset.UtcNow);
    }
}
