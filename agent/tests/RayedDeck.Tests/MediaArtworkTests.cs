using System.Security.Cryptography;
using RayedDeck.Core;

namespace RayedDeck.Tests;

public class MediaArtworkTests
{
    private static byte[] Png() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 74, 70, 73, 70, 0];

    private static byte[] WebP() => [.. "RIFF"u8, 20, 0, 0, 0, .. "WEBP"u8, .. "VP8 "u8];

    [Fact]
    public void FormatsAreSniffedFromMagicBytes()
    {
        Assert.Equal("image/png", MediaArtwork.FromBytes(Png())!.ContentType);
        Assert.Equal("image/jpeg", MediaArtwork.FromBytes(Jpeg())!.ContentType);
        Assert.Equal("image/webp", MediaArtwork.FromBytes(WebP())!.ContentType);
    }

    [Fact]
    public void IdIsTheLowercaseHexSha256OfTheExactBytes()
    {
        var bytes = Png();
        var artwork = MediaArtwork.FromBytes(bytes)!;

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), artwork.Id);
        Assert.Equal(64, artwork.Id.Length);
        Assert.True(MediaArtwork.IsValidId(artwork.Id));
        Assert.Same(bytes, artwork.Bytes);
        // Same picture, same id; one byte different, a different id.
        Assert.Equal(artwork.Id, MediaArtwork.FromBytes(Png())!.Id);
        Assert.NotEqual(artwork.Id, MediaArtwork.FromBytes([.. Png(), 5])!.Id);
    }

    [Fact]
    public void AnythingElseIsNoArtwork()
    {
        Assert.Null(MediaArtwork.FromBytes(null));
        Assert.Null(MediaArtwork.FromBytes([]));
        Assert.Null(MediaArtwork.FromBytes("not an image"u8.ToArray()));
        Assert.Null(MediaArtwork.FromBytes([0x47, 0x49, 0x46, 0x38, 0x39, 0x61])); // GIF
        Assert.Null(MediaArtwork.FromBytes([.. "RIFF"u8, 20, 0, 0, 0, .. "WAVE"u8])); // WAV
        Assert.Null(MediaArtwork.FromBytes(Png()[..7])); // truncated signature
        Assert.Null(MediaArtwork.FromBytes([0xFF, 0xD8])); // truncated JPEG
    }

    [Fact]
    public void SizeCapIsTwoMebibytesExactly()
    {
        var atCap = new byte[MediaArtwork.MaxBytes];
        Png().CopyTo(atCap, 0);
        Assert.NotNull(MediaArtwork.FromBytes(atCap));

        var overCap = new byte[MediaArtwork.MaxBytes + 1];
        Png().CopyTo(overCap, 0);
        Assert.Null(MediaArtwork.FromBytes(overCap));
        Assert.Equal(2_097_152, MediaArtwork.MaxBytes);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("0123456789abcdef", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0", false)]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", false)]
    [InlineData("../../etc/passwd", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IdShape(string? id, bool valid) => Assert.Equal(valid, MediaArtwork.IsValidId(id));
}
