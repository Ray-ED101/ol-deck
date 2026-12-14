using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RayedDeck.Core;

/// <summary>One paired device as stored on disk. Only the SHA-256 hash of
/// its token is kept. <see cref="Id"/> is a stable, non-secret identifier
/// (added in v0.3 so the window can list and remove devices without ever
/// handling a token or hash); <see cref="LastSeenAt"/> is null only for
/// pairings made before v0.3 that have not made contact since. The new
/// fields come last with defaults, so a pre-v0.3 file still loads.</summary>
public sealed record PairedDevice(
    string TokenHash,
    string DeviceName,
    DateTimeOffset CreatedAt,
    Guid Id = default,
    DateTimeOffset? LastSeenAt = null);

/// <summary>A paired device as anything outside the store may see it:
/// no token, no hash, just what the agent window lists.</summary>
public sealed record PairedDeviceInfo(
    Guid Id, string Name, DateTimeOffset PairedAt, DateTimeOffset? LastSeenAt);

/// <summary>
/// Issues and verifies bearer tokens. Tokens are 32 random bytes; the file on
/// disk holds only their SHA-256 hashes, so reading it does not let anyone
/// impersonate a paired phone. Verification compares hashes in constant time.
///
/// Authenticated contact keeps each device's name and last-seen time current
/// in memory, but the phone polls every second, so last-seen writes are
/// coalesced: at most one save a minute, plus immediate saves when a name
/// changes, a device pairs or is removed, and a flush on shutdown.
/// </summary>
public sealed class TokenStore
{
    /// <summary>How often last-seen changes alone may reach the disk.</summary>
    public static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(60);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _filePath;
    private readonly Func<DateTimeOffset> _clock;
    private readonly List<PairedDevice> _devices;
    private DateTimeOffset? _lastSavedAt;
    private bool _dirty;

    public TokenStore(string filePath, Func<DateTimeOffset>? clock = null)
    {
        _filePath = filePath;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        (_devices, var migrated) = Load(filePath);
        if (migrated)
        {
            // Persist the ids migration just assigned, so they are stable
            // across restarts. Best effort: an unwritable file still leaves
            // a working in-memory store, and the next save retries.
            _dirty = true;
            TrySaveLocked();
        }
    }

    /// <summary>The paired devices, in pairing order, without secrets.
    /// Last-seen times are the in-memory ones, always current.</summary>
    public IReadOnlyList<PairedDeviceInfo> Devices
    {
        get
        {
            lock (_gate)
            {
                return _devices
                    .Select(d => new PairedDeviceInfo(d.Id, d.DeviceName, d.CreatedAt, d.LastSeenAt))
                    .ToList();
            }
        }
    }

    /// <summary>Creates a token for a device and returns it. This is the only
    /// moment the raw token exists on the PC; it is never logged or stored.
    /// Pairing is real contact, so last-seen starts now — a null last-seen
    /// therefore only ever means "paired before v0.3, not heard from since".</summary>
    public string Issue(string deviceName)
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        lock (_gate)
        {
            var now = _clock();
            _devices.Add(new PairedDevice(Hash(token), deviceName, now, Guid.NewGuid(), now));
            SaveLocked();
        }

        return token;
    }

    public bool IsValid(string? token)
    {
        lock (_gate)
        {
            return FindLocked(token) >= 0;
        }
    }

    /// <summary>
    /// Verifies a token and, when it belongs to a paired device, records
    /// the contact: last-seen becomes now, and a usable
    /// <c>X-Deck-Device-Name</c> header updates the display name. A blank
    /// or garbled header, or the generic fallback "Android", never
    /// overwrites a known name. Returns the device's id, or null when the
    /// token is unknown or revoked.
    /// </summary>
    public Guid? Authenticate(string? token, string? deviceNameHeader = null)
    {
        lock (_gate)
        {
            var index = FindLocked(token);
            if (index < 0)
            {
                return null;
            }

            var device = _devices[index];
            var now = _clock();
            var reported = Validation.CleanDeviceName(deviceNameHeader);
            var renamed = reported is not null
                && !string.Equals(reported, device.DeviceName, StringComparison.Ordinal)
                && !(reported == "Android" && device.DeviceName != "Android");
            _devices[index] = device with
            {
                DeviceName = renamed ? reported! : device.DeviceName,
                LastSeenAt = now,
            };
            _dirty = true;

            // A new name is worth a write now; a last-seen tick a second
            // after the previous one is not. A failed write never fails
            // the request — the change stays dirty and the next save, or
            // the shutdown flush, retries it.
            if (renamed || _lastSavedAt is not { } saved || now - saved >= SaveInterval)
            {
                TrySaveLocked();
            }

            return device.Id;
        }
    }

    /// <summary>Removes a device by its non-secret id. Its token stops
    /// working immediately. Returns false for an unknown id.</summary>
    public bool Remove(Guid id)
    {
        lock (_gate)
        {
            if (_devices.RemoveAll(d => d.Id == id) == 0)
            {
                return false;
            }

            SaveLocked();
            return true;
        }
    }

    /// <summary>Revokes the device holding this token. Returns false if unknown.</summary>
    public bool Revoke(string? token)
    {
        lock (_gate)
        {
            var index = FindLocked(token);
            if (index < 0)
            {
                return false;
            }

            _devices.RemoveAt(index);
            SaveLocked();
            return true;
        }
    }

    /// <summary>Writes any coalesced last-seen changes, for shutdown.
    /// Best effort: quitting must not fail over a status timestamp.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_dirty)
            {
                TrySaveLocked();
            }
        }
    }

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>The index of the device holding this token, or -1. Every
    /// device is checked without early exit, so timing does not reveal
    /// which entry matched.</summary>
    private int FindLocked(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return -1;
        }

        var presented = Convert.FromHexString(Hash(token));
        var matched = -1;
        for (var i = 0; i < _devices.Count; i++)
        {
            if (TryFromHex(_devices[i].TokenHash, out var stored) &&
                CryptographicOperations.FixedTimeEquals(presented, stored))
            {
                matched = i;
            }
        }

        return matched;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromHex(string? hex, out byte[] bytes)
    {
        bytes = [];
        if (hex is null)
        {
            return false;
        }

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

    private static (List<PairedDevice> Devices, bool Migrated) Load(string filePath)
    {
        List<PairedDevice> stored;
        try
        {
            if (!File.Exists(filePath))
            {
                return ([], false);
            }

            var json = File.ReadAllText(filePath);
            stored = JsonSerializer.Deserialize<List<PairedDevice>>(json) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // A corrupt/unreadable store means "no paired devices" — the user
            // simply pairs again, rather than the agent refusing to start.
            return ([], false);
        }

        // Migrate in place: entries from before v0.3 have no id, and a
        // hand-edited file might repeat one or hold an entry with no usable
        // hash at all. Valid pairings always survive, with their token hash
        // and pairing time untouched.
        var devices = new List<PairedDevice>();
        var seen = new HashSet<Guid>();
        var migrated = false;
        foreach (var device in stored)
        {
            if (!TryFromHex(device.TokenHash, out _))
            {
                migrated = true;
                continue;
            }

            var entry = device;
            if (string.IsNullOrWhiteSpace(entry.DeviceName))
            {
                entry = entry with { DeviceName = "Android" };
                migrated = true;
            }

            if (entry.Id == Guid.Empty || !seen.Add(entry.Id))
            {
                entry = entry with { Id = Guid.NewGuid() };
                seen.Add(entry.Id);
                migrated = true;
            }

            devices.Add(entry);
        }

        return (devices, migrated);
    }

    private bool TrySaveLocked()
    {
        try
        {
            SaveLocked();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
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
        _lastSavedAt = _clock();
        _dirty = false;
    }
}
