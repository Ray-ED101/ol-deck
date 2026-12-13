namespace RayedDeck.Core;

/// <summary>Input validation at the protocol boundary.</summary>
public static class Validation
{
    public const int MaxDeviceNameLength = 64;

    /// <summary>A pairing code is exactly six ASCII digits.</summary>
    public static bool IsValidPairingCode(string? code) =>
        code is { Length: 6 } && code.All(c => c is >= '0' and <= '9');

    public static bool IsValidVolumeLevel(int? level) => level is >= 0 and <= 100;

    /// <summary>
    /// Normalizes a device name for display/storage: trims, drops control
    /// characters, caps the length, and falls back to "Android".
    /// </summary>
    public static string NormalizeDeviceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Android";
        }

        var cleaned = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return "Android";
        }

        return cleaned.Length <= MaxDeviceNameLength
            ? cleaned
            : cleaned[..MaxDeviceNameLength].TrimEnd();
    }
}
