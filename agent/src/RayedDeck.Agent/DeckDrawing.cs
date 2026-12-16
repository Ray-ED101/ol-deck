using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace RayedDeck.Agent;

/// <summary>A stroke: its brush and its width, the retained shapes'
/// answer to a WPF pen.</summary>
internal readonly record struct DeckPen(Brush Brush, double Thickness);

/// <summary>
/// Immediate-mode drawing over a retained WinUI canvas: every call
/// becomes one shape, picture or text block in the canvas, in call
/// order, and <see cref="Clear"/> throws the whole picture away for
/// the next redraw. This is the one surface the layout canvas, the
/// tile preview and the tile element editor draw through, so the
/// three can never disagree about what a shape, a clip or a fitted
/// line of words is.
///
/// WinUI has no drawing context, so the clip and transform stacks
/// live here and are settled onto each shape as it is made. The only
/// transform anything asks for is a scale about a point — an element
/// sized about its top-left corner, words and all — and scales
/// compose into one scale-and-translate, which each shape carries as
/// its own render transform: uneven axes distort the glyphs and the
/// stroke exactly as the WPF transform did, which is the user's
/// choice. Clips are kept in canvas coordinates, intersected as
/// they nest, and handed to each shape back through the transform in
/// force, in the shape's own coordinates. A WinUI clip is a plain
/// rectangle and nothing else, so a tile's rounded corners clip
/// square here: an element dragged far enough to reach a corner can
/// paint into the few pixels between the card's curve and its
/// bounds, where WPF cut it on the curve. Said plainly rather than
/// faked with a container whose corner clipping is unproven.
///
/// Nothing drawn here answers the pointer: the canvas that owns the
/// drawing owns the mouse, in the same units as the geometry.
/// </summary>
internal sealed class DeckDrawing(Canvas canvas)
{
    /// <summary>One scale-and-translate. Every scale anything pushes
    /// composes into this, so a shape needs one matrix however deep
    /// the stack is.</summary>
    private readonly record struct Affine(double Sx, double Sy, double Tx, double Ty)
    {
        public static Affine Identity => new(1, 1, 0, 0);

        public bool IsIdentity => Sx == 1 && Sy == 1 && Tx == 0 && Ty == 0;

        public Point Apply(Point point) => new(Sx * point.X + Tx, Sy * point.Y + Ty);

        public Rect Apply(Rect rect)
        {
            var first = Apply(new Point(rect.X, rect.Y));
            var second = Apply(new Point(rect.Right, rect.Bottom));
            return new Rect(
                Math.Min(first.X, second.X), Math.Min(first.Y, second.Y),
                Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
        }

        /// <summary>This transform with one more scale about a point
        /// under it, as a pushed WPF transform sat under the ones
        /// already in force.</summary>
        public Affine Then(double sx, double sy, double cx, double cy) => new(
            Sx * sx, Sy * sy,
            Sx * (cx * (1 - sx)) + Tx,
            Sy * (cy * (1 - sy)) + Ty);

        /// <summary>A canvas rectangle back in the coordinates this
        /// transform is applied to, or null when a zero scale has
        /// collapsed them and nothing could show anyway.</summary>
        public Rect? Unapply(Rect rect) =>
            Sx == 0 || Sy == 0
                ? null
                : new Affine(1 / Sx, 1 / Sy, -Tx / Sx, -Ty / Sy).Apply(rect);
    }

    private readonly List<(Affine Transform, Rect? Clip)> _stack = [];
    private Affine _transform = Affine.Identity;

    /// <summary>The clip in force, in canvas coordinates, or null
    /// for no clip at all.</summary>
    private Rect? _clip;

    /// <summary>The whole picture thrown away, stacks and all, for
    /// the next redraw.</summary>
    public void Clear()
    {
        canvas.Children.Clear();
        _stack.Clear();
        _transform = Affine.Identity;
        _clip = null;
    }

    /// <summary>Nothing drawn until the matching <see cref="Pop"/>
    /// leaves this rectangle, in the coordinates in force now.</summary>
    public void PushClip(Rect rect)
    {
        _stack.Add((_transform, _clip));
        var pushed = _transform.Apply(rect);
        _clip = _clip is { } held ? Intersect(held, pushed) : pushed;
    }

    /// <summary>Everything drawn until the matching
    /// <see cref="Pop"/> scaled about the point, words and strokes
    /// included.</summary>
    public void PushScale(double sx, double sy, double cx, double cy)
    {
        _stack.Add((_transform, _clip));
        _transform = _transform.Then(sx, sy, cx, cy);
    }

    public void Pop()
    {
        if (_stack.Count == 0)
        {
            return;
        }

        (_transform, _clip) = _stack[^1];
        _stack.RemoveAt(_stack.Count - 1);
    }

    public void DrawRoundedRectangle(
        Brush? fill, DeckPen? pen, Rect rect, double radiusX, double radiusY)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        var shape = new Rectangle
        {
            Width = rect.Width,
            Height = rect.Height,
            RadiusX = Math.Max(0, radiusX),
            RadiusY = Math.Max(0, radiusY),
        };
        Paint(shape, fill, pen);
        Place(shape, rect.X, rect.Y);
    }

    public void DrawRectangle(Brush? fill, DeckPen? pen, Rect rect) =>
        DrawRoundedRectangle(fill, pen, rect, 0, 0);

    public void DrawEllipse(
        Brush? fill, DeckPen? pen, Point centre, double radiusX, double radiusY)
    {
        if (radiusX <= 0 || radiusY <= 0)
        {
            return;
        }

        var shape = new Ellipse { Width = radiusX * 2, Height = radiusY * 2 };
        Paint(shape, fill, pen);
        Place(shape, centre.X - radiusX, centre.Y - radiusY);
    }

    /// <summary>Many dots as one retained shape, not one element
    /// each: the canvas workspace is a few hundred dots, and a few
    /// hundred Ellipse elements in the visual tree is layout and
    /// composition work for a backdrop.</summary>
    public void DrawDots(Brush fill, IReadOnlyList<Point> centres, double radius)
    {
        if (centres.Count == 0 || radius <= 0)
        {
            return;
        }

        var group = new GeometryGroup();
        foreach (var centre in centres)
        {
            group.Children.Add(new EllipseGeometry
            {
                Center = centre,
                RadiusX = radius,
                RadiusY = radius,
            });
        }

        var shape = new Microsoft.UI.Xaml.Shapes.Path { Data = group };
        Paint(shape, fill, null);
        Place(shape, 0, 0);
    }

    public void DrawLine(DeckPen pen, Point from, Point to)
    {
        var shape = new Line { X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y };
        Paint(shape, null, pen);
        // A line's points are its own coordinates, so the shape
        // itself sits at the origin and the transform carries them.
        Place(shape, 0, 0);
    }

    /// <summary>A closed shape through its points: a graph's fill, a
    /// media button's triangle.</summary>
    public void DrawPolygon(Brush? fill, DeckPen? pen, IReadOnlyList<Point> points)
    {
        if (points.Count < 3)
        {
            return;
        }

        var shape = new Polygon();
        foreach (var point in points)
        {
            shape.Points.Add(point);
        }

        Paint(shape, fill, pen);
        Place(shape, 0, 0);
    }

    /// <summary>A picture whole in its rectangle, stretched to it:
    /// the phone's own tile while a drag or a new render is in
    /// flight, an icon in its chip.</summary>
    public void DrawImage(ImageSource image, Rect rect)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return;
        }

        Place(new Image
        {
            Source = image,
            Stretch = Stretch.Fill,
            Width = rect.Width,
            Height = rect.Height,
        }, rect.X, rect.Y);
    }

    /// <summary>An element somebody else built, positioned and sized
    /// to its rectangle under the clip and transform in force.</summary>
    public void Add(UIElement element, Rect rect)
    {
        if (element is FrameworkElement sized)
        {
            sized.Width = Math.Max(0, rect.Width);
            sized.Height = Math.Max(0, rect.Height);
        }

        Place(element, rect.X, rect.Y);
    }

    /// <summary>
    /// Words bounded to their box, and the height they really took.
    /// One line is ellipsized to the box's width by measuring it —
    /// a text block's own trimming is not trusted with the job,
    /// because whether it trims at all turns on wrapping and line
    /// limits, and a line nobody trimmed spills over the next card.
    /// Wrapped words wrap to the width and are capped at the whole
    /// lines the height holds, ellipsized at the last of them.
    ///
    /// The caller fits a single line's font to its element before
    /// asking (the v0.7.1 lesson: a font taller than its box drew no
    /// line at all in WPF), and nothing here sets a height a line
    /// could vanish into: a single line keeps its natural height
    /// whatever the box said, and wrapped words keep at least one
    /// line, with the clip in force the only thing that cuts them.
    /// </summary>
    public double DrawText(
        string text, Rect rect, double size, bool bold, Brush brush,
        TextAlignment alignment = TextAlignment.Left, bool singleLine = true,
        bool centreVertically = false)
    {
        var maxWidth = Math.Max(1, rect.Width);
        var maxHeight = Math.Max(1, rect.Height);
        var words = new TextBlock
        {
            FontFamily = DeckUi.Family,
            FontSize = Math.Max(1, size),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = brush,
            TextAlignment = alignment,
            Padding = new Thickness(0),
        };
        DeckUi.Tabular(words);
        double height;
        if (singleLine)
        {
            words.TextWrapping = TextWrapping.NoWrap;
            words.Text = Ellipsized(words, OneLine(text), maxWidth);
            words.Width = maxWidth;
            words.Measure(new Size(maxWidth, double.PositiveInfinity));
            height = Measured(words, size);
        }
        else
        {
            var line = LineHeight(words, size);
            words.TextWrapping = TextWrapping.Wrap;
            words.TextTrimming = TextTrimming.CharacterEllipsis;
            words.MaxLines = Math.Max(1, (int)Math.Floor((maxHeight + 0.5) / line));
            words.Text = text;
            words.Width = maxWidth;
            words.Measure(new Size(maxWidth, double.PositiveInfinity));
            height = Measured(words, size);
        }

        Place(words, rect.X,
            centreVertically ? rect.Y + Math.Max(0, (rect.Height - height) / 2) : rect.Y);
        return height;
    }

    /// <summary>One line of a string that carried more: the first,
    /// with the rest said as an ellipsis rather than a second line
    /// nobody asked for.</summary>
    private static string OneLine(string text)
    {
        var cut = text.IndexOfAny(['\r', '\n']);
        return cut < 0
            ? text
            : text[cut..].Trim().Length == 0 ? text[..cut] : text[..cut].TrimEnd() + "…";
    }

    /// <summary>The words whole when they fit their width, and the
    /// longest measured beginning of them with an ellipsis when
    /// they do not — measured in the block that will draw them, so
    /// the font in force is the font that decides.</summary>
    private static string Ellipsized(TextBlock words, string text, double maxWidth)
    {
        double Width(string candidate)
        {
            words.Text = candidate;
            words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return words.DesiredSize.Width;
        }

        if (text.Length == 0 || Width(text) <= maxWidth)
        {
            return text;
        }

        // The longest beginning that fits beside the ellipsis,
        // found by halves: a title is measured a handful of times,
        // not once a letter, on every redraw of a drag.
        var (fits, tooLong) = (0, text.Length);
        while (tooLong - fits > 1)
        {
            var middle = (fits + tooLong) / 2;
            if (Width(Beginning(text, middle) + "…") <= maxWidth)
            {
                fits = middle;
            }
            else
            {
                tooLong = middle;
            }
        }

        return Beginning(text, fits) + "…";
    }

    /// <summary>A beginning of the words, never half a character:
    /// a cut through a surrogate pair steps back over it.</summary>
    private static string Beginning(string text, int length)
    {
        var cut = Math.Clamp(length, 0, text.Length);
        if (cut > 0 && cut < text.Length && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd();
    }

    /// <summary>One line's height in the block's own font, measured
    /// rather than guessed from the size.</summary>
    private static double LineHeight(TextBlock words, double size)
    {
        words.TextWrapping = TextWrapping.NoWrap;
        words.Text = "Ag";
        words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Measured(words, size);
    }

    /// <summary>The measured height, or the font's own rough line
    /// where a block outside the tree measured nothing — a caller
    /// stepping down a note by zero would stack every line on the
    /// first.</summary>
    private static double Measured(TextBlock words, double size) =>
        words.DesiredSize.Height > 0 ? words.DesiredSize.Height : Math.Max(1, size) * 1.35;

    private static void Paint(Shape shape, Brush? fill, DeckPen? pen)
    {
        shape.Fill = fill;
        shape.Stroke = pen?.Brush;
        shape.StrokeThickness = pen?.Thickness ?? 0;
    }

    /// <summary>One shape into the canvas at its own origin, under
    /// the transform and clip in force. The transform is written
    /// about the shape's origin — the canvas places it, then the
    /// matrix scales and carries it the rest of the way — and the
    /// clip comes back through that transform into the shape's own
    /// coordinates, which is where WinUI clips, before the render
    /// transform is applied.</summary>
    private void Place(UIElement element, double x, double y)
    {
        if (_clip is { } clip)
        {
            if (clip.Width <= 0 || clip.Height <= 0
                || _transform.Unapply(clip) is not { } own)
            {
                return;
            }

            element.Clip = new RectangleGeometry
            {
                Rect = new Rect(own.X - x, own.Y - y, own.Width, own.Height),
            };
        }

        if (!_transform.IsIdentity)
        {
            element.RenderTransform = new MatrixTransform
            {
                Matrix = new Matrix
                {
                    M11 = _transform.Sx,
                    M22 = _transform.Sy,
                    OffsetX = _transform.Sx * x + _transform.Tx - x,
                    OffsetY = _transform.Sy * y + _transform.Ty - y,
                },
            };
        }

        element.IsHitTestVisible = false;
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        canvas.Children.Add(element);
    }

    private static Rect Intersect(Rect first, Rect second)
    {
        var x = Math.Max(first.X, second.X);
        var y = Math.Max(first.Y, second.Y);
        return new Rect(x, y,
            Math.Max(0, Math.Min(first.Right, second.Right) - x),
            Math.Max(0, Math.Min(first.Bottom, second.Bottom) - y));
    }
}
