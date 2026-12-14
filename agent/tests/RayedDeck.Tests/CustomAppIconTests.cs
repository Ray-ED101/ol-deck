using System.Buffers.Binary;
using RayedDeck.Core;

namespace RayedDeck.Tests;

public class CustomAppIconTests
{
    /// <summary>Bytes with a real PNG header claiming a size, which is
    /// all the boundary check reads; the pixels are the phone
    /// decoder's business, and in the agent they are GDI+'s own.</summary>
    private static byte[] FakePng(int width, int height, int length = 64)
    {
        var bytes = new byte[Math.Max(length, 33)];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        return bytes;
    }

    private static CustomApp App(string? id = null, string label = "OBS") =>
        new(id ?? CustomAppRules.NewId(), label, @"C:\Tools\thing.exe");

    private static CustomAppLookup Found(CustomApp app) =>
        new(CustomAppLookupStatus.Found, app);

    /// <summary>A service over counted, settable Windows halves, so a
    /// test can say exactly when the disk or the extractor was asked.</summary>
    private sealed class Harness
    {
        public CustomAppIconStamp? Stamp = new(1_000, 123);
        public byte[]? Png = FakePng(256, 256);
        public int Stamps;
        public int Extracts;
        public CustomAppIconService Service { get; }

        public Harness() => Service = new CustomAppIconService(
            _ => { Stamps++; return Stamp; },
            _ => { Extracts++; return Png; });
    }

    [Fact]
    public void EncodingStartsAtTheIconsOwnSizeAndOnlyStepsDown()
    {
        Assert.Equal([256, 192, 128, 96, 64, 32], CustomAppIconRules.EncodingSizes(256));
        // Bigger than the cap is capped, never served as it stands.
        Assert.Equal([256, 192, 128, 96, 64, 32], CustomAppIconRules.EncodingSizes(512));
        Assert.Equal([48, 32], CustomAppIconRules.EncodingSizes(48));
        Assert.Equal([32], CustomAppIconRules.EncodingSizes(32));
        Assert.Equal([20], CustomAppIconRules.EncodingSizes(20));
        Assert.Empty(CustomAppIconRules.EncodingSizes(0));
        Assert.Empty(CustomAppIconRules.EncodingSizes(-1));
    }

    [Fact]
    public void ATransparentIconIsNoLogoAndATraceOfAlphaIsDrawn()
    {
        var pixels = new byte[4 * 4 * 4];
        Assert.False(CustomAppIconRules.HasVisiblePixel(pixels, 4, 4));
        // Colour without alpha is still invisible.
        pixels[0] = pixels[1] = pixels[2] = 255;
        Assert.False(CustomAppIconRules.HasVisiblePixel(pixels, 4, 4));
        pixels[^1] = 1; // the last pixel, barely there: a soft shadow counts
        Assert.True(CustomAppIconRules.HasVisiblePixel(pixels, 4, 4));
        // A layout that cannot be what it claims is not guessed at.
        Assert.False(CustomAppIconRules.HasVisiblePixel(pixels, 5, 4));
        Assert.False(CustomAppIconRules.HasVisiblePixel(pixels, 0, 4));
        Assert.False(CustomAppIconRules.HasVisiblePixel([], 4, 4));
    }

    [Fact]
    public void APngHeaderIsReadAndAnythingElseIsRefused()
    {
        Assert.True(CustomAppIconRules.TryReadPngSize(FakePng(256, 128), out var width, out var height));
        Assert.Equal((256, 128), (width, height));

        Assert.False(CustomAppIconRules.TryReadPngSize(null, out _, out _));
        Assert.False(CustomAppIconRules.TryReadPngSize([], out _, out _));
        Assert.False(CustomAppIconRules.TryReadPngSize(FakePng(256, 256)[..32], out _, out _));
        Assert.False(CustomAppIconRules.TryReadPngSize(FakePng(0, 256), out _, out _));
        Assert.False(CustomAppIconRules.TryReadPngSize(FakePng(256, 0), out _, out _));

        var jpeg = FakePng(256, 256);
        jpeg[0] = 0xFF;
        Assert.False(CustomAppIconRules.TryReadPngSize(jpeg, out _, out _));

        var notIhdr = FakePng(256, 256);
        "IDAT"u8.CopyTo(notIhdr.AsSpan(12));
        Assert.False(CustomAppIconRules.TryReadPngSize(notIhdr, out _, out _));

        var wrongChunk = FakePng(256, 256);
        BinaryPrimitives.WriteUInt32BigEndian(wrongChunk.AsSpan(8), 12);
        Assert.False(CustomAppIconRules.TryReadPngSize(wrongChunk, out _, out _));
    }

    [Fact]
    public void OnlyABoundedPngMayBeServed()
    {
        Assert.True(CustomAppIconRules.IsAcceptablePng(FakePng(256, 256)));
        Assert.True(CustomAppIconRules.IsAcceptablePng(
            FakePng(256, 256, CustomAppIconRules.MaxBytes)));
        Assert.False(CustomAppIconRules.IsAcceptablePng(FakePng(257, 256)));
        Assert.False(CustomAppIconRules.IsAcceptablePng(FakePng(256, 257)));
        Assert.False(CustomAppIconRules.IsAcceptablePng(
            FakePng(256, 256, CustomAppIconRules.MaxBytes + 1)));
        Assert.False(CustomAppIconRules.IsAcceptablePng([1, 2, 3]));
        Assert.False(CustomAppIconRules.IsAcceptablePng([]));
        Assert.False(CustomAppIconRules.IsAcceptablePng(null));
        Assert.Equal(262_144, CustomAppIconRules.MaxBytes);
        Assert.Equal(256, CustomAppIconRules.MaxDimension);
    }

    [Theory]
    [InlineData(CustomAppIconStatus.MalformedId, 400)]
    [InlineData(CustomAppIconStatus.Unknown, 404)]
    [InlineData(CustomAppIconStatus.Missing, 404)]
    [InlineData(CustomAppIconStatus.NoIcon, 404)]
    [InlineData(CustomAppIconStatus.Found, 200)]
    public void StatusesMapOntoTheProtocol(CustomAppIconStatus status, int http) =>
        Assert.Equal(http, new CustomAppIconResult(status, null).HttpStatusCode);

    [Fact]
    public void AMalformedIdIsRefusedBeforeTheDiskIsTouched()
    {
        var harness = new Harness();
        var result = harness.Service.Get(@"C:\Tools\thing.exe",
            new CustomAppLookup(CustomAppLookupStatus.MalformedId, null));
        Assert.Equal(CustomAppIconStatus.MalformedId, result.Status);
        Assert.Equal(400, result.HttpStatusCode);
        Assert.Null(result.Png);
        Assert.Equal((0, 0), (harness.Stamps, harness.Extracts));
    }

    [Fact]
    public void AnUnknownIdAndAMissingProgramAreHonest404s()
    {
        var harness = new Harness();
        var unknown = harness.Service.Get(CustomAppRules.NewId(),
            new CustomAppLookup(CustomAppLookupStatus.Unknown, null));
        Assert.Equal(CustomAppIconStatus.Unknown, unknown.Status);
        Assert.Equal((0, 0), (harness.Stamps, harness.Extracts));

        harness.Stamp = null; // uninstalled since it was chosen
        var app = App();
        var missing = harness.Service.Get(app.Id, Found(app));
        Assert.Equal(CustomAppIconStatus.Missing, missing.Status);
        Assert.Equal(404, missing.HttpStatusCode);
        Assert.Null(missing.Png);
        Assert.Equal(0, harness.Extracts);
    }

    [Fact]
    public void ARealIconIsExtractedOnceAndARenameKeepsIt()
    {
        var harness = new Harness();
        var app = App();
        var first = harness.Service.Get(app.Id, Found(app));
        Assert.Equal(CustomAppIconStatus.Found, first.Status);
        Assert.Equal(200, first.HttpStatusCode);
        Assert.Same(harness.Png, first.Png);

        // The same tile again, and the same program renamed at the PC:
        // one id, one stamp, one extraction.
        Assert.Same(first.Png, harness.Service.Get(app.Id, Found(app)).Png);
        var renamed = app with { Label = "OBS Studio" };
        Assert.Same(first.Png, harness.Service.Get(renamed.Id, Found(renamed)).Png);
        Assert.Equal(1, harness.Extracts);
    }

    [Fact]
    public void AProgramUpdatedInPlaceIsExtractedAgain()
    {
        var harness = new Harness();
        var app = App();
        _ = harness.Service.Get(app.Id, Found(app));

        harness.Png = FakePng(128, 128);
        harness.Stamp = new CustomAppIconStamp(2_000, 123); // a different file
        Assert.Same(harness.Png, harness.Service.Get(app.Id, Found(app)).Png);
        Assert.Equal(2, harness.Extracts);

        harness.Stamp = new CustomAppIconStamp(2_000, 456); // same size, written again
        _ = harness.Service.Get(app.Id, Found(app));
        Assert.Equal(3, harness.Extracts);
    }

    [Fact]
    public void NoIconIsCachedAgainstItsStampToo()
    {
        var harness = new Harness { Png = null };
        var app = App();
        Assert.Equal(CustomAppIconStatus.NoIcon, harness.Service.Get(app.Id, Found(app)).Status);
        Assert.Equal(CustomAppIconStatus.NoIcon, harness.Service.Get(app.Id, Found(app)).Status);
        Assert.Equal(1, harness.Extracts);

        // An update that brings an icon is a new stamp, so it is asked again.
        harness.Png = FakePng(256, 256);
        harness.Stamp = new CustomAppIconStamp(1_000, 999);
        Assert.Equal(CustomAppIconStatus.Found, harness.Service.Get(app.Id, Found(app)).Status);
        Assert.Equal(2, harness.Extracts);
    }

    [Fact]
    public void WhatWindowsGivesUpStillHasToFitTheCaps()
    {
        foreach (var unacceptable in new[]
                 {
                     FakePng(512, 512),
                     FakePng(256, 256, CustomAppIconRules.MaxBytes + 1),
                     new byte[] { 1, 2, 3 },
                 })
        {
            var harness = new Harness { Png = unacceptable };
            var app = App();
            var result = harness.Service.Get(app.Id, Found(app));
            Assert.Equal(CustomAppIconStatus.NoIcon, result.Status);
            Assert.Null(result.Png);
        }
    }

    [Fact]
    public void ARemovedOrMissingProgramLeavesNoStaleLogo()
    {
        var harness = new Harness();
        var app = App();
        _ = harness.Service.Get(app.Id, Found(app));

        // Removed at the PC: the id stops resolving, and if the very
        // same entry somehow resolves again it is extracted afresh
        // rather than served from before the removal.
        _ = harness.Service.Get(app.Id, new CustomAppLookup(CustomAppLookupStatus.Unknown, null));
        _ = harness.Service.Get(app.Id, Found(app));
        Assert.Equal(2, harness.Extracts);

        // Gone from the disk, then back with the same stamp: the same.
        harness.Stamp = null;
        Assert.Equal(CustomAppIconStatus.Missing, harness.Service.Get(app.Id, Found(app)).Status);
        harness.Stamp = new CustomAppIconStamp(1_000, 123);
        _ = harness.Service.Get(app.Id, Found(app));
        Assert.Equal(3, harness.Extracts);
    }

    [Fact]
    public void TheCacheHoldsNoMorePicturesThanThereCanBeApps()
    {
        var extracts = new Dictionary<string, int>();
        var service = new CustomAppIconService(
            _ => new CustomAppIconStamp(1, 1),
            app =>
            {
                extracts[app.Id] = extracts.GetValueOrDefault(app.Id) + 1;
                return FakePng(64, 64);
            });
        var apps = Enumerable.Range(0, CustomAppRules.MaxApps + 1).Select(_ => App()).ToList();
        foreach (var app in apps)
        {
            _ = service.Get(app.Id, Found(app));
        }

        // The newest is still held; the oldest was evicted for it.
        _ = service.Get(apps[^1].Id, Found(apps[^1]));
        Assert.Equal(1, extracts[apps[^1].Id]);
        _ = service.Get(apps[0].Id, Found(apps[0]));
        Assert.Equal(2, extracts[apps[0].Id]);
    }

    [Fact]
    public void TilesAskingAtOnceExtractOnce()
    {
        var extracts = 0;
        var service = new CustomAppIconService(
            _ => new CustomAppIconStamp(1, 1),
            _ =>
            {
                Interlocked.Increment(ref extracts);
                Thread.Sleep(10); // long enough for the others to pile up
                return FakePng(256, 256);
            });
        var app = App();
        var results = new CustomAppIconResult[16];
        Parallel.For(0, results.Length, i => results[i] = service.Get(app.Id, Found(app)));
        Assert.All(results, result => Assert.Equal(CustomAppIconStatus.Found, result.Status));
        Assert.Equal(1, extracts);
    }
}
