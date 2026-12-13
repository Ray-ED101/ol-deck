using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

// Build-time MSBuild task (see AppIcon.targets); it is not part of the agent
// assembly. The repository is published as UTF-8 text only, so a binary .ico
// cannot be committed: the icon is drawn from pure geometry here and written
// into obj/ on every build host, Linux CI included. No System.Drawing, no
// fonts, no image libraries — the "ol." mark is three signed-distance shapes
// (a ring, a capsule and a dot) on black, antialiased by distance.
public sealed class GenerateAppIcon : Task
{
    private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    // Brand blue #2997ff.
    private const double BlueR = 0x29, BlueG = 0x97, BlueB = 0xff;

    [Required]
    public string OutputPath { get; set; } = string.Empty;

    public override bool Execute()
    {
        var images = new List<byte[]>();
        foreach (var size in Sizes)
        {
            var pixels = Draw(size);
            // The standard .ico layout: BMP entries up to 128, PNG for 256.
            images.Add(size >= 256 ? Png(size, pixels) : Bmp(size, pixels));
        }

        var directory = Path.GetDirectoryName(OutputPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var stream = new FileStream(OutputPath, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0); // reserved
        writer.Write((ushort)1); // type: icon
        writer.Write((ushort)Sizes.Length);
        var offset = 6 + 16 * Sizes.Length;
        for (var i = 0; i < Sizes.Length; i++)
        {
            writer.Write((byte)(Sizes[i] >= 256 ? 0 : Sizes[i])); // 0 means 256
            writer.Write((byte)(Sizes[i] >= 256 ? 0 : Sizes[i]));
            writer.Write((byte)0); // palette colours
            writer.Write((byte)0); // reserved
            writer.Write((ushort)1); // colour planes
            writer.Write((ushort)32); // bits per pixel
            writer.Write(images[i].Length);
            writer.Write(offset);
            offset += images[i].Length;
        }

        foreach (var image in images)
        {
            writer.Write(image);
        }

        return true;
    }

    /// <summary>Top-down RGBA pixels for one size. Coordinates are in unit
    /// space (0..1 across the icon), so every size draws the same mark:
    /// white "o" and "l" sharing a baseline, then the blue dot.</summary>
    private static byte[] Draw(int size)
    {
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var u = (x + 0.5) / size;
                var v = (y + 0.5) / size;

                // "o": a ring. "l": a vertical capsule with rounded ends,
                // taller than the "o" and ending on the same baseline.
                var ring = Math.Abs(Distance(u, v, 0.335, 0.575) - 0.144) - 0.041;
                var stem = Capsule(u, v, 0.61, 0.241, 0.719) - 0.041;
                var white = Coverage(Math.Min(ring, stem), size);
                var dot = Coverage(Distance(u, v, 0.795, 0.705) - 0.055, size);

                // Black background, white letters over it, blue dot on top.
                var r = 255 * white;
                var g = 255 * white;
                var b = 255 * white;
                r += (BlueR - r) * dot;
                g += (BlueG - g) * dot;
                b += (BlueB - b) * dot;

                var i = (y * size + x) * 4;
                pixels[i] = (byte)Math.Round(r);
                pixels[i + 1] = (byte)Math.Round(g);
                pixels[i + 2] = (byte)Math.Round(b);
                pixels[i + 3] = 255;
            }
        }

        return pixels;
    }

    private static double Distance(double u, double v, double x, double y) =>
        Math.Sqrt((u - x) * (u - x) + (v - y) * (v - y));

    /// <summary>Distance to a vertical line segment at x, from top to bottom.</summary>
    private static double Capsule(double u, double v, double x, double top, double bottom) =>
        Distance(u, v, x, Math.Max(top, Math.Min(bottom, v)));

    /// <summary>Signed distance (unit space) to pixel coverage, with a
    /// one-pixel antialiasing ramp centred on the shape's edge.</summary>
    private static double Coverage(double distance, int size) =>
        Math.Max(0, Math.Min(1, 0.5 - distance * size));

    /// <summary>One 32-bpp BMP icon entry: BITMAPINFOHEADER with doubled
    /// height, bottom-up BGRA pixels, then an all-zero AND mask (the alpha
    /// channel carries the shape; this icon is fully opaque anyway).</summary>
    private static byte[] Bmp(int size, byte[] pixels)
    {
        var maskRow = (size + 31) / 32 * 4; // 1 bpp, rows padded to 32 bits
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40); // BITMAPINFOHEADER size
        writer.Write(size);
        writer.Write(size * 2); // pixels + AND mask
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0); // BI_RGB
        writer.Write(size * size * 4 + maskRow * size);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        for (var y = size - 1; y >= 0; y--)
        {
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                writer.Write(pixels[i + 2]);
                writer.Write(pixels[i + 1]);
                writer.Write(pixels[i]);
                writer.Write(pixels[i + 3]);
            }
        }

        writer.Write(new byte[maskRow * size]);
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>A minimal RGBA PNG. The image data uses stored (uncompressed)
    /// DEFLATE blocks inside a zlib wrapper, so the encoder needs no
    /// compression library and produces identical bytes on every host.</summary>
    private static byte[] Png(int size, byte[] pixels)
    {
        var raw = new byte[size * (1 + size * 4)];
        for (var y = 0; y < size; y++)
        {
            // Filter byte 0 (none), then the row.
            Array.Copy(pixels, y * size * 4, raw, y * (1 + size * 4) + 1, size * 4);
        }

        using var stream = new MemoryStream();
        stream.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
        var header = new MemoryStream();
        WriteBigEndian(header, (uint)size);
        WriteBigEndian(header, (uint)size);
        header.Write(new byte[] { 8, 6, 0, 0, 0 }, 0, 5); // 8-bit RGBA
        Chunk(stream, "IHDR", header.ToArray());
        Chunk(stream, "IDAT", ZlibStored(raw));
        Chunk(stream, "IEND", Array.Empty<byte>());
        return stream.ToArray();
    }

    private static byte[] ZlibStored(byte[] data)
    {
        using var stream = new MemoryStream();
        stream.WriteByte(0x78); // zlib: 32K window
        stream.WriteByte(0x01); // no/low compression, check bits valid
        var at = 0;
        do
        {
            var length = Math.Min(65535, data.Length - at);
            var last = at + length >= data.Length;
            stream.WriteByte((byte)(last ? 1 : 0)); // BFINAL, BTYPE=stored
            stream.WriteByte((byte)length);
            stream.WriteByte((byte)(length >> 8));
            stream.WriteByte((byte)~length);
            stream.WriteByte((byte)(~length >> 8));
            stream.Write(data, at, length);
            at += length;
        }
        while (at < data.Length);

        uint a = 1, b = 0; // Adler-32 of the uncompressed data
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        WriteBigEndian(stream, (b << 16) | a);
        return stream.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        WriteBigEndian(stream, (uint)data.Length);
        var body = new byte[4 + data.Length];
        for (var i = 0; i < 4; i++)
        {
            body[i] = (byte)type[i];
        }

        Array.Copy(data, 0, body, 4, data.Length);
        stream.Write(body, 0, body.Length);
        WriteBigEndian(stream, Crc32(body));
    }

    private static void WriteBigEndian(Stream stream, uint value)
    {
        stream.WriteByte((byte)(value >> 24));
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data)
        {
            crc ^= value;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
