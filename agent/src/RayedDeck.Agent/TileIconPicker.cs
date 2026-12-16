using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using RayedDeck.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace RayedDeck.Agent;

/// <summary>
/// A custom tile icon picked at the PC: an image file the person
/// chooses, normalised here to a square PNG inside the tile-icon
/// contract (centre-cropped, at most 256 pixels and 256 KiB, stepping
/// down rather than giving up) and stored for the device under a new
/// opaque id. The file's path goes no further than the dialog; the
/// layout and the phone see the id and the picture only.
///
/// The picture is decoded by Windows' own imaging — the same codecs
/// WPF read through, WebP included where Windows has it — and not by
/// System.Drawing, whose users are the backend's icon extraction
/// and the preview's tinting, and which could not read half the
/// filter below anyway.
/// </summary>
internal static class TileIconPicker
{
    /// <summary>The new icon's id, or null when nothing was picked or
    /// the picture would not decode or store. The caller says which in
    /// its own words only where it can know; a cancelled dialog is
    /// silence.</summary>
    public static async Task<string?> PickAsync(
        Window owner, AgentServer server, Guid deviceId)
    {
        // One picture, of the kinds Windows decodes, owned by the
        // editor window. The WinUI picker takes no title and no
        // "all files" row beside a filter, so a picture in some
        // other coat is not offered; what is offered is still
        // checked whole below, exactly as before.
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SettingsIdentifier = "ol-deck-tile-icons",
        };
        foreach (var kind in new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp" })
        {
            picker.FileTypeFilter.Add(kind);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, DeckUi.Handle(owner));
        var picked = await picker.PickSingleFileAsync();
        if (picked is null)
        {
            return null;
        }

        byte[]? png;
        try
        {
            png = !string.IsNullOrEmpty(picked.Path)
                    && new FileInfo(picked.Path).Length <= 32 * 1024 * 1024
                ? await NormaliseAsync(await File.ReadAllBytesAsync(picked.Path))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            png = null;
        }

        if (png is null)
        {
            await DeckUi.MessageAsync(owner, "Tile icon",
                "That picture could not be read as an image, so no icon was changed.");
            return null;
        }

        var id = Guid.NewGuid().ToString("N");
        try
        {
            if (server.TileIcons.Put(deviceId, id, png) != TileIconWriteStatus.Stored)
            {
                await DeckUi.MessageAsync(owner, "Tile icon",
                    "This phone already has as many tile icons on this PC as it may, "
                    + "so no icon was changed.");
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await DeckUi.MessageAsync(owner, "Tile icon",
                "The icon could not be saved on this PC, so nothing was changed.");
            return null;
        }

        return id;
    }

    /// <summary>The picture centre-cropped square and encoded at the
    /// largest step whose PNG the store accepts, or null when Windows
    /// will not decode it or no step fits. The first frame of a GIF,
    /// transparency kept premultiplied through the scale so an edge
    /// wears no halo, and the camera's orientation tag ignored — the
    /// picture as WPF read it, not turned by a tag the tile never
    /// knew about.</summary>
    private static async Task<byte[]?> NormaliseAsync(byte[] bytes)
    {
        try
        {
            using var input = new InMemoryRandomAccessStream();
            _ = await input.WriteAsync(bytes.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            if (decoder.PixelWidth == 0 || decoder.PixelHeight == 0)
            {
                return null;
            }

            var side = Math.Min(decoder.PixelWidth, decoder.PixelHeight);
            foreach (var size in new uint[] { 256, 192, 128, 96, 64 })
            {
                var target = Math.Min(size, side);
                var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    new BitmapTransform
                    {
                        Bounds = new BitmapBounds
                        {
                            X = (decoder.PixelWidth - side) / 2,
                            Y = (decoder.PixelHeight - side) / 2,
                            Width = side,
                            Height = side,
                        },
                        ScaledWidth = target,
                        ScaledHeight = target,
                        InterpolationMode = BitmapInterpolationMode.Fant,
                    },
                    ExifOrientationMode.IgnoreExifOrientation,
                    ColorManagementMode.DoNotColorManage);
                using var output = new InMemoryRandomAccessStream();
                var encoder = await BitmapEncoder.CreateAsync(
                    BitmapEncoder.PngEncoderId, output);
                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                    target, target, 96, 96, pixels.DetachPixelData());
                await encoder.FlushAsync();
                using var reader = new DataReader(output.GetInputStreamAt(0));
                _ = await reader.LoadAsync((uint)output.Size);
                var png = new byte[output.Size];
                reader.ReadBytes(png);
                if (TileIconStore.IsAcceptablePng(png))
                {
                    return png;
                }
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException
                                       or NotSupportedException or InvalidOperationException
                                       or COMException)
        {
            // Not a picture Windows will decode, or one it will not
            // crop or encode: no icon, said plainly by the caller,
            // never a crash over a decoration.
            return null;
        }
    }
}
