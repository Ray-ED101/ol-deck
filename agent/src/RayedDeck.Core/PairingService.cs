using System.Security.Cryptography;
using System.Text;

namespace RayedDeck.Core;

public sealed record PairingCodeInfo(string Code, DateTimeOffset ExpiresAt);

public enum PairAttempt
{
    Success,
    InvalidCode,
    TooManyAttempts,
}

/// <summary>
/// Owns the current 6-digit pairing code. Codes are cryptographically random,
/// expire after 10 minutes, are single-use, and rotate after 5 failed
/// attempts. An expired code stays expired until the user asks for a new one
/// in the agent window — it never regenerates itself, or expiry would mean
/// nothing. Every rotation raises <see cref="CodeChanged"/> so the window
/// always shows the code that is actually in force.
/// </summary>
public sealed class PairingService
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);
    public const int MaxFailedAttempts = 5;

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _newCode;
    private PairingCodeInfo _current;
    private int _failedAttempts;

    public PairingService(Func<DateTimeOffset>? clock = null, Func<string>? codeGenerator = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _newCode = codeGenerator ?? GenerateCode;
        _current = FreshCode();
    }

    public event Action<PairingCodeInfo>? CodeChanged;

    /// <summary>The current code, exactly as it stands. Reading it never
    /// rotates anything; check <see cref="IsExpired"/> before showing it.</summary>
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
    /// expired (and unusable) until <see cref="Regenerate"/> is called.</summary>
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

    /// <summary>Replaces the current code with a fresh one, valid for the
    /// next 10 minutes. The old code stops working immediately, whether or
    /// not it had expired, and the failed-attempt counter resets.</summary>
    public PairingCodeInfo Regenerate()
    {
        PairingCodeInfo fresh;
        lock (_gate)
        {
            fresh = RotateLocked();
        }

        Notify(fresh);
        return fresh;
    }

    /// <summary>
    /// Checks a submitted code in constant time. A correct code is consumed
    /// (a fresh code is generated for the next pairing); the fifth wrong
    /// code also rotates it, so guessing never gets more than five tries.
    /// An expired code pairs with nothing and does not rotate or count
    /// attempts, so network traffic can never mint a fresh code — only the
    /// person at the PC can, with <see cref="Regenerate"/>.
    /// </summary>
    public PairAttempt TryPair(string code)
    {
        PairingCodeInfo? rotated = null;
        PairAttempt result;
        lock (_gate)
        {
            if (_clock() >= _current.ExpiresAt)
            {
                result = PairAttempt.InvalidCode;
            }
            else if (CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(code),
                    Encoding.UTF8.GetBytes(_current.Code)))
            {
                rotated = RotateLocked();
                result = PairAttempt.Success;
            }
            else if (++_failedAttempts >= MaxFailedAttempts)
            {
                rotated = RotateLocked();
                result = PairAttempt.TooManyAttempts;
            }
            else
            {
                result = PairAttempt.InvalidCode;
            }
        }

        Notify(rotated);
        return result;
    }

    private PairingCodeInfo FreshCode() => new(_newCode(), _clock() + CodeLifetime);

    private PairingCodeInfo RotateLocked()
    {
        _current = FreshCode();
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
