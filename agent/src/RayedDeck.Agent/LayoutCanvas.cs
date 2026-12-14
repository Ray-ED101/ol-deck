using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The phone, drawn: one landscape page at the panel's own 48 by 24 grid,
/// in the deck's theme, accent, corners and stress colours. It is a shape
/// and words preview, never live values — a CPU card says "Processor"
/// where the phone will show a number this window has not measured for it,
/// and the small colour strip on usage cards is the three chosen colours,
/// not a reading.
///
/// The mouse speaks the phone editor's language because it calls the same
/// engine: drag into empty cells to move, onto another card to trade
/// places with each card keeping its own size (the one band reflow
/// included), a red ghost and the reason when a swap cannot fit, and the
/// corner handle to resize, clamped at neighbours, limits and the grid.
/// Nothing here decides geometry itself; Core does, and this shows it.
///
/// WPF, custom-drawn in <see cref="OnRender"/>: everything is measured in
/// device-independent units from the size the column really has, so the
/// phone scales to the window at any display scaling with square cells
/// and its aspect kept, and hit-testing is in the same units as the
/// drawing. The v0.5 WinForms canvas measured in DPI-scaled pixels by
/// hand; here the framework owns that arithmetic.
/// </summary>
internal sealed class LayoutCanvas : FrameworkElement
{
    private const double PhonePadding = 18;
    private const double PhoneHeader = 50;
    private const double OuterMargin = 14;

    private static readonly SolidColorBrush BezelBrush = Frozen(0x1B, 0x1B, 0x22);
    private static readonly SolidColorBrush BezelRimBrush = Frozen(0x3D, 0x3D, 0x4A);
    private static readonly SolidColorBrush ScreenRimBrush = Frozen(0x2A, 0x2A, 0x34);

    private PageLayout _page = new([]);
    private string? _selectedId;
    private string? _dragId;
    private bool _resizing;
    private bool _moved;
    private double _grabColumn;
    private double _grabRow;
    private GridRect? _proposed;
    private MoveResult? _preview;
    private PageLayout? _resizePreview;
    private bool _keyboardFocus;

    public LayoutCanvas()
    {
        Focusable = true;
        // The focus ring is drawn in OnRender, around the whole preview,
        // rather than WPF's dotted rectangle.
        FocusVisualStyle = null;
        AutomationProperties.SetName(this, "Phone layout preview");
        AutomationProperties.SetHelpText(this,
            "Drag a card to move or trade places; drag its corner dot to resize.");
    }

    public PageLayout Page
    {
        get => _page;
        set
        {
            _page = value;
            InvalidateVisual();
        }
    }

    public string? SelectedId
    {
        get => _selectedId;
        set
        {
            _selectedId = value;
            InvalidateVisual();
        }
    }

    public PanelSettings Settings { get; set; } = new();

    public string DeckName { get; set; } = string.Empty;

    public string PageName { get; set; } = string.Empty;

    /// <summary>A PC app tile's real logo, when the program has one. The
    /// window owns the images; a phone-picked logo is never asked for,
    /// because it never leaves the phone.</summary>
    public Func<PanelTile, ImageSource?>? IconFor { get; set; }

    public event EventHandler<string?>? SelectionChanged;

    /// <summary>A finished drag or resize, as the whole new page.</summary>
    public event EventHandler<PageLayout>? LayoutCommitted;

    public event EventHandler<string?>? HintChanged;

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // The phone's shape: square cells, a header line, a bezel. Sized from
    // the element every time, so the window decides how big a cell is and
    // nothing is pinned to one monitor or one scaling.
    private (Rect Phone, Rect Grid) Geometry()
    {
        var availableWidth = Math.Max(120, ActualWidth - OuterMargin * 2);
        var availableHeight = Math.Max(100, ActualHeight - OuterMargin * 2);
        var cell = Math.Min(
            (availableWidth - PhonePadding * 2) / PanelLayoutRules.Columns,
            (availableHeight - PhonePadding * 2 - PhoneHeader) / PanelLayoutRules.Rows);
        cell = Math.Max(2, cell);
        var grid = new Size(cell * PanelLayoutRules.Columns, cell * PanelLayoutRules.Rows);
        var phone = new Size(
            grid.Width + PhonePadding * 2, grid.Height + PhonePadding * 2 + PhoneHeader);
        var origin = new Point(
            (ActualWidth - phone.Width) / 2, (ActualHeight - phone.Height) / 2);
        return (
            new Rect(origin, phone),
            new Rect(origin.X + PhonePadding, origin.Y + PhonePadding + PhoneHeader,
                grid.Width, grid.Height));
    }

    private static Rect Cells(Rect grid, GridRect rect)
    {
        var cellWidth = grid.Width / PanelLayoutRules.Columns;
        var cellHeight = grid.Height / PanelLayoutRules.Rows;
        return new Rect(
            grid.X + rect.Column * cellWidth,
            grid.Y + rect.Row * cellHeight,
            rect.Width * cellWidth,
            rect.Height * cellHeight);
    }

    private Point CellAt(Point point)
    {
        var (_, grid) = Geometry();
        return new Point(
            (point.X - grid.X) / (grid.Width / PanelLayoutRules.Columns),
            (point.Y - grid.Y) / (grid.Height / PanelLayoutRules.Rows));
    }

    // The whole column answers the mouse, not only the cards drawn in it,
    // so a click beside the phone still deselects.
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        new Rect(0, 0, ActualWidth, ActualHeight).Contains(hitTestParameters.HitPoint)
            ? new PointHitTestResult(this, hitTestParameters.HitPoint)
            : null;

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        // The ring is for the keyboard; a mouse click that focuses the
        // preview should not frame the whole column in blue.
        _keyboardFocus = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _keyboardFocus = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var point = e.GetPosition(this);
        var (_, grid) = Geometry();
        // The selected card's corner first: it sits inside the card, and a
        // resize asked for there is not a drag.
        if (_selectedId is { } selected && _page.Tile(selected) is { } current
            && HandleBounds(Inset(Cells(grid, current.Rect), 3)).Contains(point))
        {
            _dragId = selected;
            _resizing = true;
            _moved = false;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        var tile = _page.Tiles.LastOrDefault(t => Cells(grid, t.Rect).Contains(point));
        if (tile is null)
        {
            _selectedId = null;
            SelectionChanged?.Invoke(this, null);
            InvalidateVisual();
            return;
        }

        if (_selectedId != tile.Id)
        {
            _selectedId = tile.Id;
            SelectionChanged?.Invoke(this, tile.Id);
        }

        var cell = CellAt(point);
        _dragId = tile.Id;
        _resizing = false;
        _moved = false;
        _grabColumn = cell.X - tile.Rect.Column;
        _grabRow = cell.Y - tile.Rect.Row;
        CaptureMouse();
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var point = e.GetPosition(this);
        if (_dragId is null || _page.Tile(_dragId) is not { } tile)
        {
            Cursor = IdleCursor(point);
            return;
        }

        var cell = CellAt(point);
        if (_resizing)
        {
            Cursor = Cursors.SizeNWSE;
            var width = (int)Math.Round(cell.X - tile.Rect.Column);
            var height = (int)Math.Round(cell.Y - tile.Rect.Row);
            _resizePreview = PanelLayoutEngine.ResizeTile(_page, tile.Id, width, height);
            _moved = _resizePreview.Tile(tile.Id)!.Rect != tile.Rect;
            HintChanged?.Invoke(this, _moved
                ? "Resizing — clamped at neighbours, this card's limits and the grid."
                : null);
            InvalidateVisual();
            return;
        }

        // Clamped to the grid so a drag to the edge asks for the edge,
        // rather than for cells that do not exist.
        var column = Math.Clamp(
            (int)Math.Round(cell.X - _grabColumn), 0, PanelLayoutRules.Columns - tile.Rect.Width);
        var row = Math.Clamp(
            (int)Math.Round(cell.Y - _grabRow), 0, PanelLayoutRules.Rows - tile.Rect.Height);
        var proposed = tile.Rect with { Column = column, Row = row };
        if (proposed == _proposed)
        {
            return;
        }

        _proposed = proposed;
        _moved = proposed != tile.Rect;
        _preview = _moved ? PanelLayoutEngine.MoveTile(_page, tile.Id, proposed) : null;
        Cursor = _moved ? Cursors.SizeAll : Cursors.Arrow;
        HintChanged?.Invoke(this, _preview switch
        {
            null => null,
            { Kind: MoveKind.Invalid } =>
                "That cannot fit — cards keep their own size, and nothing is pushed or shrunk.",
            { Kind: MoveKind.Swapped, Reflowed: true } =>
                "Trade places — the cards between shift in the same row or column.",
            { Kind: MoveKind.Swapped } => "Trade places, each card at its own size.",
            _ => "Move here.",
        });
        InvalidateVisual();
    }

    private Cursor IdleCursor(Point point)
    {
        var (_, grid) = Geometry();
        if (_selectedId is { } selected && _page.Tile(selected) is { } current
            && HandleBounds(Inset(Cells(grid, current.Rect), 3)).Contains(point))
        {
            return Cursors.SizeNWSE;
        }

        return _page.Tiles.Any(t => Cells(grid, t.Rect).Contains(point))
            ? Cursors.SizeAll
            : Cursors.Arrow;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragId is null)
        {
            return;
        }

        var committed = _moved
            ? _resizing ? _resizePreview : _preview?.Layout
            : null;
        EndDrag();
        if (committed is not null)
        {
            LayoutCommitted?.Invoke(this, committed);
        }

        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        // Capture taken away mid-drag (another window, a system gesture):
        // the preview goes with it rather than sticking on screen. A
        // normal release clears the drag first, so this sees nothing.
        if (_dragId is not null)
        {
            EndDrag();
            InvalidateVisual();
        }
    }

    private void EndDrag()
    {
        _dragId = null;
        _resizing = false;
        _moved = false;
        _proposed = null;
        _preview = null;
        _resizePreview = null;
        Cursor = Cursors.Arrow;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        HintChanged?.Invoke(this, null);
    }

    private static Rect HandleBounds(Rect card) =>
        new(card.Right - 28, card.Bottom - 28, 28, 28);

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        drawing.DrawRectangle(WpfUi.BackgroundBrush, null,
            new Rect(0, 0, ActualWidth, ActualHeight));
        if (ActualWidth < 40 || ActualHeight < 40)
        {
            return;
        }

        var (phone, grid) = Geometry();
        var accent = Colour(PanelConfigRules.EffectiveAccent(Settings), WpfUi.BlueBrush.Color);
        var accentBrush = WpfUi.BrushFor(accent);
        var (screen, card, border) = Settings.Theme switch
        {
            "SOFT_DARK" => (Frozen(0x10, 0x10, 0x14), Frozen(0x1D, 0x1D, 0x24),
                Frozen(0x2C, 0x2C, 0x36)),
            "OLED_MINIMAL" => (Brushes.Black, Brushes.Black, Frozen(0x22, 0x22, 0x28)),
            _ => (Brushes.Black, WpfUi.InkBrush, WpfUi.BorderBrush),
        };

        // A bezel with a little depth: an outer rim, the screen, and
        // the hairline between them.
        drawing.DrawRoundedRectangle(BezelBrush, new Pen(BezelRimBrush, 1),
            Inflate(phone, 5), 34, 34);
        drawing.DrawRoundedRectangle(screen, new Pen(ScreenRimBrush, 1), phone, 30, 30);
        DrawHeader(drawing, phone, grid, accentBrush);

        // A valid preview is the page as it would be, shapes traded and
        // all; a refusal keeps the page and ghosts the ask in red.
        var shown = _resizePreview ?? _preview?.Layout ?? _page;
        foreach (var tile in shown.Tiles)
        {
            DrawTile(drawing, grid, tile, accent, accentBrush, card, border);
        }

        if (_preview is { Kind: MoveKind.Invalid } && _proposed is { } refused)
        {
            var ghost = Inset(Cells(grid, refused), 3);
            var fill = WpfUi.BrushFor(Color.FromArgb(70, 0xFF, 0x45, 0x3A));
            drawing.DrawRoundedRectangle(fill, new Pen(WpfUi.RedBrush, 2),
                ghost, Radius(), Radius());
        }
        else if ((_preview is not null || _resizePreview is not null) && _dragId is not null)
        {
            // The accent ghost: the card being carried or resized, and
            // the one it would trade places with.
            foreach (var id in new[] { _dragId, _preview?.OtherId })
            {
                if (id is not null && shown.Tile(id) is { } tile)
                {
                    drawing.DrawRoundedRectangle(null, new Pen(accentBrush, 2),
                        Inset(Cells(grid, tile.Rect), 3), Radius(), Radius());
                }
            }
        }

        if (_keyboardFocus && IsKeyboardFocused)
        {
            drawing.DrawRoundedRectangle(null, new Pen(WpfUi.BlueBrush, 1.5),
                new Rect(2, 2, Math.Max(0, ActualWidth - 4), Math.Max(0, ActualHeight - 4)),
                12, 12);
        }
    }

    private void DrawHeader(DrawingContext drawing, Rect phone, Rect grid, Brush accent)
    {
        var name = string.IsNullOrWhiteSpace(DeckName) ? "deck" : $"{DeckName.Trim()}. deck";
        var top = phone.Y + 12;
        var height = PhoneHeader - 6;
        drawing.DrawEllipse(accent, null, new Point(grid.X + 6, top + height / 2), 6, 6);
        var title = Format(name, 19, bold: true, WpfUi.TextBrush,
            Math.Max(20, grid.Width * 0.62), height, singleLine: true);
        drawing.DrawText(title, new Point(grid.X + 22, top + (height - title.Height) / 2));
        var page = Format(PageName, 14, bold: false, WpfUi.MutedBrush,
            Math.Max(20, grid.Width * 0.34), height, singleLine: true,
            alignment: TextAlignment.Right);
        drawing.DrawText(page, new Point(
            grid.Right - Math.Max(20, grid.Width * 0.34), top + (height - page.Height) / 2));
    }

    private void DrawTile(
        DrawingContext drawing, Rect grid, PanelTile tile, Color accent, Brush accentBrush,
        Brush card, Brush border)
    {
        var bounds = Inset(Cells(grid, tile.Rect), 3);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var selected = tile.Id == _selectedId;
        drawing.DrawRoundedRectangle(card,
            new Pen(selected ? accentBrush : border, selected ? 2.5 : 1),
            bounds, Radius(), Radius());

        // The preview's words scale with the phone, within bounds, on top
        // of the deck's own text-size choice: a squeezed window gets a
        // smaller phone, not the same words clipped out of it.
        var cell = grid.Width / PanelLayoutRules.Columns;
        var fit = Math.Clamp(cell / 12.0, 0.8, 1.15);
        var scale = fit * (Settings.TextSize switch { "SMALL" => 0.9, "LARGE" => 1.1, _ => 1.0 });
        var titleSize = Math.Max(12, 16 * scale);
        var smallSize = Math.Max(11, 14 * scale);
        var text = Inset(bounds, 12);
        var image = tile.Config.LogoId is null ? IconFor?.Invoke(tile) : null;
        if (image is not null)
        {
            var size = Math.Min(52, Math.Min(text.Height / 2, text.Width));
            if (size > 8)
            {
                drawing.DrawImage(image, new Rect(text.X, text.Y, size, size));
                text = new Rect(text.X, text.Y + size + 6, text.Width,
                    Math.Max(0, text.Height - size - 6));
            }
        }
        else if (tile.Config.LogoId is not null)
        {
            // The picture is the phone's and stays there; the tile keeps it.
            var chip = new Rect(text.X, text.Y, Math.Min(104, text.Width), 28);
            if (chip.Width > 30)
            {
                drawing.DrawRoundedRectangle(null, new Pen(accentBrush, 1), chip, 10, 10);
                var words = Format("Phone logo", smallSize, bold: false, accentBrush,
                    chip.Width, chip.Height, singleLine: true, alignment: TextAlignment.Center);
                drawing.DrawText(words,
                    new Point(chip.X, chip.Y + (chip.Height - words.Height) / 2));
                text = new Rect(text.X, text.Y + 36, text.Width,
                    Math.Max(0, text.Height - 36));
            }
        }

        if (text.Height < 18 || text.Width < 24)
        {
            DrawHandle(drawing, bounds, accentBrush, selected);
            return;
        }

        var stress = ShowsStress(tile) && bounds.Width > 80;
        var title = Format(PanelLayoutRules.Title(tile), titleSize, bold: true, WpfUi.TextBrush,
            text.Width, text.Height, singleLine: true);
        drawing.DrawText(title, new Point(text.X, text.Y));
        var bodyTop = text.Y + title.Height + 5;
        var body = new Rect(text.X, bodyTop, text.Width,
            Math.Max(0, text.Bottom - bodyTop - (stress ? 12 : 0)));
        if (tile.Kind == TileKind.Shortcuts && tile.Config.SubtitleOverride is null)
        {
            for (var i = 0; i < PanelLayoutRules.ShortcutCount; i++)
            {
                var part = new Rect(
                    body.X + i % 2 * (body.Width / 2), body.Y + i / 2 * (body.Height / 2),
                    Math.Max(0, body.Width / 2 - 8), body.Height / 2);
                if (part.Width < 16 || part.Height < 12)
                {
                    continue;
                }

                var words = Format(PanelLayoutRules.ShortcutLabel(tile, i), smallSize,
                    bold: false, WpfUi.MutedBrush, part.Width, part.Height, singleLine: true);
                drawing.DrawText(words,
                    new Point(part.X, part.Y + (part.Height - words.Height) / 2));
            }
        }
        else if (tile.Kind == TileKind.Note && tile.Config.SubtitleOverride is null)
        {
            // The note itself is the body, bullets and all. A subtitle
            // the user set replaces it whole, below, exactly as before:
            // renaming the second line never rewrites the note.
            DrawNote(drawing, body, tile.Config.Note ?? string.Empty, smallSize);
        }
        else if (body.Height > 13)
        {
            var words = Format(PanelLayoutRules.Subtitle(tile), smallSize, bold: false,
                WpfUi.MutedBrush, body.Width, body.Height, singleLine: false);
            drawing.DrawText(words, new Point(body.X, body.Y));
        }

        if (stress)
        {
            // The three chosen colours, in their order — a preview strip,
            // not a usage reading.
            var y = bounds.Bottom - 15;
            var x = bounds.X + 12;
            var width = bounds.Width - 24;
            foreach (var (colour, share) in new[]
            {
                (accent, 0.7),
                (Colour(Settings.WarningColour, WpfUi.AmberBrush.Color), 0.18),
                (Colour(Settings.CriticalColour, WpfUi.RedBrush.Color), 0.12),
            })
            {
                drawing.DrawRectangle(WpfUi.BrushFor(colour), null,
                    new Rect(x, y, width * share, 5));
                x += width * share;
            }
        }

        DrawHandle(drawing, bounds, accentBrush, selected);
    }

    /// <summary>
    /// A note's body, line by line through Core's one parser: a line
    /// that began "- " is a real bullet with the marker off and its
    /// wrapped words hanging under the text, never under the dot;
    /// ordinary and blank lines are themselves. Each line is bounded
    /// to the room left in the card — wrapped, then ellipsized at the
    /// card's edge — and the whole body is clipped to the card, so a
    /// long note in a small tile ends inside it and a short one in a
    /// large tile simply stops.
    /// </summary>
    private void DrawNote(DrawingContext drawing, Rect body, string raw, double size)
    {
        if (body.Height <= 13 || body.Width < 16)
        {
            return;
        }

        var lineHeight = Format("x", size, bold: false, WpfUi.MutedBrush,
            body.Width, body.Height, singleLine: true).Height;
        var indent = Math.Min(16, body.Width / 3);
        var y = body.Y;
        drawing.PushClip(new RectangleGeometry(body));
        foreach (var line in NoteText.Parse(raw))
        {
            var remaining = body.Bottom - y;
            if (remaining < lineHeight * 0.9)
            {
                break;
            }

            if (line.IsBullet)
            {
                var dot = Format("•", size, bold: false, WpfUi.MutedBrush,
                    indent, remaining, singleLine: true);
                drawing.DrawText(dot, new Point(body.X, y));
            }

            if (line.Text.Length == 0)
            {
                y += lineHeight;
                continue;
            }

            var x = line.IsBullet ? body.X + indent : body.X;
            var words = Format(line.Text, size, bold: false, WpfUi.MutedBrush,
                body.Right - x, remaining, singleLine: false);
            drawing.DrawText(words, new Point(x, y));
            y += Math.Max(lineHeight, words.Height);
        }

        drawing.Pop();
    }

    private static void DrawHandle(
        DrawingContext drawing, Rect bounds, Brush accent, bool selected)
    {
        if (!selected)
        {
            return;
        }

        var handle = HandleBounds(bounds);
        drawing.DrawEllipse(accent, new Pen(Brushes.Black, 2),
            new Point(handle.X + handle.Width / 2, handle.Y + handle.Height / 2), 9, 9);
    }

    /// <summary>Words bounded to their box: one line ellipsized, or
    /// wrapped and ellipsized at the box's height, so a long title or note
    /// ends in an ellipsis inside its card rather than spilling over the
    /// next one.</summary>
    private FormattedText Format(
        string text, double size, bool bold, Brush brush, double maxWidth, double maxHeight,
        bool singleLine, TextAlignment alignment = TextAlignment.Left)
    {
        var words = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(WpfUi.Family, FontStyles.Normal,
                bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
            size,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            MaxTextHeight = Math.Max(1, maxHeight),
            TextAlignment = alignment,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        if (singleLine)
        {
            words.MaxLineCount = 1;
        }

        return words;
    }

    private static bool ShowsStress(PanelTile tile) => tile.Kind switch
    {
        TileKind.Cpu or TileKind.CpuHistory or TileKind.Memory or TileKind.SystemMemory
            or TileKind.Storage => true,
        TileKind.Stat => tile.Config.Stat is StatMetric.Cpu or StatMetric.Memory
            or StatMetric.Drive or StatMetric.Battery,
        _ => false,
    };

    private double Radius() => Settings.CardCorners switch
    {
        "SHARP" => 8,
        "ROUND" => 22,
        _ => 16,
    };

    /// <summary>Through Core's one colour parser, so a colour the rules
    /// refused is the fallback rather than an exception in a render.</summary>
    internal static Color Colour(string? hex, Color fallback) =>
        PanelConfigRules.Rgb(hex) is { } rgb
            ? Color.FromRgb((byte)rgb.R, (byte)rgb.G, (byte)rgb.B)
            : fallback;

    private static Rect Inset(Rect bounds, double by) =>
        new(bounds.X + by, bounds.Y + by, Math.Max(0, bounds.Width - by * 2),
            Math.Max(0, bounds.Height - by * 2));

    private static Rect Inflate(Rect bounds, double by) =>
        new(bounds.X - by, bounds.Y - by, bounds.Width + by * 2, bounds.Height + by * 2);
}
