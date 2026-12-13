using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RayedDeck.Core;

/// <summary>One paired device. Only the SHA-256 hash of its token is stored.</summary>
public sealed record PairedDevice(string TokenHash, string DeviceName, DateTimeOffset CreatedAt);

/// <summary>
/// Issues and verifies bearer tokens. Tokens are 32 random bytes; the file on
/// disk holds only their SHA-256 hashes, so reading it does not let anyone
/// impersonate a paired phone. Verification compares hashes in constant time.
/// </summary>
public sealed class TokenStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly List<PairedDevice> _devices;

    public TokenStore(string filePath)
    {
        _filePath = filePath;
        _devices = Load(filePath);
    }

    /// <summary>How many devices are paired, for the agent window's status.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _devices.Count;
            }
        }
    }

    /// <summary>Creates a token for a device and returns it. This is the only
    /// moment the raw token exists on the PC; it is never logged or stored.</summary>
    public string Issue(string deviceName)
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        lock (_gate)
        {
            _devices.Add(new PairedDevice(Hash(token), deviceName, DateTimeOffset.UtcNow));
            SaveLocked();
        }

        return token;
    }

    public bool IsValid(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var presented = Convert.FromHexString(Hash(token));
        lock (_gate)
        {
            // Check every device without early exit so timing does not reveal
            // which entry matched.
            var matched = false;
            foreach (var device in _devices)
            {
                if (TryFromHex(device.TokenHash, out var stored))
                {
                    matched |= CryptographicOperations.FixedTimeEquals(presented, stored);
                }
            }

            return matched;
        }
    }

    /// <summary>Revokes the device holding this token. Returns false if unknown.</summary>
    public bool Revoke(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var hash = Hash(token);
        lock (_gate)
        {
            var removed = _devices.RemoveAll(d =>
                CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(d.TokenHash), Encoding.UTF8.GetBytes(hash)));
            if (removed > 0)
            {
                SaveLocked();
            }

            return removed > 0;
        }
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromHex(string hex, out byte[] bytes)
    {
        try
        {
            bytes = Convert.FromHexString(hex);
            return bytes.Length == 32;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }

    private static List<PairedDevice> Load(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return [];
            }

            var json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<List<PairedDevice>>(json) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A corrupt/unreadable store means "no paired devices" — the user
            // simply pairs again, rather than the agent refusing to start.
            return [];
        }
    }

    private void SaveLocked()
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Write-then-move so a crash mid-write cannot truncate the store.
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_devices, JsonOptions));
        File.Move(temp, _filePath, overwrite: true);
    }
}
