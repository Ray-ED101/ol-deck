namespace RayedDeck.Core;

public enum TileIconWriteStatus
{
    Stored,
    Invalid,
    Full,
}

/// <summary>
/// Custom tile icons, per paired device, on disk beside the other
/// stores. The phone (or the PC editor) names an icon by an opaque
/// 32-hex id and nothing else: the storage name is derived here from
/// the validated device id and that id, so no path, traversal or file
/// name can arrive over the wire. Bytes are accepted only as a real
/// PNG header inside the contract's bounds — at most 256 KiB, at most
/// 1024 pixels a side — and a device holds at most
/// <see cref="MaxPerDevice"/> icons, a new one past that refused
/// rather than an old one silently evicted (a tile may still name it).
/// Replacing an id the device already holds is always allowed.
///
/// Writes are atomic the way the other stores are: a temporary file in
/// the device's own folder, then a move over the old picture, so a
/// crash mid-write leaves the old icon or none, never half a PNG.
/// </summary>
public sealed class TileIconStore
{
    public const int MaxBytes = 262_144;
    public const int MaxDimension = 1024;
    public const int MaxPerDevice = 128;

    private readonly string _folder;
    private readonly object _gate = new();

    public TileIconStore(string folder) => _folder = folder;

    /// <summary>Whether bytes may be stored: PNG signature and IHDR,
    /// bounded size and dimensions. Checksums and pixels stay the
    /// decoders' business, exactly as for PC app icons.</summary>
    public static bool IsAcceptablePng(byte[]? bytes) =>
        bytes is { Length: > 0 and <= MaxBytes }
        && CustomAppIconRules.TryReadPngSize(bytes, out var width, out var height)
        && width <= MaxDimension && height <= MaxDimension;

    public TileIconWriteStatus Put(Guid deviceId, string? id, byte[]? png)
    {
        if (!PanelLayoutRules.IsOpaqueId(id) || !IsAcceptablePng(png))
        {
            return TileIconWriteStatus.Invalid;
        }

        lock (_gate)
        {
            var folder = DeviceFolder(deviceId);
            var path = Path.Combine(folder, id + ".png");
            if (!File.Exists(path)
                && Directory.Exists(folder)
                && Directory.GetFiles(folder, "*.png").Length >= MaxPerDevice)
            {
                return TileIconWriteStatus.Full;
            }

            Directory.CreateDirectory(folder);
            var temporary = Path.Combine(folder, $".{id}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporary, png!);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }

            return TileIconWriteStatus.Stored;
        }
    }

    /// <summary>One device's icon, or null: an id another device holds,
    /// a malformed id and a picture that was never stored are the same
    /// honest absence.</summary>
    public byte[]? Get(Guid deviceId, string? id)
    {
        if (!PanelLayoutRules.IsOpaqueId(id))
        {
            return null;
        }

        lock (_gate)
        {
            var path = Path.Combine(DeviceFolder(deviceId), id + ".png");
            try
            {
                var bytes = File.Exists(path) ? File.ReadAllBytes(path) : null;
                // A file damaged on disk since it was accepted is no
                // icon, not bytes a phone is asked to decode.
                return IsAcceptablePng(bytes) ? bytes : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    /// <summary>A device's icons go with its pairing.</summary>
    public void RemoveDevice(Guid deviceId)
    {
        lock (_gate)
        {
            var folder = DeviceFolder(deviceId);
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private string DeviceFolder(Guid deviceId) =>
        Path.Combine(_folder, deviceId.ToString("N"));
}

/// <summary>
/// The icon theming treatment, as pure pixel maths both previews use:
/// a luminance-preserving accent duotone. Alpha is kept exactly, the
/// pixel's luminance decides where it lands between a lifted shadow
/// of the accent and the accent lightened toward white, and dark
/// pixels are lifted first so a near-black logo stays recognisable on
/// a dark card instead of vanishing into it. Original colours are the
/// tile's <c>iconThemed:false</c>, never a different picture.
/// </summary>
public static class IconTheming
{
    /// <summary>One BGRA pixel themed. Fully transparent stays fully
    /// transparent, colour and all, so no halo appears where the icon
    /// drew nothing.</summary>
    public static (byte B, byte G, byte R, byte A) Duotone(
        byte b, byte g, byte r, byte a, (int R, int G, int B) accent)
    {
        if (a == 0)
        {
            return (b, g, r, a);
        }

        // Rec. 709 luminance, 0..1, then lifted: the darkest drawn
        // pixel lands at 0.32 of the ramp, not at black.
        var luminance = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
        var t = 0.32 + 0.68 * luminance;
        static byte Channel(int accentChannel, double t)
        {
            // Below the accent, scale it down; above, walk to white.
            // The accent itself sits at t = 0.72, so a mid logo reads
            // as the accent and its highlights stay brighter than it.
            var value = t <= 0.72
                ? accentChannel * (t / 0.72)
                : accentChannel + (255 - accentChannel) * ((t - 0.72) / 0.28);
            return (byte)Math.Clamp(Math.Round(value), 0, 255);
        }

        return (Channel(accent.B, t), Channel(accent.G, t), Channel(accent.R, t), a);
    }

    /// <summary>A whole tightly packed BGRA bitmap themed in place.</summary>
    public static void DuotoneBgra(Span<byte> bgra, (int R, int G, int B) accent)
    {
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (b, g, r, a) = Duotone(bgra[i], bgra[i + 1], bgra[i + 2], bgra[i + 3], accent);
            bgra[i] = b;
            bgra[i + 1] = g;
            bgra[i + 2] = r;
            bgra[i + 3] = a;
        }
    }
}
