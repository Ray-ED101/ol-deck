using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The Windows half of a PC app tile's real logo: stamping a registered
/// executable, and extracting the icon inside it. When to ask again, and
/// what may go over the protocol, is Core's business.
///
/// The icon is the executable's own first icon resource — the one
/// Explorer shows for the program — asked of Windows at 256 pixels
/// through <see cref="Icon.ExtractIcon(string, int, int)"/>. That is
/// deliberately not <see cref="Icon.ExtractAssociatedIcon(string)"/>:
/// the associated icon comes back at the system large-icon size,
/// normally 32 pixels, which is a blur stretched over a phone tile, and
/// for a program with no icon of its own it can hand back Windows'
/// generic program picture, which would be a made-up logo. Asking for
/// the resource itself gives the 256-pixel picture where the program
/// ships one, Windows' own resample where its best is smaller (soft,
/// because there is nothing sharper in the file), and nothing at all
/// where there is no icon resource, so the phone falls back honestly
/// instead of showing a generic icon as if it were the program's.
///
/// Only a program already registered at the PC ever reaches here, its
/// path goes no further than the extraction call, and every failure is
/// "no icon": a logo is decoration on a tile that already works, and
/// nothing about it may take the server down or quote a path into an
/// error or the log.
/// </summary>
internal static class CustomAppIconExtractor
{
    /// <summary>The executable's size and last-write time, or null when
    /// it is no longer there — checked the launch endpoint's way, shape
    /// and file-not-directory included, because programs get
    /// uninstalled between being chosen and being drawn.</summary>
    public static CustomAppIconStamp? Stamp(CustomApp app)
    {
        if (!CustomAppLauncher.IsPresent(app.ExecutablePath))
        {
            return null;
        }

        try
        {
            var file = new FileInfo(app.ExecutablePath);
            return file.Exists
                ? new CustomAppIconStamp(file.Length, file.LastWriteTimeUtc.Ticks)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The program's icon as a PNG inside Core's caps, or null
    /// when it has none, Windows will not give one up, or the picture is
    /// transparent in every pixel.</summary>
    public static byte[]? Extract(CustomApp app)
    {
        try
        {
            if (!CustomAppLauncher.IsPresent(app.ExecutablePath))
            {
                return null;
            }

            // Index 0 is the first icon resource, the program's own
            // face; a program carrying none is null here, not a generic.
            using var icon = Icon.ExtractIcon(
                app.ExecutablePath, 0, CustomAppIconRules.MaxDimension);
            return icon is null ? null : Render(icon);
        }
        catch (Exception)
        {
            // The whole boundary, on purpose: a corrupt resource, a
            // file locked or gone mid-read, a GDI+ refusal (which likes
            // to call itself out of memory) — each is a tile without a
            // logo, never a failed request. The exception's own message
            // can quote the path, so it goes no further than this catch.
            return null;
        }
    }

    /// <summary>The icon drawn once, transparency kept, then encoded at
    /// the largest size whose PNG is inside the byte cap.</summary>
    private static byte[]? Render(Icon icon)
    {
        using var bitmap = icon.ToBitmap();
        if (bitmap.Width <= 0 || bitmap.Height <= 0
            || TightBgra(bitmap) is not { } pixels
            || !CustomAppIconRules.HasVisiblePixel(pixels, bitmap.Width, bitmap.Height))
        {
            return null;
        }

        // Asked for square, but nothing here trusts that: the steps are
        // the longer side's, and a step down keeps the shape.
        foreach (var size in CustomAppIconRules.EncodingSizes(
                     Math.Max(bitmap.Width, bitmap.Height)))
        {
            using var scaled = size >= Math.Max(bitmap.Width, bitmap.Height)
                ? null
                : Scale(bitmap, size);
            using var stream = new MemoryStream();
            (scaled ?? bitmap).Save(stream, ImageFormat.Png);
            if (stream.Length <= CustomAppIconRules.MaxBytes)
            {
                return stream.ToArray();
            }
        }

        return null;
    }

    /// <summary>The bitmap's pixels as tightly packed BGRA, whatever
    /// format GDI+ was holding them in, or null for a layout this will
    /// not guess at.</summary>
    private static byte[]? TightBgra(Bitmap bitmap)
    {
        var data = bitmap.LockBits(
            new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var rowBytes = bitmap.Width * 4;
            if (data.Stride < rowBytes)
            {
                return null;
            }

            var pixels = new byte[rowBytes * bitmap.Height];
            for (var y = 0; y < bitmap.Height; y++)
            {
                Marshal.Copy(
                    IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * rowBytes, rowBytes);
            }

            return pixels;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>One step down, aspect kept and transparency preserved:
    /// only ever smaller, because Windows has already done any growing
    /// the program's own icon needed.</summary>
    private static Bitmap Scale(Bitmap bitmap, int size)
    {
        var scale = (double)size / Math.Max(bitmap.Width, bitmap.Height);
        var scaled = new Bitmap(
            Math.Max(1, (int)Math.Round(bitmap.Width * scale)),
            Math.Max(1, (int)Math.Round(bitmap.Height * scale)),
            PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(scaled);
        graphics.CompositingMode = CompositingMode.SourceOver;
        graphics.CompositingQuality = CompositingQuality.HighQuality;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.Half;
        graphics.SmoothingMode = SmoothingMode.HighQuality;
        graphics.DrawImage(bitmap, new Rectangle(0, 0, scaled.Width, scaled.Height));
        return scaled;
    }
}
