using System.Security.Cryptography;
using System.Text;

namespace RayedDeck.Core;

public sealed record PairingCodeInfo(string Code, DateTimeOffset ExpiresAt);

public enum PairAttempt
{
    Success,
    InvalidCode,
    LockedOut,
}

/// <summary>
/// Owns the current 6-digit pairing code and the backoff around it. Codes
/// are cryptographically random, expire after 10 minutes and are
/// single-use. An expired code stays expired until the user asks for a
/// new one in the agent window — it never regenerates itself, or expiry
/// would mean nothing.
///
/// Five wrong codes invalidate the code that was showing and lock pairing
/// altogether: a minute the first time, doubling on every further lockout
/// up to 15 minutes, with the escalation forgotten only by a successful
/// pairing. While locked, no code pairs — not the invalidated one, not
/// the replacement waiting behind the lockout — attempts neither count
/// nor extend the lockout, and the window shows the lockout instead of a
/// code. When the lockout runs out the replacement code is the one in
/// force, with its 10 minutes starting then, so a long lockout never
/// hands back an already-expired code. Someone at the PC can always cut
/// a lockout short with <see cref="Regenerate"/>: physical access to the
/// machine is the thing pairing is trying to prove. That clears the
/// lockout but not the escalation, so leaning on it cannot turn the
/// backoff back down.
///
/// Every rotation raises <see cref="CodeChanged"/> so the window always
/// shows the state that is actually in force.
/// </summary>
public sealed class PairingService
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan FirstLockout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);
    public const int MaxFailedAttempts = 5;

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _newCode;
    private PairingCodeInfo _current;
    private int _failedAttempts;
    private DateTimeOffset? _lockedUntil;
    private TimeSpan _nextLockout = FirstLockout;

    public PairingService(Func<DateTimeOffset>? clock = null, Func<string>? codeGenerator = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _newCode = codeGenerator ?? GenerateCode;
        _current = FreshCode(_clock());
    }

    public event Action<PairingCodeInfo>? CodeChanged;

    /// <summary>The current code, exactly as it stands. Reading it never
    /// rotates anything; check <see cref="IsLockedOut"/> and
    /// <see cref="IsExpired"/> before showing it — during a lockout this
    /// is the replacement waiting behind it, and it pairs with nothing
    /// yet.</summary>
    public PairingCodeInfo Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>True once the current code's 10 minutes are up. It stays
    /// expired (and unusable) until <see cref="Regenerate"/> is called.
    /// Never true during a lockout: the waiting code's 10 minutes only
    /// start when the lockout ends.</summary>
    public bool IsExpired
    {
        get
        {
            lock (_gate)
            {
                return _clock() >= _current.ExpiresAt;
            }
        }
    }

    public bool IsLockedOut => LockoutRemaining > TimeSpan.Zero;

    /// <summary>How much of the lockout is left, or zero when pairing is
    /// not locked. One reading, so a countdown or a refusal message is
    /// built from a single moment rather than two.</summary>
    public TimeSpan LockoutRemaining
    {
        get
        {
            lock (_gate)
            {
                return RemainingLocked(_clock());
            }
        }
    }

    /// <summary>Whether a phone could pair right now at all: a code is in
    /// force and no lockout is running. This is what health reports.</summary>
    public bool IsPairingAvailable
    {
        get
        {
            lock (_gate)
            {
                var now = _clock();
                return RemainingLocked(now) == TimeSpan.Zero && now < _current.ExpiresAt;
            }
        }
    }

    /// <summary>Replaces the current code with a fresh one, valid for the
    /// next 10 minutes, and clears any lockout. Only the person at the PC
    /// can ask for this, and physical access is exactly what pairing is
    /// trying to prove, so a lockout must never lock the owner out of
    /// their own machine. The escalation behind the next lockout stays:
    /// only a successful pairing resets it. The old code stops working
    /// immediately, whether or not it had expired, and the
    /// failed-attempt counter resets.</summary>
    public PairingCodeInfo Regenerate()
    {
        PairingCodeInfo fresh;
        lock (_gate)
        {
            _lockedUntil = null;
            fresh = RotateLocked(_clock());
        }

        Notify(fresh);
        return fresh;
    }

    /// <summary>
    /// Checks a submitted code in constant time. A correct code is
    /// consumed (a fresh code is generated for the next pairing) and the
    /// lockout escalation resets. The fifth wrong code invalidates the
    /// showing code and starts a lockout, and every attempt during one
    /// is refused as locked without counting or extending it, so guessing
    /// never gets more than five tries per lockout and hammering cannot
    /// keep the owner locked out longer. An expired code pairs with
    /// nothing and does not rotate or count attempts, so network traffic
    /// can never mint a fresh code out of an expired one — only the
    /// person at the PC can, with <see cref="Regenerate"/>.
    /// </summary>
    public PairAttempt TryPair(string code)
    {
        PairingCodeInfo? rotated = null;
        PairAttempt result;
        lock (_gate)
        {
            var now = _clock();
            if (RemainingLocked(now) > TimeSpan.Zero)
            {
                result = PairAttempt.LockedOut;
            }
            else if (now >= _current.ExpiresAt)
            {
                result = PairAttempt.InvalidCode;
            }
            else if (CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(code),
                    Encoding.UTF8.GetBytes(_current.Code)))
            {
                _nextLockout = FirstLockout;
                rotated = RotateLocked(now);
                result = PairAttempt.Success;
            }
            else if (++_failedAttempts >= MaxFailedAttempts)
            {
                var lockedUntil = now + _nextLockout;
                _lockedUntil = lockedUntil;
                _nextLockout = _nextLockout >= MaxLockout / 2 ? MaxLockout : _nextLockout * 2;
                // The replacement is minted now but its 10 minutes run
                // from the end of the lockout, and nothing shows or
                // accepts it before then.
                rotated = RotateLocked(lockedUntil);
                result = PairAttempt.LockedOut;
            }
            else
            {
                result = PairAttempt.InvalidCode;
            }
        }

        Notify(rotated);
        return result;
    }

    private TimeSpan RemainingLocked(DateTimeOffset now) =>
        _lockedUntil is { } until && until > now ? until - now : TimeSpan.Zero;

    /// <summary>A code whose 10 minutes run from <paramref name="from"/>:
    /// now, ordinarily, or the end of a lockout for the code waiting
    /// behind one.</summary>
    private PairingCodeInfo FreshCode(DateTimeOffset from) => new(_newCode(), from + CodeLifetime);

    private PairingCodeInfo RotateLocked(DateTimeOffset from)
    {
        _current = FreshCode(from);
        _failedAttempts = 0;
        return _current;
    }

    private void Notify(PairingCodeInfo? rotated)
    {
        if (rotated is not null)
        {
            CodeChanged?.Invoke(rotated);
        }
    }

    private static string GenerateCode() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
}
