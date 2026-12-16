using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RayedDeck.Core;
using Windows.Foundation;
using Windows.UI;

namespace RayedDeck.Agent;

/// <summary>
/// The phone, drawn: one landscape page at the panel's own 48 by 24 grid,
/// at the synced phone's own aspect when it has reported one (labelled
/// under the phone). A tile is the phone's own rendered picture of
/// itself whenever one has landed — the stale one too, stretched to
/// the tile's rectangle while a drag or a new render is in flight,
/// under the window's updating status — and only a tile with no
/// picture yet goes through the shared <see cref="TilePreview"/>
/// approximation: graphs, bars, faders and lists in Core's static
/// sample values, per-tile themes, icons and element offsets
/// included. Selection, ghosts and the resize handle are overlays
/// either way, so the mouse never waits for the phone. The v0.7.0
/// canvas drew a title and a stress strip for everything, which is
/// why graph tiles looked like they had no graph.
///
/// The mouse speaks the phone editor's language because it calls the same
/// engine: drag into empty cells to move, onto another card to trade
/// places with each card keeping its own size (one big card with a
/// cluster of small ones, and the one band reflow, included), a red
/// ghost and the reason when a swap cannot fit, and the
/// corner handle to resize, clamped at neighbours, limits and the grid.
/// Nothing here decides geometry itself; Core does, and this shows it.
///
/// WinUI, retained shapes through <see cref="DeckDrawing"/> on a
/// dotted workspace: everything is measured in device-independent
/// units from the size the column really has, so the phone scales
/// to the window at any display scaling with its aspect kept and
/// cells the shape they are on that phone, and hit-testing is in
/// the same units as the drawing. The v0.5 WinForms canvas measured
/// in DPI-scaled pixels by hand; here the framework owns that
/// arithmetic. There is no render pass to invalidate, so a redraw
/// is the picture made again — the dots under it only when the
/// column or the phone really moved, because a drag redraws on
/// every pointer move and the workspace did not change. The mouse
/// is pointer capture, never an operating-system drag: nothing
/// here leaves the window, and a card traded with a cluster is
/// Core's geometry, not a drop target's.
/// </summary>
internal sealed class LayoutCanvas : Canvas
{
    private const double PhonePadding = 16;
    private double _phoneHeader = 50;

    private static readonly SolidColorBrush BezelBrush = Frozen(0x28, 0x28, 0x30);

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
    private Pointer? _pointer;
    private TileKind? _libraryDrag;
    private GridRect? _dropRect;
    private bool _dropFits;

    /// <summary>The dotted workspace, kept apart from the phone so
    /// a drag's redraws never remake it.</summary>
    private readonly Canvas _dots = new() { IsHitTestVisible = false };
    private readonly Canvas _surface = new() { IsHitTestVisible = false };
    private readonly DeckDrawing _drawing;
    private (double Width, double Height, Rect Phone)? _dotted;

    private static InputCursor? _arrow;
    private static InputCursor? _sizeAll;
    private static InputCursor? _sizeNwse;
    private static InputCursor ArrowCursor =>
        _arrow ??= InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    private static InputCursor SizeAllCursor =>
        _sizeAll ??= InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
    private static InputCursor SizeNwseCursor =>
        _sizeNwse ??= InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);

    public LayoutCanvas()
    {
        _drawing = new DeckDrawing(_surface);
        IsTabStop = true;
        // The focus ring is drawn in the redraw, around the whole
        // preview, rather than the system's own rectangle.
        UseSystemFocusVisuals = false;
        // The drag is read from the pointer itself, touch and pen
        // included; no manipulation may claim it first.
        ManipulationMode = ManipulationModes.None;
        // The whole column answers the mouse, not only the cards
        // drawn in it, so a click beside the phone still deselects:
        // a panel with no background is not hit at all, and the
        // shapes over it never answer the pointer themselves.
        Background = DeckUi.TransparentBrush; // the solid canvas panel behind is the ground
        Children.Add(_dots);
        Children.Add(_surface);
        AutomationProperties.SetName(this, "Phone layout preview");
        AutomationProperties.SetHelpText(this,
            "Drag a card to move or trade places; drag its corner dot to resize.");
        SizeChanged += (_, _) => Redraw();
        GotFocus += (_, _) =>
        {
            // The ring is for the keyboard; a mouse click that focuses the
            // preview should not frame the whole column in blue.
            _keyboardFocus = FocusState == FocusState.Keyboard;
            InvalidateVisual();
        };
        LostFocus += (_, _) =>
        {
            _keyboardFocus = false;
            InvalidateVisual();
        };
        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerCanceled += OnPointerGone;
        PointerCaptureLost += OnPointerGone;
        // Library tiles arrive by the window's own pointer drag
        // (UpdateLibraryDrag), not WinUI drag-and-drop: the stock
        // Button CanDrag path inside a ScrollViewer did not drag
        // on the real PC, while its Click worked, and without
        // drag-event instrumentation the exact failure point is
        // unknown. Pointer capture here is the same mechanism the
        // placed tiles already drag with.
    }

    /// <summary>A library drag begins: only its kind travels here,
    /// for the ghost's size; the window keeps the configured item.</summary>
    public void BeginLibraryDrag(TileKind kind)
    {
        _libraryDrag = kind;
        _dropRect = null;
    }

    public void EndLibraryDrag()
    {
        _libraryDrag = null;
        ClearLibraryDrag();
    }

    /// <summary>The drop ghost gone: the pointer left the canvas,
    /// or the drag ended somewhere else.</summary>
    public void ClearLibraryDrag()
    {
        if (_dropRect is not null)
        {
            _dropRect = null;
            HintChanged?.Invoke(this, null);
            InvalidateVisual();
        }
    }

    /// <summary>
    /// A library drag at a point on this canvas: the ghost
    /// rectangle it would drop on and whether that fits, drawn
    /// here in the accent or in red. The window owns the pointer
    /// and which tile it is; the drop is revalidated there against
    /// the draft in force, so this ghost is a promise checked
    /// twice, never trusted.
    /// </summary>
    public (GridRect? Rect, bool Fits) UpdateLibraryDrag(Point point)
    {
        if (_libraryDrag is not { } kind)
        {
            return (null, false);
        }

        var cell = CellAt(point);
        var limits = PanelLayoutRules.Limits(kind);
        // The default size where it fits, the minimum where only
        // that does, and the default in red where neither does:
        // the ghost always says the truth about the drop.
        GridRect At(int width, int height) => new(
            Math.Clamp((int)Math.Round(cell.X - width / 2.0),
                0, PanelLayoutRules.Columns - width),
            Math.Clamp((int)Math.Round(cell.Y - height / 2.0),
                0, PanelLayoutRules.Rows - height),
            width, height);
        bool Fits(GridRect rect) => rect.InsideGrid
            && _page.Tiles.Count < PanelLayoutRules.MaxTilesPerPage
            && _page.Tiles.All(tile => !tile.Rect.Overlaps(rect));
        var (defaultWidth, defaultHeight) = PanelLayoutRules.DefaultSize(kind);
        var wanted = At(defaultWidth, defaultHeight);
        var minimum = At(limits.MinWidth, limits.MinHeight);
        var rect = Fits(wanted) ? wanted : Fits(minimum) ? minimum : wanted;
        var fits = Fits(rect);
        if (rect != _dropRect || fits != _dropFits)
        {
            _dropRect = rect;
            _dropFits = fits;
            HintChanged?.Invoke(this, fits
                ? $"Drop to place at X {rect.Column}, Y {rect.Row} "
                  + $"({rect.Width} × {rect.Height} cells)."
                : "That tile does not fit there — nothing is pushed or shrunk.");
            InvalidateVisual();
        }

        return (rect, fits);
    }

    /// <summary>Focus, asked for plainly: the window hands it back
    /// here when a text box is done with it.</summary>
    public bool Focus() => Focus(FocusState.Programmatic);

    public PageLayout Page
    {
        get => _page;
        set
        {
            // Identity, not equality: RefreshCanvas hands the same
            // page over and then asks for the one redraw itself, and
            // this setter redrawing too made every refresh three
            // whole-canvas rebuilds (page, selection, invalidate).
            if (!ReferenceEquals(_page, value))
            {
                _page = value;
            }
        }
    }

    public string? SelectedId
    {
        get => _selectedId;
        set => _selectedId = value;
    }

    public PanelSettings Settings { get; set; } = new();

    public string DeckName { get; set; } = string.Empty;

    public string PageName { get; set; } = string.Empty;

    /// <summary>Tile icons, custom and PC app alike. The window owns
    /// the images, their caching and their theming.</summary>
    public TilePreview.IconResolver? IconFor { get; set; }

    /// <summary>The synced phone's size, or null for the generic
    /// landscape fallback.</summary>
    public PhoneDimensions? Phone { get; set; }

    /// <summary>A tile's phone-rendered picture, stale or current, or
    /// null for the approximation. The window owns the snapshot, the
    /// decoding and which page is being edited.</summary>
    public Func<PanelTile, ImageSource?>? PhoneImageFor { get; set; }

    public event EventHandler<string?>? SelectionChanged;

    /// <summary>A finished drag or resize, as the whole new page.</summary>
    public event EventHandler<PageLayout>? LayoutCommitted;

    public event EventHandler<string?>? HintChanged;

    /// <summary>The selected tile's exact rectangle while a drag or
    /// resize is in hand — the proposed place even where it is
    /// refused, so the inspector's X/Y always say where the mouse
    /// is asking for — and null when the drag ends.</summary>
    public event EventHandler<GridRect?>? LiveRectChanged;

    private static SolidColorBrush Frozen(byte r, byte g, byte b) =>
        new(Color.FromArgb(255, r, g, b));

    // The phone's shape: the synced phone's aspect (Core, tested),
    // scaled to the column, a header line and a bezel. The grid fills
    // what is left, so a cell is the shape it is on that phone.
    private (Rect Phone, Rect Grid) Geometry()
    {
        // Core's placement: the largest phone the column holds at
        // its own aspect, bezel and size label reserved, so the
        // screenshot's frame of empty dots is phone instead.
        var (x, y, width, height, header) =
            WindowLayout.PhonePlacement(ActualWidth, ActualHeight, Phone);
        _phoneHeader = header;
        return (
            new Rect(x, y, width, height),
            new Rect(x + PhonePadding, y + header,
                Math.Max(40, width - PhonePadding * 2),
                Math.Max(40, height - header - PhonePadding * 0.7)));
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

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // The left button's drag, as it always was: a right or
        // middle press selects nothing and carries nothing, and a
        // second pointer never takes a drag already in hand. Touch
        // and pen have no button to ask about, so their contact is
        // the press.
        var pressed = e.GetCurrentPoint(this);
        if (_dragId is not null
            || (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
                && !pressed.Properties.IsLeftButtonPressed))
        {
            return;
        }

        Focus(FocusState.Pointer);
        var point = pressed.Position;
        var (_, grid) = Geometry();
        // The selected card's corner first: it sits inside the card, and a
        // resize asked for there is not a drag.
        if (_selectedId is { } selected && _page.Tile(selected) is { } current
            && HandleBounds(Inset(Cells(grid, current.Rect), 3)).Contains(point))
        {
            _dragId = selected;
            _resizing = true;
            _moved = false;
            Capture(e);
            e.Handled = true;
            return;
        }

        var at = CellAt(point);
        var tile = EditorSelection.TileAt(_page, at.X, at.Y);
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
        Capture(e);
        e.Handled = true;
        InvalidateVisual();
    }

    private void Capture(PointerRoutedEventArgs e)
    {
        _pointer = e.Pointer;
        CapturePointer(e.Pointer);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragId is not null && e.Pointer.PointerId != _pointer?.PointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(this).Position;
        if (_dragId is null || _page.Tile(_dragId) is not { } tile)
        {
            ProtectedCursor = IdleCursor(point);
            return;
        }

        var cell = CellAt(point);
        if (_resizing)
        {
            ProtectedCursor = SizeNwseCursor;
            var width = (int)Math.Round(cell.X - tile.Rect.Column);
            var height = (int)Math.Round(cell.Y - tile.Rect.Row);
            var resized = PanelLayoutEngine.ResizeTile(_page, tile.Id, width, height);
            if (_resizePreview is not null
                && resized.Tile(tile.Id)!.Rect == _resizePreview.Tile(tile.Id)!.Rect)
            {
                return; // the same cells: no redraw for a mouse inside one cell
            }

            _resizePreview = resized;
            _moved = _resizePreview.Tile(tile.Id)!.Rect != tile.Rect;
            LiveRectChanged?.Invoke(this, _resizePreview.Tile(tile.Id)!.Rect);
            HintChanged?.Invoke(this, _moved
                ? "Resizing — only this card's minimum, its neighbours and the grid clamp it."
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
        LiveRectChanged?.Invoke(this, proposed);
        _moved = proposed != tile.Rect;
        _preview = _moved ? PanelLayoutEngine.MoveTile(_page, tile.Id, proposed) : null;
        ProtectedCursor = _moved ? SizeAllCursor : ArrowCursor;
        HintChanged?.Invoke(this, _preview switch
        {
            null => null,
            { Kind: MoveKind.Invalid } =>
                "That cannot fit — cards keep their own size, and nothing is pushed or shrunk.",
            { Kind: MoveKind.Swapped, Reflowed: true } =>
                "Trade places — the cards between shift in the same row or column.",
            { Kind: MoveKind.Swapped, ClusterIds.Count: >= 2 } cluster =>
                $"Swap one tile with {cluster.ClusterIds.Count} small tiles, "
                + "each at its own size.",
            { Kind: MoveKind.Swapped } => "Trade places, each card at its own size.",
            _ => "Move here.",
        });
        InvalidateVisual();
    }

    private InputCursor IdleCursor(Point point)
    {
        var (_, grid) = Geometry();
        if (_selectedId is { } selected && _page.Tile(selected) is { } current
            && HandleBounds(Inset(Cells(grid, current.Rect), 3)).Contains(point))
        {
            return SizeNwseCursor;
        }

        var at = CellAt(point);
        return EditorSelection.TileAt(_page, at.X, at.Y) is not null
            ? SizeAllCursor
            : ArrowCursor;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        // Only the pointer that took the card puts it down, and for
        // a mouse only the button that took it: letting go of a
        // right button pressed mid-drag is not the end of the drag.
        if (_dragId is null || e.Pointer.PointerId != _pointer?.PointerId
            || (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
                && e.GetCurrentPoint(this).Properties.PointerUpdateKind
                    != PointerUpdateKind.LeftButtonReleased))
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

    private void OnPointerGone(object sender, PointerRoutedEventArgs e)
    {
        // Capture taken away mid-drag (another window, a system gesture),
        // or the pointer cancelled outright: the preview goes with it
        // rather than sticking on screen. A normal release clears the
        // drag first, so this sees nothing.
        if (_dragId is not null && e.Pointer.PointerId == _pointer?.PointerId)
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
        ProtectedCursor = ArrowCursor;
        if (_pointer is { } pointer)
        {
            _pointer = null;
            ReleasePointerCapture(pointer);
        }

        HintChanged?.Invoke(this, null);
        LiveRectChanged?.Invoke(this, null);
    }

    /// <summary>A 36-unit grip around an 11-unit dot: the dot the
    /// screenshot wore was the target as well as the mark.</summary>
    private static Rect HandleBounds(Rect card) =>
        new(card.Right - 36, card.Bottom - 36, 36, 36);

    /// <summary>The picture made again, whole: WinUI keeps the
    /// shapes, so there is no render pass to wait for and nothing
    /// is drawn until the column has a size to draw in — the size
    /// changing is itself a redraw.</summary>
    public void Redraw()
    {
        _drawing.Clear();
        if (ActualWidth < 40 || ActualHeight < 40)
        {
            _dots.Children.Clear();
            _dotted = null;
            return;
        }

        var drawing = _drawing;
        // Both layers the column's whole size, so nothing is cut
        // to a canvas that was never given one.
        foreach (var layer in new[] { _dots, _surface })
        {
            layer.Width = ActualWidth;
            layer.Height = ActualHeight;
        }

        var (phone, grid) = Geometry();
        DrawDots(phone);
        var accent = Colour(PanelConfigRules.EffectiveAccent(Settings), DeckUi.BlueBrush.Color);
        var accentBrush = DeckUi.BrushFor(accent);
        var screen = Settings.Theme == "SOFT_DARK"
            ? Frozen(0x10, 0x10, 0x14)
            : DeckUi.BrushFor(Colors.Black);

        // A bezel a step lighter than the column and the screen
        // inside it: surface contrast, no outlines.
        drawing.DrawRoundedRectangle(BezelBrush, null, Inflate(phone, 5), 34, 34);
        drawing.DrawRoundedRectangle(screen, null, phone, 30, 30);
        DrawHeader(drawing, phone, grid, accentBrush);

        // A valid preview is the page as it would be, shapes traded and
        // all; a refusal keeps the page and ghosts the ask in red.
        var shown = _resizePreview ?? _preview?.Layout ?? _page;
        foreach (var tile in shown.Tiles)
        {
            DrawTile(drawing, grid, tile, accentBrush);
        }

        if (_preview is { Kind: MoveKind.Invalid } && _proposed is { } refused)
        {
            var ghost = Inset(Cells(grid, refused), 3);
            var fill = DeckUi.BrushFor(Color.FromArgb(70, 0xFF, 0x45, 0x3A));
            drawing.DrawRoundedRectangle(fill, new DeckPen(DeckUi.RedBrush, 2),
                ghost, Radius(), Radius());
        }
        else if ((_preview is not null || _resizePreview is not null) && _dragId is not null)
        {
            // The accent ghost: the card being carried or resized, and
            // every card it would trade places with — the whole cluster
            // of small tiles included.
            foreach (var id in new[] { _dragId }.Concat(_preview?.ClusterIds ?? []))
            {
                if (shown.Tile(id) is { } tile)
                {
                    drawing.DrawRoundedRectangle(null, new DeckPen(accentBrush, 2),
                        Inset(Cells(grid, tile.Rect), 3), Radius(), Radius());
                }
            }
        }

        if (_dropRect is { } drop)
        {
            var ghost = Inset(Cells(grid, drop), 3);
            drawing.DrawRoundedRectangle(
                DeckUi.BrushFor(_dropFits
                    ? Color.FromArgb(64, accent.R, accent.G, accent.B)
                    : Color.FromArgb(70, 0xFF, 0x45, 0x3A)),
                new DeckPen(_dropFits ? accentBrush : DeckUi.RedBrush, 2),
                ghost, Radius(), Radius());
        }

        Words(drawing, PanelConfigRules.PhoneLabel(Phone),
            new Rect(phone.X, phone.Bottom + 8, Math.Max(40, phone.Width), 20),
            12.5, bold: false, DeckUi.FaintBrush, TextAlignment.Center);

        if (_keyboardFocus && FocusState != FocusState.Unfocused)
        {
            drawing.DrawRoundedRectangle(null, new DeckPen(accentBrush, 1.5),
                new Rect(2, 2, Math.Max(0, ActualWidth - 4), Math.Max(0, ActualHeight - 4)),
                12, 12);
        }
    }

    /// <summary>A redraw, by the name every caller already asks
    /// for it under.</summary>
    public void InvalidateVisual() => Redraw();

    /// <summary>The workspace's dots, around the phone and never
    /// under it, remade only when the column or the phone really
    /// moved: a drag redraws the phone on every pointer move, and
    /// a few hundred dots remade with it would be the drag's cost
    /// for a backdrop that did not change.</summary>
    private void DrawDots(Rect phone)
    {
        if (_dotted == (ActualWidth, ActualHeight, phone))
        {
            return;
        }

        _dotted = (ActualWidth, ActualHeight, phone);
        var dots = new DeckDrawing(_dots);
        dots.Clear();
        var covered = Inflate(phone, 5);
        var centres = new List<Point>();
        for (var x = 12.0; x < ActualWidth; x += 24)
        {
            for (var y = 12.0; y < ActualHeight; y += 24)
            {
                if (!covered.Contains(new Point(x, y)))
                {
                    centres.Add(new Point(x, y));
                }
            }
        }

        dots.DrawDots(DeckUi.Tint(Colors.White, 0x1C), centres, 1);
    }

    private void DrawHeader(DeckDrawing drawing, Rect phone, Rect grid, Brush accent)
    {
        var name = string.IsNullOrWhiteSpace(DeckName) ? "deck" : $"{DeckName.Trim()}. deck";
        var top = phone.Y + 6;
        var height = _phoneHeader - 6;
        drawing.DrawEllipse(accent, null, new Point(grid.X + 6, top + height / 2), 6, 6);
        Words(drawing, name,
            new Rect(grid.X + 22, top, Math.Max(20, grid.Width * 0.62), height),
            19, bold: true, DeckUi.TextBrush, centreVertically: true);
        Words(drawing, PageName,
            new Rect(grid.Right - Math.Max(20, grid.Width * 0.34), top,
                Math.Max(20, grid.Width * 0.34), height),
            14, bold: false, DeckUi.MutedBrush, TextAlignment.Right,
            centreVertically: true);
    }

    private void DrawTile(DeckDrawing drawing, Rect grid, PanelTile tile, Brush accentBrush)
    {
        var bounds = Inset(Cells(grid, tile.Rect), 3);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var selected = tile.Id == _selectedId;
        if (PhoneImageFor?.Invoke(tile) is { } picture)
        {
            // The phone's own tile, whole: its corners, fonts and
            // adaptive cuts are already in the picture, so nothing is
            // drawn under or over it but the editor's own selection.
            drawing.DrawImage(picture, bounds);
            if (selected)
            {
                drawing.DrawRoundedRectangle(null, new DeckPen(accentBrush, 2.5),
                    bounds, Radius(), Radius());
            }
        }
        else
        {
            TilePreview.Draw(drawing, bounds, tile, Settings, IconFor,
                borderOverride: selected ? accentBrush : null);
        }

        if (_selectedId is not null && !selected)
        {
            // Stage focus: the rest of the page steps back a little
            // while one tile is being worked on. Instant, like the
            // selection itself; the ghosts and rings draw over it.
            drawing.DrawRoundedRectangle(
                DeckUi.BrushFor(Color.FromArgb(72, 0, 0, 0)), null,
                bounds, Radius(), Radius());
        }

        DrawHandle(drawing, bounds, accentBrush, selected);
    }

    private static void DrawHandle(
        DeckDrawing drawing, Rect bounds, Brush accent, bool selected)
    {
        if (!selected)
        {
            return;
        }

        var handle = HandleBounds(bounds);
        drawing.DrawEllipse(accent, null,
            new Point(handle.X + handle.Width / 2, handle.Y + handle.Height / 2), 11, 11);
    }

    /// <summary>Words bounded to their box: one line, measured and
    /// ellipsized to its width by <see cref="DeckDrawing"/>, so a
    /// long deck or page name ends in an ellipsis inside the phone
    /// rather than spilling over the cards.</summary>
    private static void Words(
        DeckDrawing drawing, string text, Rect rect, double size, bool bold, Brush brush,
        TextAlignment alignment = TextAlignment.Left, bool centreVertically = false)
    {
        // Fitted as TilePreview fits its words: a font taller than
        // its box is the v0.7.1 line that drew nothing at all.
        drawing.DrawText(text, rect,
            Math.Max(1, Math.Min(size, rect.Height * 0.76)), bold, brush, alignment,
            singleLine: true, centreVertically: centreVertically);
    }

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
            ? Color.FromArgb(255, (byte)rgb.R, (byte)rgb.G, (byte)rgb.B)
            : fallback;

    private static Rect Inset(Rect bounds, double by) =>
        new(bounds.X + by, bounds.Y + by, Math.Max(0, bounds.Width - by * 2),
            Math.Max(0, bounds.Height - by * 2));

    private static Rect Inflate(Rect bounds, double by) =>
        new(bounds.X - by, bounds.Y - by, bounds.Width + by * 2, bounds.Height + by * 2);
}
