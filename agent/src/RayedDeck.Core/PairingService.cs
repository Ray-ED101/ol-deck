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
/// expire after 15 minutes, are single-use, and rotate after 5 failed
/// attempts. Every rotation raises <see cref="CodeChanged"/> so the console
/// can print the new code.
/// </summary>
public sealed class PairingService
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);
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

    /// <summary>The current code, rotating first if it has expired.</summary>
    public PairingCodeInfo Current
    {
        get
        {
            PairingCodeInfo? rotated = null;
            PairingCodeInfo current;
            lock (_gate)
            {
                if (_clock() >= _current.ExpiresAt)
                {
                    rotated = RotateLocked();
                }

                current = _current;
            }

            Notify(rotated);
            return current;
        }
    }

    /// <summary>
    /// Checks a submitted code in constant time. A correct code is consumed
    /// (a fresh code is generated for the next pairing); the fifth wrong
    /// code also rotates it, so guessing never gets more than five tries.
    /// </summary>
    public PairAttempt TryPair(string code)
    {
        PairingCodeInfo? rotated = null;
        PairAttempt result;
        lock (_gate)
        {
            if (_clock() >= _current.ExpiresAt)
            {
                rotated = RotateLocked();
            }

            if (CryptographicOperations.FixedTimeEquals(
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
