using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RayedDeck.Core;
using Windows.Foundation;
using Windows.UI;

namespace RayedDeck.Agent;

/// <summary>
/// One tile, drawn as itself: the shared renderer behind the layout
/// canvas and the tile element editor, so the two can never disagree
/// about what a tile is. Every kind draws the shapes it really has —
/// history graph, usage or VRAM bar, vertical faders with master,
/// list rows, artwork and progress, buttons — in the tile's own theme
/// colours, with its icons and the user's own words, and with each
/// contract element moved by its stored offset.
///
/// Static, at the user's word: the content is Core's
/// <see cref="StaticTilePreview"/> sample, the same on every open, so
/// every element the phone will show is visible and editable here
/// whether or not the PC is busy, a GPU counter answers, or a track
/// is playing, and this renderer asks the sampler for nothing at
/// all. Since v0.7.4 it is the labelled approximation only, for a
/// tile whose phone-rendered picture has not landed — offline, an
/// older phone, a first open: a WinUI replica from the same model, not
/// a pixel-identical Android render, because fonts, exact spacing
/// and the phone's own adaptive cuts are the phone's.
///
/// Text is fitted to its element before it is drawn. v0.7.1 set
/// a WPF FormattedText MaxTextHeight to the element's height at a font
/// size whose line was taller than that height, and WPF then drew no
/// line at all: on the real PC the clock's time, the CPU and GPU
/// numbers, the network rate, the bottom row's titles and every
/// process row were simply absent, while Memory's taller value
/// element survived — which is why the preview looked like missing
/// data even where the data was there. The fitted sizes are kept
/// exactly, and <see cref="DeckDrawing.DrawText"/> sets no height a
/// line could vanish into either.
/// </summary>
internal static class TilePreview
{
    /// <summary>An icon for a tile: a logo id, or null for the PC app's
    /// own logo. The window owns decoding, caching and theming.</summary>
    public delegate ImageSource? IconResolver(PanelTile tile, string? logoId);

    public static IReadOnlyDictionary<string, Rect> Draw(
        DeckDrawing drawing,
        Rect bounds,
        PanelTile tile,
        PanelSettings settings,
        IconResolver? icons,
        Brush? borderOverride = null,
        string? highlight = null)
    {
        var deckAccent = LayoutCanvas.Colour(
            PanelConfigRules.EffectiveAccent(settings), DeckUi.BlueBrush.Color);
        var accent = LayoutCanvas.Colour(tile.Config.ThemeAccent, deckAccent);
        var (card, border) = settings.Theme switch
        {
            "SOFT_DARK" => (Frozen(0x1D, 0x1D, 0x24), DeckUi.BorderBrush),
            "OLED_MINIMAL" => (DeckUi.BrushFor(Colors.Black), DeckUi.BorderBrush),
            _ => (DeckUi.InkBrush, DeckUi.BorderBrush),
        };
        if (tile.Config.ThemeBackground is not null)
        {
            card = DeckUi.BrushFor(LayoutCanvas.Colour(tile.Config.ThemeBackground, Colors.Black));
        }

        var text = tile.Config.ThemeText is null
            ? DeckUi.TextBrush
            : DeckUi.BrushFor(LayoutCanvas.Colour(tile.Config.ThemeText, Colors.White));
        var muted = tile.Config.ThemeText is null
            ? DeckUi.MutedBrush
            : DeckUi.BrushFor(Color.FromArgb(180, text.Color.R, text.Color.G, text.Color.B));
        var radius = settings.CardCorners switch { "SHARP" => 8.0, "ROUND" => 22.0, _ => 16.0 };
        // No default tile border (the phone's clean look); only the
        // editor's selection ring is drawn over a tile.
        _ = border;
        drawing.DrawRoundedRectangle(card,
            borderOverride is null ? null : new DeckPen(borderOverride, 2.5),
            bounds, radius, radius);

        var context = new Context(
            drawing, bounds, tile, settings, StaticTilePreview.For(tile, settings), icons,
            DeckUi.BrushFor(accent), accent, text, muted);
        var placed = Placed(bounds, tile, settings);
        // A WinUI clip is a plain rectangle, so the card's curve
        // does not cut an element dragged into its corner; see
        // DeckDrawing.
        drawing.PushClip(bounds);
        foreach (var entry in placed)
        {
            if (entry.Unscaled.Width > 4 && entry.Unscaled.Height > 4)
            {
                // The element itself scaled about its top-left corner,
                // words and all, as the phone's graphicsLayer does it:
                // uneven axes distort, which is the user's choice.
                drawing.PushScale(
                    entry.FactorX, entry.FactorY,
                    entry.Unscaled.X, entry.Unscaled.Y);
                DrawElement(context, entry.Id, entry.Unscaled);
                drawing.Pop();
            }

            if (entry.Id == highlight)
            {
                drawing.DrawRoundedRectangle(
                    DeckUi.BrushFor(Color.FromArgb(36, accent.R, accent.G, accent.B)),
                    new DeckPen(DeckUi.BrushFor(accent), 1.5), entry.Scaled, 8, 8);
            }
        }

        if (tile.Kind == TileKind.CpuHistory)
        {
            // The one CPU design's detail line. Core's stored element
            // contract for this saved kind has no "detail" id yet, so
            // it is drawn where the CPU card draws it but is not
            // offered as an editable hotspot the store would drop;
            // adding that id is a shared-contract change for the
            // coordinator, with the phone.
            var pad = Math.Min(16, Math.Max(8, bounds.Width * 0.06));
            Words(context, context.Sample.Detail,
                new Rect(bounds.X + pad, bounds.Y + bounds.Height * 0.85,
                    Math.Max(6, bounds.Width - pad * 2), bounds.Height * 0.12),
                12.5 * context.Scale, bold: false, context.Muted);
        }

        drawing.Pop();
        return placed.ToDictionary(entry => entry.Id, entry => entry.Scaled);
    }

    private sealed record Context(
        DeckDrawing Drawing, Rect Bounds, PanelTile Tile, PanelSettings Settings,
        StaticTileSample Sample, IconResolver? Icons,
        SolidColorBrush AccentBrush, Color Accent, SolidColorBrush Text, SolidColorBrush Muted)
    {
        public double Scale => PreviewScale(Bounds, Settings);
    }

    private static double BaseScale(Rect bounds) =>
        Math.Clamp(bounds.Height / 170.0, 0.55, 2.4);

    private static double PreviewScale(Rect bounds, PanelSettings? settings) =>
        BaseScale(bounds)
            * (settings?.TextSize switch { "SMALL" => 0.9, "LARGE" => 1.1, _ => 1.0 });

    /// <summary>Each contract element's scaled rectangle: its default
    /// place in the tile, moved by the stored permille offset and
    /// sized about its top-left corner — to its absolute grid cells
    /// where it carries them, so the same size is the same box in any
    /// tile, and by its legacy permille scale otherwise — as the
    /// phone sizes it. One
    /// geometry for the tile editor's hit-testing and its resize
    /// handle; the drawing scales the element itself under a transform
    /// rather than refitting its words to this rectangle, so a resized
    /// element is a bigger element, not a re-laid-out one.</summary>
    public static IReadOnlyDictionary<string, Rect> Elements(
        Rect bounds, PanelTile tile, PanelSettings? settings = null) =>
        Placed(bounds, tile, settings).ToDictionary(entry => entry.Id, entry => entry.Scaled);

    private sealed record PlacedElement(
        string Id, Rect Unscaled, Rect Scaled, double FactorX, double FactorY);

    private static List<PlacedElement> Placed(
        Rect bounds, PanelTile tile, PanelSettings? settings) =>
        DefaultElements(bounds, tile, settings).Select(pair =>
        {
            var transform = PanelLayoutRules.OffsetOf(tile, pair.Key);
            var unscaled = new Rect(
                pair.Value.X + transform.X / 1000.0 * bounds.Width,
                pair.Value.Y + transform.Y / 1000.0 * bounds.Height,
                pair.Value.Width, pair.Value.Height);
            // Absolute cells are of the page grid, so this tile's own
            // cells turn them into a share of the drawn tile; the
            // element is then scaled from its natural size to exactly
            // that box, glyphs and all, as the phone does it.
            var width = transform.WidthCellsCenti is { } widthCenti && tile.Rect.Width > 0
                ? bounds.Width * (widthCenti / 100.0) / tile.Rect.Width
                : unscaled.Width * transform.ScaleX / 1000.0;
            var height = transform.HeightCellsCenti is { } heightCenti && tile.Rect.Height > 0
                ? bounds.Height * (heightCenti / 100.0) / tile.Rect.Height
                : unscaled.Height * transform.ScaleY / 1000.0;
            // The CPU/GPU header is clamped at draw time, as on
            // the phone: a stored move saved against the old
            // stacked default cannot put the name, temperature or
            // percent behind the card's clip, and the stored entry
            // itself is never rewritten. Every other element keeps
            // the editors' own drag bounds.
            if (tile.Kind is TileKind.Cpu or TileKind.CpuHistory or TileKind.Gpu
                && pair.Key is "title" or "temperature" or "value")
            {
                var (x, y) = HardwareHeaderRules.ClampedOrigin(
                    unscaled.X - bounds.X, unscaled.Y - bounds.Y,
                    width, height, bounds.Width, bounds.Height);
                unscaled = new Rect(
                    bounds.X + x, bounds.Y + y, unscaled.Width, unscaled.Height);
            }

            return new PlacedElement(pair.Key, unscaled,
                new Rect(unscaled.X, unscaled.Y, width, height),
                unscaled.Width > 0 ? width / unscaled.Width : 1,
                unscaled.Height > 0 ? height / unscaled.Height : 1);
        }).ToList();

    private static bool Vertical(PanelTile tile) =>
        PanelLayoutRules.EffectiveSliderOrientation(tile) == SliderOrientation.Vertical;

    private static Dictionary<string, Rect> DefaultElements(
        Rect b, PanelTile tile, PanelSettings? settings)
    {
        var p = Math.Min(16, Math.Max(8, b.Width * 0.06));
        var w = Math.Max(10, b.Width - p * 2);
        Rect R(double x, double y, double width, double height) =>
            new(b.X + x, b.Y + y, Math.Max(6, width), Math.Max(6, height));
        var title = R(p, p * 0.7, w, b.Height * 0.13);
        var detail = R(p, b.Height * 0.85, w, b.Height * 0.12);
        var elements = new Dictionary<string, Rect>();
        void Add(string id, Rect rect) => elements[id] = rect;
        // CPU and GPU share the phone's one inline header (Core
        // HardwareHeaderRules): the name ellipsised in what is
        // left, temperature and percent in fixed right-aligned
        // slots in exactly the same places at the same tile size,
        // tabular numerals in DeckDrawing. Stored moves are
        // applied over these defaults in Placed and held inside
        // the tile there, as the phone holds them. Returns the
        // row's bottom, so the graph takes the room the old
        // stacked figures used to sit in.
        double HardwareHeader()
        {
            var slots = HardwareHeaderRules.Geometry(
                b.Width, p, BaseScale(b), PreviewScale(b, settings));
            var top = p * 0.7;
            var row = 28 * PreviewScale(b, settings);
            Add("title", new Rect(
                b.X + slots.TitleLeft, b.Y + top, slots.TitleWidth, row));
            Add("temperature", new Rect(
                b.X + slots.TemperatureLeft, b.Y + top,
                slots.TemperatureWidth, row));
            Add("value", new Rect(
                b.X + slots.ValueLeft, b.Y + top, slots.ValueWidth, row));
            return top + row;
        }
        switch (tile.Kind)
        {
            case TileKind.Clock:
                Add("title", title);
                Add("value", R(p, b.Height * 0.20, w, b.Height * 0.34));
                Add("date", R(p, b.Height * 0.58, w, b.Height * 0.13));
                Add("detail", R(p, b.Height * 0.73, w, b.Height * 0.11));
                Add("ci", R(p, b.Height * 0.86, w, b.Height * 0.11));
                break;
            case TileKind.Cpu or TileKind.CpuHistory:
                // One CPU card, whichever saved kind it is: Home's and
                // System's differed only because they were drawn
                // twice. Same elements in the same places, sized by
                // the tile alone, so a wide one is the wide graph and
                // a small one the compact card. The history kind's
                // detail line is drawn in Draw (its stored contract
                // has no such id yet).
                var cpuGraph = HardwareHeader() + 4;
                Add("graph", R(p, cpuGraph, w, b.Height * 0.83 - cpuGraph));
                if (tile.Kind == TileKind.Cpu)
                {
                    Add("detail", detail);
                }

                break;
            case TileKind.Memory or TileKind.SystemMemory:
                Add("title", title);
                Add("value", R(p, b.Height * 0.16, w, b.Height * 0.36));
                Add("bar", R(p, b.Height * 0.58, w, b.Height * 0.13));
                Add("detail", R(p, b.Height * 0.75, w, b.Height * 0.11));
                Add("extra", R(p, b.Height * 0.87, w, b.Height * 0.11));
                break;
            case TileKind.Network:
                Add("title", R(p, p * 0.7, w * 0.68, b.Height * 0.13));
                Add("ping", R(p + w * 0.70, p * 0.7, w * 0.30, b.Height * 0.13));
                Add("graph", R(p, b.Height * 0.17, w, b.Height * 0.37));
                Add("down", R(p, b.Height * 0.57, w, b.Height * 0.15));
                Add("up", R(p, b.Height * 0.73, w, b.Height * 0.12));
                Add("detail", R(p, b.Height * 0.87, w, b.Height * 0.11));
                break;
            case TileKind.SystemNetwork:
                Add("title", R(p, p * 0.7, w * 0.68, b.Height * 0.13));
                Add("ping", R(p + w * 0.70, p * 0.7, w * 0.30, b.Height * 0.13));
                Add("value", R(p, b.Height * 0.15, w, b.Height * 0.23));
                Add("graph", R(p, b.Height * 0.42, w, b.Height * 0.37));
                Add("detail", detail);
                break;
            case TileKind.Media:
                {
                    Add("title", R(p, p * 0.7, w * 0.72, b.Height * 0.13));
                    Add("switch", R(p + w * 0.74, p * 0.5, w * 0.26, b.Height * 0.14));
                    var art = Math.Min(b.Height * 0.48, w * 0.34);
                    Add("artwork", R(p, b.Height * 0.19, art, art));
                    var x = p + art + 10;
                    var rest = Math.Max(20, b.Width - x - p);
                    Add("track", R(x, b.Height * 0.20, rest, b.Height * 0.16));
                    Add("artist", R(x, b.Height * 0.38, rest, b.Height * 0.12));
                    Add("subtitle", R(x, b.Height * 0.52, rest, b.Height * 0.12));
                    Add("progress", R(p, b.Height * 0.71, w, b.Height * 0.12));
                    var step = Math.Min(w * 0.16, b.Height * 0.30);
                    var first = b.Width / 2 - step * 1.5;
                    Add("previous", R(first, b.Height * 0.85, step, b.Height * 0.14));
                    Add("play", R(first + step, b.Height * 0.84, step, b.Height * 0.15));
                    Add("next", R(first + step * 2, b.Height * 0.85, step, b.Height * 0.14));
                    break;
                }
            case TileKind.Shortcuts:
                Add("title", R(p, p * 0.7, w, b.Height * 0.11));
                Add("subtitle", R(p, b.Height * 0.13, w, b.Height * 0.09));
                for (var i = 0; i < 4; i++)
                {
                    Add($"button{i + 1}", R(
                        p + i % 2 * (w / 2) + 3,
                        b.Height * 0.24 + i / 2 * (b.Height * 0.37) + 3,
                        w / 2 - 6, b.Height * 0.37 - 6));
                }

                break;
            case TileKind.Volume when Vertical(tile):
                // The slider standing up at the right, every other
                // element beside it and none cut off.
                Add("title", R(p, p * 0.7, w * 0.78, b.Height * 0.13));
                Add("value", R(p, b.Height * 0.15, w * 0.78, b.Height * 0.22));
                Add("mute", R(p, b.Height * 0.40, w * 0.50, b.Height * 0.13));
                Add("detail", R(p, b.Height * 0.56, w * 0.78, b.Height * 0.10));
                Add("output", R(p, b.Height * 0.68, w * 0.78, b.Height * 0.13));
                Add("input", R(p, b.Height * 0.84, w * 0.78, b.Height * 0.13));
                Add("slider", R(p + w * 0.82, b.Height * 0.10, w * 0.18, b.Height * 0.84));
                break;
            case TileKind.Volume:
                Add("title", title);
                Add("value", R(p, b.Height * 0.14, w * 0.66, b.Height * 0.23));
                Add("mute", R(p + w * 0.70, b.Height * 0.17, w * 0.30, b.Height * 0.15));
                Add("slider", R(p, b.Height * 0.41, w, b.Height * 0.14));
                Add("detail", R(p, b.Height * 0.57, w, b.Height * 0.10));
                Add("output", R(p, b.Height * 0.69, w, b.Height * 0.13));
                Add("input", R(p, b.Height * 0.84, w, b.Height * 0.13));
                break;
            case TileKind.Brightness when Vertical(tile):
                Add("title", R(p, p * 0.7, w * 0.78, b.Height * 0.13));
                Add("value", R(p, b.Height * 0.16, w * 0.78, b.Height * 0.26));
                Add("detail", R(p, b.Height * 0.48, w * 0.78, b.Height * 0.11));
                Add("selector", R(p, b.Height * 0.66, w * 0.78, b.Height * 0.16));
                Add("slider", R(p + w * 0.82, b.Height * 0.10, w * 0.18, b.Height * 0.84));
                break;
            case TileKind.Brightness:
                Add("title", title);
                Add("value", R(p, b.Height * 0.15, w, b.Height * 0.26));
                Add("slider", R(p, b.Height * 0.46, w, b.Height * 0.15));
                Add("detail", R(p, b.Height * 0.64, w, b.Height * 0.11));
                Add("selector", R(p, b.Height * 0.79, w, b.Height * 0.15));
                break;
            case TileKind.Storage:
                {
                    Add("title", R(p, p * 0.7, w, b.Height * 0.11));
                    Add("subtitle", R(p, b.Height * 0.13, w, b.Height * 0.09));
                    // No subtitle set, no sample one, and the drives
                    // take the room it would have had.
                    var top = tile.Config.SubtitleOverride is null ? 0.16 : 0.24;
                    var step = tile.Config.SubtitleOverride is null ? 0.18 : 0.16;
                    for (var i = 0; i < 4; i++)
                    {
                        Add($"row{i + 1}",
                            R(p, b.Height * (top + i * step), w, b.Height * (step - 0.015)));
                    }

                    Add("more", R(p, b.Height * 0.90, w, b.Height * 0.09));
                    break;
                }
            case TileKind.Processes:
                Add("title", R(p, p * 0.7, w * 0.56, b.Height * 0.12));
                Add("sort", R(p + w * 0.58, p * 0.5, w * 0.42, b.Height * 0.13));
                Add("subtitle", R(p, b.Height * 0.14, w, b.Height * 0.09));
                var rowsTop = tile.Config.SubtitleOverride is null ? 0.17 : 0.25;
                for (var i = 0; i < 6; i++)
                {
                    Add($"row{i + 1}",
                        R(p, b.Height * (rowsTop + i * 0.13), w, b.Height * 0.12));
                }

                break;
            case TileKind.Gpu:
                var gpuGraph = HardwareHeader() + 4;
                Add("graph", R(p, gpuGraph, w, b.Height * 0.72 - gpuGraph));
                Add("bar", R(p, b.Height * 0.75, w * 0.78, b.Height * 0.10));
                Add("barValue", R(p + w * 0.80, b.Height * 0.75, w * 0.20, b.Height * 0.10));
                Add("detail", R(p, b.Height * 0.88, w, b.Height * 0.10));
                break;
            case TileKind.AppVolume when !Vertical(tile):
                {
                    // The same master and slots laid across, one named
                    // row each, paging still its own strip.
                    Add("title", R(p, p * 0.7, w, b.Height * 0.11));
                    Add("master", R(p, b.Height * 0.14, w, b.Height * 0.066));
                    for (var i = 0; i < 9; i++)
                    {
                        Add($"channel{i + 1}",
                            R(p, b.Height * (0.212 + i * 0.072), w, b.Height * 0.066));
                    }

                    Add("paging", R(p, b.Height * 0.88, w, b.Height * 0.10));
                    break;
                }
            case TileKind.BrightnessMixer:
                {
                    Add("title", R(p, p * 0.7, w, b.Height * 0.11));
                    if (Vertical(tile))
                    {
                        // Every display slot standing up, as the app
                        // mixer's channels do.
                        var slot = w / 8;
                        for (var i = 0; i < 8; i++)
                        {
                            Add($"display{i + 1}", R(
                                p + slot * i + 2, b.Height * 0.15,
                                slot - 4, b.Height * 0.60));
                        }
                    }
                    else
                    {
                        for (var i = 0; i < 8; i++)
                        {
                            Add($"display{i + 1}",
                                R(p, b.Height * (0.14 + i * 0.077), w, b.Height * 0.071));
                        }
                    }

                    Add("paging", R(p, b.Height * 0.78, w, b.Height * 0.10));
                    Add("detail", R(p, b.Height * 0.90, w, b.Height * 0.09));
                    break;
                }
            case TileKind.AppVolume:
                {
                    Add("title", R(p, p * 0.7, w, b.Height * 0.11));
                    // The master and every channel slot: the phone pages
                    // four apps at a time, but a slot nobody can see in the
                    // approximation is a slot nobody could arrange there.
                    var slot = w / 10;
                    Add("master", R(p + 2, b.Height * 0.15, slot - 4, b.Height * 0.69));
                    for (var i = 0; i < 9; i++)
                    {
                        Add($"channel{i + 1}", R(
                            p + slot * (i + 1) + 2, b.Height * 0.15,
                            slot - 4, b.Height * 0.69));
                    }

                    Add("paging", R(p, b.Height * 0.87, w, b.Height * 0.10));
                    break;
                }
            case TileKind.Action or TileKind.PcApp or TileKind.Command
                or TileKind.TaskbarApp or TileKind.WindowsControl:
                Add("icon", R(b.Width * 0.5 - b.Height * 0.19, b.Height * 0.10,
                    b.Height * 0.38, b.Height * 0.38));
                Add("title", R(p, b.Height * 0.55, w, b.Height * 0.20));
                Add("subtitle", R(p, b.Height * 0.76, w, b.Height * 0.16));
                break;
            case TileKind.Note:
                Add("title", title);
                Add("body", R(p, b.Height * 0.17, w, b.Height * 0.79));
                break;
            default: // Stat
                elements = StatElements(b, tile, p, w, title, detail);
                break;
        }

        // Only the elements this tile really shows (a stat's graph or
        // bar only in that style), whatever the shapes above said.
        var known = StaticTilePreview.ElementsFor(tile);
        return elements.Where(pair => known.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    private static Dictionary<string, Rect> StatElements(
        Rect b, PanelTile tile, double p, double w, Rect title, Rect detail)
    {
        var elements = new Dictionary<string, Rect>
        {
            ["title"] = title,
            ["value"] = new(b.X + p, b.Y + b.Height * 0.18, w, b.Height * 0.30),
            ["detail"] = detail,
        };
        // Graph or bar only in that style, as the contract says.
        if (tile.Config.Style == StatStyle.Graph)
        {
            elements["graph"] = new(b.X + p, b.Y + b.Height * 0.52, w, b.Height * 0.28);
        }
        else if (tile.Config.Style == StatStyle.Meter)
        {
            elements["bar"] = new(b.X + p, b.Y + b.Height * 0.62, w, b.Height * 0.12);
        }

        return elements;
    }

    private static void DrawElement(Context c, string id, Rect rect)
    {
        var tile = c.Tile;
        var button = tile.Kind is TileKind.Action or TileKind.PcApp or TileKind.Command
            or TileKind.TaskbarApp or TileKind.WindowsControl;
        // The shared CPU/GPU card header, not a hardware stat: a
        // stat keeps its name over its big value, as on the phone.
        var header = tile.Kind is TileKind.Cpu or TileKind.CpuHistory or TileKind.Gpu;
        string Text(string key) => c.Sample.Texts.GetValueOrDefault(key) ?? string.Empty;
        switch (id)
        {
            case "title":
                {
                    // The phone's card label is uppercase; a launch
                    // tile's own name is not. A hardware name is the
                    // user's or the labelled sample, set smaller than
                    // the value it stands over and ellipsized to its
                    // box, so a long processor name never crowds the
                    // temperature or the percent.
                    var hardware = StaticTilePreview.HardwareOf(tile) is not null;
                    Words(c, button
                            ? PanelLayoutRules.Title(tile)
                            : (hardware
                                ? StaticTilePreview.HardwareTitle(tile)
                                : PanelLayoutRules.Title(tile)).ToUpperInvariant(), rect,
                        (button ? 16 : header ? 10.5 : hardware ? 11.5 : 13) * c.Scale,
                        bold: true,
                        button ? c.Text : c.Muted,
                        button ? TextAlignment.Center : TextAlignment.Left,
                        centreVertically: header);
                    break;
                }
            case "subtitle":
                Words(c, button ? PanelLayoutRules.Subtitle(tile) : Text("subtitle"),
                    rect, 13 * c.Scale, bold: false, c.Muted,
                    button ? TextAlignment.Center : TextAlignment.Left);
                break;
            case "value":
                Words(c, c.Sample.Value, rect,
                    (header ? 20
                        : tile.Kind == TileKind.Clock ? 40
                        : tile.Kind is TileKind.Memory or TileKind.SystemMemory ? 36
                        : 30) * c.Scale, bold: true, c.Text,
                    header ? TextAlignment.Right : TextAlignment.Left,
                    centreVertically: header);
                break;
            case "detail":
                Words(c, c.Sample.Detail, rect, 12.5 * c.Scale, bold: false, c.Muted);
                break;
            case "date":
                Words(c, Text(id), rect, 15 * c.Scale, bold: false, c.Text);
                break;
            case "ci" or "extra" or "more":
                Words(c, Text(id), rect, 12.5 * c.Scale, bold: false, c.Muted);
                break;
            case "temperature" or "ping" or "barValue":
                Words(c, Text(id), rect, 13 * c.Scale, bold: true,
                    id == "temperature" ? c.Muted : c.AccentBrush,
                    TextAlignment.Right,
                    centreVertically: id == "temperature");
                break;
            case "down":
                Words(c, Text(id), rect, 19 * c.Scale, bold: true, c.Text);
                break;
            case "up":
                Words(c, Text(id), rect, 13 * c.Scale, bold: false, c.Muted);
                break;
            case "track":
                Words(c, Text(id), rect, 16 * c.Scale, bold: true, c.Text);
                break;
            case "artist":
                Words(c, Text(id), rect, 13 * c.Scale, bold: false, c.Muted);
                break;
            case "switch" or "mute" or "selector" or "output" or "input" or "paging":
                Chip(c, rect, Text(id), centred: id is "switch" or "mute" or "paging");
                break;
            case "graph":
                Graph(c, rect);
                break;
            case "bar":
                // The GPU's percent is its own element now, so no bar
                // carries a label inside itself.
                Bar(c, rect, c.Sample.BarFraction, null);
                break;
            case "slider":
                {
                    var knob = Math.Max(5, 9 * c.Scale);
                    if (Vertical(tile))
                    {
                        var x = rect.X + rect.Width / 2;
                        var track = new Rect(x - 3, rect.Y, 6, rect.Height);
                        c.Drawing.DrawRoundedRectangle(
                            DeckUi.BrushFor(Color.FromArgb(40, 255, 255, 255)),
                            null, track, 3, 3);
                        var filled = rect.Height
                            * Math.Clamp(c.Sample.VolumeFraction, 0, 1);
                        c.Drawing.DrawRoundedRectangle(c.AccentBrush, null,
                            new Rect(track.X, rect.Bottom - filled, 6,
                                Math.Max(4, filled)), 3, 3);
                        c.Drawing.DrawEllipse(c.Text, null,
                            new Point(x, rect.Bottom - filled), knob, knob);
                    }
                    else
                    {
                        Bar(c, rect, c.Sample.VolumeFraction, null);
                        c.Drawing.DrawEllipse(c.Text, null, new Point(
                            rect.X + rect.Width * c.Sample.VolumeFraction,
                            rect.Y + rect.Height / 2), knob, knob);
                    }

                    break;
                }
            case "icon":
                Icon(c, rect, tile.Config.LogoId, PanelLayoutRules.Title(tile));
                break;
            case "artwork":
                c.Drawing.DrawRoundedRectangle(
                    DeckUi.BrushFor(Color.FromArgb(70, c.Accent.R, c.Accent.G, c.Accent.B)),
                    null, rect, 12, 12);
                Words(c, "♪", rect, 30 * c.Scale, bold: true, c.AccentBrush,
                    TextAlignment.Center);
                break;
            case "progress":
                Bar(c, new Rect(rect.X, rect.Y, rect.Width, rect.Height * 0.45),
                    c.Sample.ProgressFraction, null);
                Words(c, "1:24", new Rect(rect.X, rect.Y + rect.Height * 0.52,
                        rect.Width / 2, rect.Height * 0.48),
                    11.5 * c.Scale, bold: false, c.Muted);
                Words(c, "3:20", new Rect(rect.X + rect.Width / 2,
                        rect.Y + rect.Height * 0.52, rect.Width / 2, rect.Height * 0.48),
                    11.5 * c.Scale, bold: false, c.Muted, TextAlignment.Right);
                break;
            case "previous" or "play" or "next":
                MediaButton(c, rect, id);
                break;
            case "sort":
                SortChips(c, rect);
                break;
            case "body":
                Note(c, rect);
                break;
            case "master":
                Fader(c, rect, c.Sample.Faders[0], master: true);
                break;
            default:
                if (id.StartsWith("button", StringComparison.Ordinal)
                    && int.TryParse(id[6..], out var buttonIndex))
                {
                    ShortcutButton(c, rect, buttonIndex - 1);
                }
                else if (id.StartsWith("row", StringComparison.Ordinal)
                    && int.TryParse(id[3..], out var rowIndex)
                    && rowIndex - 1 < c.Sample.Rows.Count)
                {
                    Row(c, rect, c.Sample.Rows[rowIndex - 1]);
                }
                else if (id.StartsWith("channel", StringComparison.Ordinal)
                    && int.TryParse(id[7..], out var channel)
                    && channel < c.Sample.Faders.Count)
                {
                    Fader(c, rect, c.Sample.Faders[channel], master: false);
                }
                else if (id.StartsWith("display", StringComparison.Ordinal)
                    && int.TryParse(id[7..], out var display)
                    && display - 1 < c.Sample.Faders.Count)
                {
                    Fader(c, rect, c.Sample.Faders[display - 1], master: false);
                }

                break;
        }
    }

    /// <summary>A small control chip: a device choice, a mute, a page
    /// strip — a shape with its words, as the phone draws one.</summary>
    private static void Chip(Context c, Rect rect, string text, bool centred)
    {
        c.Drawing.DrawRoundedRectangle(
            DeckUi.BrushFor(Color.FromArgb(30, 255, 255, 255)), null, rect,
            Math.Min(12, rect.Height / 2), Math.Min(12, rect.Height / 2));
        Words(c, text,
            new Rect(rect.X + 8, rect.Y, Math.Max(8, rect.Width - 16), rect.Height),
            12 * c.Scale, bold: false, c.Text,
            centred ? TextAlignment.Center : TextAlignment.Left, centreVertically: true);
    }

    private static void ShortcutButton(Context c, Rect cell, int i)
    {
        c.Drawing.DrawRoundedRectangle(
            DeckUi.BrushFor(Color.FromArgb(26, 255, 255, 255)), null, cell, 12, 12);
        var logo = i < c.Tile.Config.ShortcutLogoIds.Count
            ? c.Tile.Config.ShortcutLogoIds[i]
            : string.Empty;
        var words = PanelLayoutRules.ShortcutLabel(c.Tile, i);
        if (words.Length == 0)
        {
            words = StaticTilePreview.ShortcutFallbacks[i];
        }

        Icon(c, new Rect(cell.X + 6, cell.Y + 5, cell.Width - 12, cell.Height * 0.52),
            logo.Length == 0 ? "none" : logo, words);
        Words(c, words,
            new Rect(cell.X + 4, cell.Y + cell.Height * 0.62,
                cell.Width - 8, cell.Height * 0.34),
            12 * c.Scale, bold: false, c.Text, TextAlignment.Center);
    }

    private static void SortChips(Context c, Rect rect)
    {
        var chips = StaticTilePreview.ProcessChips;
        var chipWidth = rect.Width / chips.Count;
        for (var i = 0; i < chips.Count; i++)
        {
            var chip = new Rect(rect.X + i * chipWidth + 2, rect.Y,
                Math.Max(8, chipWidth - 4), rect.Height);
            c.Drawing.DrawRoundedRectangle(
                i == 0
                    ? DeckUi.BrushFor(Color.FromArgb(64, c.Accent.R, c.Accent.G, c.Accent.B))
                    : DeckUi.BrushFor(Color.FromArgb(24, 255, 255, 255)),
                null, chip, Math.Min(8, chip.Height / 2), Math.Min(8, chip.Height / 2));
            Words(c, chips[i], chip, 11 * c.Scale, bold: true,
                i == 0 ? c.AccentBrush : c.Muted, TextAlignment.Center,
                centreVertically: true);
        }
    }

    /// <summary>One list slot. The inside of a row — its name, its
    /// numbers and a drive's bar — stays one element, said plainly in
    /// the contract rather than claimed apart.</summary>
    private static void Row(Context c, Rect rect, StaticPreviewRow row)
    {
        if (c.Tile.Kind == TileKind.Storage)
        {
            // Name left, figure right in its own column, and the
            // bar clear below both: the screenshot's bars crossed
            // the drive words because the two shared one line's room.
            Words(c, row.Label,
                new Rect(rect.X, rect.Y, rect.Width * 0.46, rect.Height * 0.50),
                12.5 * c.Scale, bold: false, c.Text);
            Words(c, row.Value,
                new Rect(rect.X + rect.Width * 0.48, rect.Y,
                    rect.Width * 0.52, rect.Height * 0.50),
                12 * c.Scale, bold: false, c.Muted, TextAlignment.Right);
            Bar(c, new Rect(rect.X, rect.Y + rect.Height * 0.62, rect.Width,
                    rect.Height * 0.30),
                row.Fraction, null);
            return;
        }

        Words(c, row.Label,
            new Rect(rect.X, rect.Y, rect.Width * 0.68, rect.Height),
            12.5 * c.Scale, bold: false, c.Text, centreVertically: true);
        Words(c, row.Value,
            new Rect(rect.X + rect.Width * 0.70, rect.Y, rect.Width * 0.30, rect.Height),
            12.5 * c.Scale, bold: false, c.Muted, TextAlignment.Right,
            centreVertically: true);
    }

    /// <summary>Previous, play or next on its own, drawn as shapes
    /// rather than glyphs a font may not carry.</summary>
    private static void MediaButton(Context c, Rect rect, string id)
    {
        var size = Math.Min(rect.Height, rect.Width);
        var x = rect.X + rect.Width / 2;
        var y = rect.Y + rect.Height / 2;
        void Triangle(double centre, bool forward, Brush brush)
        {
            var w = size * 0.42;
            var h = size * 0.34;
            c.Drawing.DrawPolygon(brush, null,
            [
                new Point(forward ? centre - w / 2 : centre + w / 2, y - h),
                new Point(forward ? centre + w / 2 : centre - w / 2, y),
                new Point(forward ? centre - w / 2 : centre + w / 2, y + h),
            ]);
        }

        if (id == "play")
        {
            c.Drawing.DrawEllipse(c.AccentBrush, null, new Point(x, y), size * 0.5, size * 0.5);
            Triangle(x + size * 0.04, forward: true, DeckUi.BrushFor(Colors.White));
        }
        else
        {
            Triangle(x, forward: id == "next", c.Text);
        }
    }

    // -- shapes ------------------------------------------------------------

    private static SolidColorBrush Frozen(byte r, byte g, byte b) =>
        new(Color.FromArgb(255, r, g, b));

    private static void Graph(Context c, Rect rect)
    {
        var (series, max, stress) = (c.Sample.Series, c.Sample.SeriesMax, c.Sample.Stress);
        var grid = new DeckPen(DeckUi.BrushFor(Color.FromArgb(26, 255, 255, 255)), 1);
        foreach (var share in new[] { 0.25, 0.5, 0.75, 1.0 })
        {
            var y = rect.Bottom - rect.Height * share;
            c.Drawing.DrawLine(grid, new Point(rect.X, y), new Point(rect.Right, y));
        }

        if (series.Count < 2 || max <= 0)
        {
            return;
        }

        var points = series.Select((value, i) => new Point(
            rect.X + rect.Width * i / (series.Count - 1),
            rect.Bottom - rect.Height * Math.Clamp(value / max, 0, 1))).ToList();
        c.Drawing.DrawPolygon(
            DeckUi.BrushFor(Color.FromArgb(44, c.Accent.R, c.Accent.G, c.Accent.B)), null,
            [new Point(rect.X, rect.Bottom), .. points, new Point(rect.Right, rect.Bottom)]);
        for (var i = 1; i < points.Count; i++)
        {
            var value = series[i];
            var colour = stress && value >= 90
                ? LayoutCanvas.Colour(c.Settings.CriticalColour, DeckUi.RedBrush.Color)
                : stress && value >= 75
                    ? LayoutCanvas.Colour(c.Settings.WarningColour, DeckUi.AmberBrush.Color)
                    : c.Accent;
            c.Drawing.DrawLine(new DeckPen(DeckUi.BrushFor(colour), 2), points[i - 1], points[i]);
        }
    }

    private static void Bar(Context c, Rect rect, double? fraction, string? label)
    {
        // A labelled bar is the phone's VRAM row: the bar, then its
        // percent at the right, on one line at any tile size.
        var trackWidth = label is null ? rect.Width : rect.Width * 0.80;
        var trackHeight = Math.Min(rect.Height, Math.Max(5, 9 * c.Scale));
        var track = new Rect(rect.X, rect.Y + (rect.Height - trackHeight) / 2,
            trackWidth, trackHeight);
        c.Drawing.DrawRoundedRectangle(
            DeckUi.BrushFor(Color.FromArgb(40, 255, 255, 255)), null, track,
            track.Height / 2, track.Height / 2);
        if (fraction is { } value && value > 0)
        {
            var colour = value >= 0.90
                ? LayoutCanvas.Colour(c.Settings.CriticalColour, DeckUi.RedBrush.Color)
                : value >= 0.75
                    ? LayoutCanvas.Colour(c.Settings.WarningColour, DeckUi.AmberBrush.Color)
                    : c.Accent;
            var filled = new Rect(track.X, track.Y,
                Math.Max(track.Height, track.Width * Math.Clamp(value, 0, 1)), track.Height);
            c.Drawing.DrawRoundedRectangle(DeckUi.BrushFor(colour), null, filled,
                track.Height / 2, track.Height / 2);
        }

        if (label is not null)
        {
            Words(c, label,
                new Rect(track.Right + 4, rect.Y, rect.Right - track.Right - 4, rect.Height),
                12.5 * c.Scale, bold: true, c.Text, TextAlignment.Right,
                centreVertically: true);
        }
    }

    private static void Icon(Context c, Rect rect, string? logoId, string label)
    {
        var image = c.Icons?.Invoke(c.Tile, logoId);
        if (image is not null)
        {
            var side = Math.Min(rect.Width, rect.Height);
            c.Drawing.DrawImage(image, new Rect(
                rect.X + (rect.Width - side) / 2, rect.Y + (rect.Height - side) / 2, side, side));
            return;
        }

        // No external picture: the drawn-icon chip, initialled. The
        // phone draws its own line icon here.
        var side2 = Math.Min(rect.Width, rect.Height);
        var chip = new Rect(rect.X + (rect.Width - side2) / 2,
            rect.Y + (rect.Height - side2) / 2, side2, side2);
        c.Drawing.DrawRoundedRectangle(
            DeckUi.BrushFor(Color.FromArgb(52, c.Accent.R, c.Accent.G, c.Accent.B)),
            null, chip, side2 * 0.28, side2 * 0.28);
        Words(c, label.Length > 0 ? label[..1].ToUpperInvariant() : "?",
            chip, side2 * 0.44, bold: true, c.AccentBrush, TextAlignment.Center,
            centreVertically: true);
    }

    private static void Fader(Context c, Rect rect, StaticPreviewFader fader, bool master)
    {
        // A display the sample marks down is unavailable, never muted.
        var label = fader.Muted
            ? c.Tile.Kind == TileKind.BrightnessMixer
                ? $"{fader.Label} · unavailable"
                : $"{fader.Label} · muted"
            : fader.Label;
        if (!Vertical(c.Tile))
        {
            Words(c, label, new Rect(rect.X, rect.Y, rect.Width * 0.30, rect.Height),
                11 * c.Scale, bold: master, master ? c.AccentBrush : c.Muted,
                centreVertically: true);
            var rowTrack = new Rect(rect.X + rect.Width * 0.32,
                rect.Y + rect.Height / 2 - 3, rect.Width * 0.68, 6);
            c.Drawing.DrawRoundedRectangle(
                DeckUi.BrushFor(Color.FromArgb(40, 255, 255, 255)), null, rowTrack, 3, 3);
            var filledWidth = rowTrack.Width * Math.Clamp(fader.Fraction, 0, 1);
            c.Drawing.DrawRoundedRectangle(
                fader.Muted ? c.Muted : c.AccentBrush, null,
                new Rect(rowTrack.X, rowTrack.Y, Math.Max(4, filledWidth), 6), 3, 3);
            var rowKnob = Math.Max(5, 8 * c.Scale);
            c.Drawing.DrawEllipse(master ? c.AccentBrush : c.Text, null,
                new Point(rowTrack.X + filledWidth, rect.Y + rect.Height / 2),
                rowKnob, rowKnob);
            return;
        }

        var trackHeight = rect.Height * 0.78;
        var x = rect.X + rect.Width / 2;
        var track = new Rect(x - 3, rect.Y, 6, trackHeight);
        c.Drawing.DrawRoundedRectangle(
            DeckUi.BrushFor(Color.FromArgb(40, 255, 255, 255)), null, track, 3, 3);
        var filled = trackHeight * Math.Clamp(fader.Fraction, 0, 1);
        c.Drawing.DrawRoundedRectangle(
            fader.Muted ? c.Muted : c.AccentBrush, null,
            new Rect(track.X, rect.Y + trackHeight - filled, 6, Math.Max(4, filled)), 3, 3);
        var knob = Math.Max(5, 8 * c.Scale);
        c.Drawing.DrawEllipse(master ? c.AccentBrush : c.Text, null,
            new Point(x, rect.Y + trackHeight - filled), knob, knob);
        Words(c, label, new Rect(rect.X - 6, rect.Y + trackHeight + 4,
                rect.Width + 12, rect.Height * 0.20),
            10.5 * c.Scale, bold: master, master ? c.AccentBrush : c.Muted,
            TextAlignment.Center);
    }

    private static void Note(Context c, Rect rect)
    {
        if (c.Tile.Config.SubtitleOverride is { } subtitle)
        {
            Words(c, subtitle, rect, 13 * c.Scale, bold: false, c.Muted, wrap: true);
            return;
        }

        var y = rect.Y;
        var lineHeight = Math.Min(17 * c.Scale, Math.Max(9, rect.Height / 4));
        c.Drawing.PushClip(rect);
        foreach (var line in NoteText.Parse(c.Sample.Body))
        {
            if (y > rect.Bottom - lineHeight * 0.7)
            {
                break;
            }

            var indent = line.IsBullet ? Math.Min(16, rect.Width / 4) : 0;
            if (line.IsBullet)
            {
                Words(c, "•", new Rect(rect.X, y, indent, lineHeight),
                    13 * c.Scale, bold: false, c.Muted);
            }

            if (line.Text.Length > 0)
            {
                var height = c.Drawing.DrawText(
                    line.Text,
                    new Rect(rect.X + indent, y, rect.Width - indent, rect.Bottom - y),
                    Math.Min(13 * c.Scale, lineHeight * 0.76), bold: false, c.Muted,
                    singleLine: false);
                y += Math.Max(lineHeight, height);
            }
            else
            {
                y += lineHeight;
            }
        }

        c.Drawing.Pop();
    }

    private static void Words(
        Context c, string text, Rect rect, double size, bool bold, Brush brush,
        TextAlignment alignment = TextAlignment.Left, bool wrap = false,
        bool centreVertically = false)
    {
        if (string.IsNullOrEmpty(text) || rect.Width < 6 || rect.Height < 6)
        {
            return;
        }

        // Fitted before drawing: a single line's font may never be
        // taller than its element, because a WPF FormattedText whose
        // MaxTextHeight was under one line drew nothing at all — the
        // v0.7.1 preview's missing time, numbers and rows. 0.76 of
        // the height leaves the font's own line spacing room, and
        // DeckDrawing measures and ellipsizes the line to its width
        // without ever setting a height it could vanish into.
        var fitted = wrap ? size : Math.Min(size, rect.Height * 0.76);
        c.Drawing.DrawText(text, rect, fitted, bold, brush, alignment,
            singleLine: !wrap, centreVertically: centreVertically);
    }

    /// <summary>Decoded bytes as a picture, duotone-themed when
    /// asked. Theming works on a BGRA copy through Core's one
    /// treatment, so the canvas and the tile editor show the same
    /// icon the phone does.
    ///
    /// The pixels are read and written through System.Drawing, the
    /// one decoder already in the agent for the PC apps' own icons:
    /// WinUI's own decoder is asynchronous and this is asked in the
    /// middle of a redraw, and a second decode route for one tint
    /// would be a second set of failures. Format32bppArgb is the
    /// same straight-alpha BGRA in memory the WPF copy was, the
    /// themed copy goes back out as a PNG and in through the same
    /// <see cref="DeckUi.ImageFromBytes"/> as every other picture,
    /// and anything that will not decode, lock or encode is the
    /// unthemed picture rather than no icon.</summary>
    public static ImageSource? Image(byte[]? bytes, bool themed, string accentHex)
    {
        if (DeckUi.ImageFromBytes(bytes) is not { } source)
        {
            return null;
        }

        if (!themed || bytes is null || PanelConfigRules.Rgb(accentHex) is not { } accent)
        {
            return source;
        }

        try
        {
            using var input = new MemoryStream(bytes);
            using var decoded = new System.Drawing.Bitmap(input);
            var (width, height) = (decoded.Width, decoded.Height);
            if (width <= 0 || height <= 0)
            {
                return source;
            }

            var pixels = new byte[width * 4 * height];
            CopyRows(decoded, System.Drawing.Imaging.ImageLockMode.ReadOnly,
                (row, at) => Marshal.Copy(at, pixels, row * width * 4, width * 4));
            IconTheming.DuotoneBgra(pixels, accent);
            using var tinted = new System.Drawing.Bitmap(
                width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            CopyRows(tinted, System.Drawing.Imaging.ImageLockMode.WriteOnly,
                (row, at) => Marshal.Copy(pixels, row * width * 4, at, width * 4));
            using var output = new MemoryStream();
            tinted.Save(output, System.Drawing.Imaging.ImageFormat.Png);
            return DeckUi.ImageFromBytes(output.ToArray()) ?? source;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                       or NotSupportedException or IOException
                                       or ExternalException)
        {
            return source;
        }
    }

    /// <summary>One locked bitmap, row by row in straight-alpha
    /// BGRA: GDI+ pads a row to its stride and may hand the rows
    /// back bottom-up under a negative one, so no row is assumed to
    /// sit beside the last.</summary>
    private static void CopyRows(
        System.Drawing.Bitmap bitmap, System.Drawing.Imaging.ImageLockMode mode,
        Action<int, IntPtr> row)
    {
        var data = bitmap.LockBits(
            new System.Drawing.Rectangle(0, 0, bitmap.Width, bitmap.Height),
            mode, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < bitmap.Height; y++)
            {
                row(y, data.Scan0 + y * data.Stride);
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
