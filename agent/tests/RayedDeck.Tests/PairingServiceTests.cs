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
    public void CodeExpiresAfterTenMinutesAndStaysExpired()
    {
        var pairing = Create();
        var rotations = 0;
        pairing.CodeChanged += _ => rotations++;

        _now += TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59);
        Assert.False(pairing.IsExpired);
        Assert.Equal("111111", pairing.Current.Code);

        _now += TimeSpan.FromSeconds(1);
        Assert.True(pairing.IsExpired);

        // No silent regeneration: reading the code, waiting longer, and even
        // hammering it with attempts mints nothing. Only the person at the
        // PC can start a new 10 minutes.
        _now += TimeSpan.FromHours(3);
        Assert.Equal("111111", pairing.Current.Code);
        Assert.True(pairing.IsExpired);
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        }

        Assert.Equal("111111", pairing.Current.Code);
        Assert.Equal(0, rotations);
    }

    [Fact]
    public void ExpiredCodeCannotPairEvenIfItWasCorrect()
    {
        var pairing = Create();
        _now += TimeSpan.FromMinutes(11);
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
    }

    [Fact]
    public void RegenerateInvalidatesTheOldCodeAndRestartsTheClock()
    {
        var pairing = Create();
        PairingCodeInfo? announced = null;
        pairing.CodeChanged += info => announced = info;

        // Four wrong guesses in, then a manual new code before expiry.
        _now += TimeSpan.FromMinutes(4);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        }

        var fresh = pairing.Regenerate();
        Assert.Equal("222222", fresh.Code);
        Assert.Equal("222222", announced?.Code);
        Assert.Equal(_now + TimeSpan.FromMinutes(10), fresh.ExpiresAt);
        Assert.False(pairing.IsExpired);

        // The old code is dead, and the failure counter reset with the new
        // code: this wrong guess is the first, not the fifth.
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
        Assert.Equal(PairAttempt.Success, pairing.TryPair("222222"));
    }

    [Fact]
    public void RegenerateAfterExpiryGivesAUsableCode()
    {
        var pairing = Create();
        _now += TimeSpan.FromMinutes(30);
        Assert.True(pairing.IsExpired);

        pairing.Regenerate();
        Assert.False(pairing.IsExpired);
        Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("111111"));
        Assert.Equal(PairAttempt.Success, pairing.TryPair("222222"));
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
