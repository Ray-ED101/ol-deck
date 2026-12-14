using RayedDeck.Core;

namespace RayedDeck.Tests;

public class PairingServiceTests
{
    private DateTimeOffset _now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private int _issued;

    // Recognizable codes first, then plain distinct ones: an escalation
    // test goes through a lot of them, and none may be the wrong code the
    // tests guess with.
    private string NextCode() => ++_issued switch
    {
        1 => "111111",
        2 => "222222",
        3 => "333333",
        4 => "444444",
        var n => (100000 + n).ToString(),
    };

    private PairingService Create() => new(() => _now, NextCode);

    /// <summary>Five wrong codes from a clean counter: four refusals and
    /// the lockout.</summary>
    private static void LockOut(PairingService pairing)
    {
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        }

        Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("999999"));
    }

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
        // And no lockout either: an expired code counts nothing.
        Assert.False(pairing.IsLockedOut);
        Assert.False(pairing.IsPairingAvailable);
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
    public void FifthWrongCodeInvalidatesItAndLocksPairingForAMinute()
    {
        var pairing = Create();
        var announced = 0;
        pairing.CodeChanged += _ => announced++;

        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
            Assert.True(pairing.IsPairingAvailable);
        }

        Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("999999"));

        // The showing code is gone, the window was told, and health has
        // nothing to offer a phone for the next minute.
        Assert.Equal("222222", pairing.Current.Code);
        Assert.Equal(1, announced);
        Assert.True(pairing.IsLockedOut);
        Assert.False(pairing.IsPairingAvailable);
        Assert.False(pairing.IsExpired);
        Assert.Equal(TimeSpan.FromSeconds(60), pairing.LockoutRemaining);

        _now += TimeSpan.FromSeconds(59);
        Assert.True(pairing.IsLockedOut);
        Assert.Equal(TimeSpan.FromSeconds(1), pairing.LockoutRemaining);

        _now += TimeSpan.FromSeconds(1);
        Assert.False(pairing.IsLockedOut);
        Assert.Equal(TimeSpan.Zero, pairing.LockoutRemaining);
        Assert.True(pairing.IsPairingAvailable);
    }

    [Fact]
    public void NoCodePairsDuringALockoutNotEvenTheRightOne()
    {
        var pairing = Create();
        LockOut(pairing);

        // The invalidated code, the replacement waiting behind the
        // lockout, and a guess are all the same refusal.
        Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("111111"));
        Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("222222"));
        Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("999999"));

        // Attempts neither extend the lockout nor count towards the next
        // one: it still ends on time, and the counter behind it is clean.
        _now += TimeSpan.FromSeconds(30);
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(PairAttempt.LockedOut, pairing.TryPair("999999"));
        }

        Assert.Equal(TimeSpan.FromSeconds(30), pairing.LockoutRemaining);
        _now += TimeSpan.FromSeconds(30);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(PairAttempt.InvalidCode, pairing.TryPair("999999"));
        }

        Assert.Equal(PairAttempt.Success, pairing.TryPair("222222"));
    }

    [Fact]
    public void TheReplacementCodeGetsItsFullTenMinutesAfterTheLockout()
    {
        var pairing = Create();
        var lockedAt = _now;
        LockOut(pairing);

        // Ten minutes from the end of the lockout, not from its start, so
        // even the longest lockout never hands back an expired code.
        Assert.Equal(lockedAt + TimeSpan.FromMinutes(11), pairing.Current.ExpiresAt);

        _now = lockedAt + TimeSpan.FromMinutes(11) - TimeSpan.FromSeconds(1);
        Assert.False(pairing.IsExpired);
        Assert.Equal(PairAttempt.Success, pairing.TryPair("222222"));
    }

    [Fact]
    public void RepeatedLockoutsDoubleUpToFifteenMinutes()
    {
        var pairing = Create();

        foreach (var seconds in new[] { 60, 120, 240, 480, 900, 900 })
        {
            LockOut(pairing);
            Assert.Equal(TimeSpan.FromSeconds(seconds), pairing.LockoutRemaining);
            Assert.False(pairing.IsPairingAvailable);
            _now += TimeSpan.FromSeconds(seconds);
            Assert.True(pairing.IsPairingAvailable);
        }
    }

    [Fact]
    public void SuccessfulPairingResetsTheEscalation()
    {
        var pairing = Create();
        LockOut(pairing);
        _now += TimeSpan.FromSeconds(60);
        LockOut(pairing);
        Assert.Equal(TimeSpan.FromSeconds(120), pairing.LockoutRemaining);
        _now += TimeSpan.FromSeconds(120);

        Assert.Equal(PairAttempt.Success, pairing.TryPair(pairing.Current.Code));

        // Back to a minute, not on to four.
        LockOut(pairing);
        Assert.Equal(TimeSpan.FromSeconds(60), pairing.LockoutRemaining);
    }

    [Fact]
    public void NewCodeAtThePcClearsTheLockoutAtOnce()
    {
        var pairing = Create();
        LockOut(pairing);
        _now += TimeSpan.FromSeconds(10);

        // Physical access is what pairing is trying to prove, so the
        // owner is never locked out of their own machine.
        var fresh = pairing.Regenerate();
        Assert.Equal("333333", fresh.Code);
        Assert.Equal(_now + TimeSpan.FromMinutes(10), fresh.ExpiresAt);
        Assert.False(pairing.IsLockedOut);
        Assert.True(pairing.IsPairingAvailable);
        Assert.Equal(PairAttempt.Success, pairing.TryPair("333333"));
    }

    [Fact]
    public void NewCodeAtThePcDoesNotTurnTheBackoffBackDown()
    {
        var pairing = Create();
        LockOut(pairing);
        pairing.Regenerate();

        // The lockout was cleared, the escalation was not: only a
        // successful pairing resets it.
        LockOut(pairing);
        Assert.Equal(TimeSpan.FromSeconds(120), pairing.LockoutRemaining);
    }

    [Fact]
    public void DefaultGeneratorMakesSixDigitCodes()
    {
        var pairing = new PairingService();
        Assert.True(Validation.IsValidPairingCode(pairing.Current.Code));
        Assert.True(pairing.Current.ExpiresAt > DateTimeOffset.UtcNow);
    }
}
