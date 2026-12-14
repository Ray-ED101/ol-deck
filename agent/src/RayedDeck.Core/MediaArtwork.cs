using System.Security.Cryptography;

namespace RayedDeck.Core;

/// <summary>One track's artwork, exactly as Windows handed it over. The id
/// is the lowercase hex SHA-256 of the bytes, so the phone can tell from
/// the state alone whether it already has this picture.</summary>
public sealed record Artwork(string Id, string ContentType, byte[] Bytes);

/// <summary>
/// Validates media artwork at the boundary. Whatever app is playing
/// supplies the thumbnail, so the bytes are untrusted input: only PNG,
/// JPEG and WebP (identified by their magic bytes, never by a claimed
/// content type) up to 2 MiB are served, and anything else is simply
/// "no artwork" rather than something the phone is asked to decode.
/// </summary>
public static class MediaArtwork
{
    /// <summary>2 MiB. Thumbnails are far smaller; this only stops a
    /// misbehaving app making the agent hold and serve a huge image.</summary>
    public const int MaxBytes = 2_097_152;

    /// <summary>The artwork, or null when the bytes are missing, empty,
    /// oversized, or not one of the image formats we serve.</summary>
    public static Artwork? FromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0 || bytes.Length > MaxBytes)
        {
            return null;
        }

        return SniffContentType(bytes) is { } contentType
            ? new Artwork(Convert.ToHexStringLower(SHA256.HashData(bytes)), contentType, bytes)
            : null;
    }

    /// <summary>An artwork id is exactly 64 lowercase hex characters, the
    /// shape <see cref="FromBytes"/> produces. Anything else names no
    /// artwork, including an uppercase spelling of a real id.</summary>
    public static bool IsValidId(string? id) =>
        id is { Length: 64 } && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string? SniffContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 8 &&
            bytes[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        // RIFF container, four size bytes, then the WebP form type. A WAV
        // is RIFF too, so both markers have to be there.
        if (bytes.Length >= 12 &&
            bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }
}
