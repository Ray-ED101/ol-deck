using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using RayedDeck.Core;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace RayedDeck.Agent;

/// <summary>What the tile element editor needs of the phone-rendered
/// preview, handed over by the layout editor: how to ask for a render
/// of this dialog's offsets (the layout draft with them applied, never
/// the phone's live panel), the shared pictures, and whether the phone
/// has been heard from lately.</summary>
internal sealed record TileRenderSource(
    string Page,
    PhoneRenderImages Images,
    Func<TileConfig, string?> Request,
    Func<EditorRenderSnapshot> Snapshot,
    Func<long> Version,
    Func<bool> Connected);

/// <summary>
/// One tile, edited on its own: the phone's own rendered picture of
/// it, large, with a drag hotspot over every element where the phone
/// measured it — same static sample values, its theme and icons, its
/// fonts and adaptive cuts. A move asks the phone for a fresh render
/// of this dialog's draft, the hotspot showing where the element is
/// going while the status says updating; the draft is never applied
/// to the live panel. Only a tile with no phone picture yet — offline,
/// an older phone, a first open — is the shared
/// <see cref="TilePreview"/> approximation, labelled so, with its own
/// geometry. Offsets are the shared permille ones either way, so a
/// move made here is the same move on the phone and in the phone's own
/// tile editor.
///
/// A drag is bounded so an element can never be lost outside its tile
/// (a piece of it always stays in reach), the element chips select
/// what a click cannot reach under another element, arrows nudge the
/// selected element, and Undo and Reset are this tile's alone. Done
/// hands the config back to the layout editor's draft; Cancel changes
/// nothing. Quitting the agent closes this without argument.
/// </summary>
internal sealed class TileElementEditor : Window
{
    private readonly List<TileConfig> _undo = [];
    private readonly TileSurface _surface;
    private readonly TileRenderSource _render;
    private readonly EditorWrapPanel _chips = new();
    private readonly TextBlock _preview;
    private readonly TextBlock _size;
    private readonly Border _sizeBar;
    private readonly TextBox _widthBox;
    private readonly TextBox _heightBox;
    private readonly Button _applySize;
    private readonly TextBox _xBox;
    private readonly TextBox _yBox;
    private readonly Button _applyPlace;
    private (string Id, int X, int Y)? _placeFor;
    private (string X, string Y) _filledPlace = (string.Empty, string.Empty);
    private readonly TextBlock _status;
    private readonly Button _undoButton;
    private readonly DispatcherTimer _renderDebounce =
        new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _renderPoll =
        new() { Interval = TimeSpan.FromMilliseconds(500) };
    private PanelTile _tile;
    private readonly PanelSettings _settings;
    // Which element and stored size the custom-size fields were last
    // filled from, and the words they were filled with, so a render
    // landing or any other refresh never overwrites words being
    // typed — while fields nobody touched still follow the phone's
    // measured size when its picture lands.
    private (string Id, int ScaleX, int ScaleY, int? WidthCenti, int? HeightCenti)? _fieldsFor;
    private (string Width, string Height) _filledBoxes = (string.Empty, string.Empty);
    private bool _syncingFields;
    private string? _sizeProblem;
    private string? _renderRequestId;
    // WinUI windows have no ShowDialog: the answer this dialog will
    // give, and the task ShowModalAsync hands its caller, settled
    // when the window closes however it closes.
    private bool _result;
    private TaskCompletionSource<bool>? _modal;
    private bool _renderDraftValid = true;
    private long _renderVersion = -1;

    public TileElementEditor(
        PanelTile tile,
        PanelSettings settings,
        TilePreview.IconResolver icons,
        TileRenderSource render)
    {
        _tile = tile;
        _settings = settings;
        _render = render;
        Title = $"Edit tile — {PanelLayoutRules.Title(tile)}";
        DeckUi.Apply(this);
        // The minimum height grew with the size bar and fields below
        // the tile (v0.7.7): at the old 460 the heading, chips and
        // buttons alone could leave the tile no room and push the
        // last rows off the bottom at the minimum width. A work area
        // smaller than this still gives way, in FitToWorkArea.
        DeckUi.FitToWorkArea(this, width: 920, height: 680, minWidth: 560, minHeight: 620);

        _surface = new TileSurface(tile, settings, icons);
        _surface.ElementMoved += (_, moved) =>
        {
            PushUndo();
            _tile = _tile with
            {
                Config = PanelLayoutRules.WithTransform(
                    _tile.Kind, _tile.Config, moved),
            };
            _surface.Tile = _tile;
            // The drag is over: the phone renders where the element
            // landed, and the hotspot already stands there.
            RequestRenderNow();
            Refresh();
        };
        _surface.SelectionChanged += (_, _) => Refresh();
        // Every mouse move of a drag, and a drag given up: the size
        // bar and the offset follow the hand, where the old status
        // line only caught up when the mouse came up.
        _surface.LiveTransformChanged += (_, _) => RefreshReadout();

        var heading = DeckUi.Text(PanelLayoutRules.Title(tile), 23, true);
        var detail = DeckUi.Text(
            $"{(tile.Kind is TileKind.Cpu or TileKind.CpuHistory ? "CPU" : PanelLayoutRules.CatalogueLabel(tile.Kind))}"
            + " · drag an element, drag its corner to resize, arrows nudge.",
            14, false, DeckUi.MutedBrush);
        detail.Margin = new Thickness(0, 6, 0, 4);
        _preview = DeckUi.Text(string.Empty, 13.5, true, DeckUi.FaintBrush);
        _preview.Margin = new Thickness(0, 0, 0, 10);
        // The selected element's current size (v0.7.7), in its own
        // bar under the tile. It used to sit mid-sentence in the
        // faint status line below — offset, size and instructions
        // in one breath — and that line was only rewritten on
        // Refresh, so during a corner drag it showed the size the
        // element had when the mouse went down. The bar stands here
        // with a hint before anything is picked, at the same type
        // size, so selecting an element does not shrink the tile
        // under the mouse that picked it; the words wrap rather
        // than trim, and at the window's minimum width the longest
        // of them ("Temperature · size 48 × 24 cells") is one line.
        _size = DeckUi.Text(string.Empty, 16, true);
        _sizeBar = new Border
        {
            Background = DeckUi.InkBrush,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(EditorDesign.CardRadius),
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 10, 0, 0),
            Child = _size,
        };
        // The same size typed instead of dragged (section 6), in a
        // row that stands here disabled before anything is picked,
        // for the size bar's reason: selecting an element must not
        // shrink the tile under the mouse. Label, field and button
        // groups wrap as wholes on a window too narrow for the row,
        // rather than a field being cut in half; at the minimum
        // width the row is one line. Nothing is applied while
        // typing — Apply, or Enter in either field, takes both.
        _widthBox = SizeBox("Element width in grid cells");
        _heightBox = SizeBox("Element height in grid cells");
        foreach (var box in new[] { _widthBox, _heightBox })
        {
            box.TextChanged += (_, _) => SizeFieldTyped();
            // Preview, so the field's Enter is seen before the text
            // box itself can swallow it.
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    ApplySize();
                    e.Handled = true;
                }
            };
        }

        _xBox = SizeBox("Element X in cells from the tile's left");
        _yBox = SizeBox("Element Y in cells from the tile's top");
        foreach (var box in new[] { _xBox, _yBox })
        {
            box.TextChanged += (_, _) => SizeFieldTyped();
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    ApplyPlace();
                    e.Handled = true;
                }
            };
        }

        _applyPlace = DeckUi.Button("Apply position");
        _applyPlace.Click += (_, _) => ApplyPlace();
        _applySize = DeckUi.Button("Apply size");
        _applySize.Click += (_, _) => ApplySize();
        var times = DeckUi.Text("×", 14, false, DeckUi.FaintBrush);
        times.Margin = new Thickness(0, 0, 10, 6);
        var sizeFields = new EditorWrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        sizeFields.Children.Add(SizeField("X cells", _xBox));
        sizeFields.Children.Add(SizeField("Y cells", _yBox));
        _applyPlace.Margin = new Thickness(0, 0, 14, 6);
        sizeFields.Children.Add(_applyPlace);
        sizeFields.Children.Add(SizeField("Width cells", _widthBox));
        sizeFields.Children.Add(times);
        sizeFields.Children.Add(SizeField("Height cells", _heightBox));
        _applySize.Margin = new Thickness(0, 0, 0, 6);
        sizeFields.Children.Add(_applySize);
        _status = DeckUi.Text(string.Empty, 13.5, false, DeckUi.FaintBrush);
        _status.Margin = new Thickness(0, 2, 0, 0);

        _undoButton = DeckUi.Button("Undo");
        _undoButton.Click += (_, _) => Undo();
        var reset = DeckUi.Button("Reset elements");
        reset.Click += (_, _) =>
        {
            if (_tile.Config.ElementOffsets.Count > 0)
            {
                PushUndo();
                _tile = _tile with { Config = _tile.Config with { ElementOffsets = [] } };
                _surface.Tile = _tile;
                RequestRenderNow();
                Refresh();
            }
        };
        var resetElement = DeckUi.Button("Reset element");
        resetElement.Click += (_, _) =>
        {
            if (_surface.Selected is { } id
                && _tile.Config.ElementOffsets.Any(o => o.Id == id))
            {
                PushUndo();
                _tile = _tile with
                {
                    Config = PanelLayoutRules.WithTransform(
                        _tile.Kind, _tile.Config, new ElementOffset(id, 0, 0)),
                };
                _surface.Tile = _tile;
                RequestRenderNow();
                Refresh();
            }
        };
        var cancel = DeckUi.Button("Cancel");
        cancel.Click += (_, _) => Close();
        var done = DeckUi.Button("Done", true);
        DeckUi.PaintPrimary(done, Accent());
        done.Click += (_, _) =>
        {
            _result = true;
            Close();
        };
        var buttons = new EditorWrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var button in new[] { _undoButton, resetElement, reset, cancel, done })
        {
            button.Margin = new Thickness(0, 0, 10, 6);
            buttons.Children.Add(button);
        }

        var root = new Grid
        {
            Background = DeckUi.BackgroundBrush,
            Padding = new Thickness(22, 18, 22, 18),
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new StackPanel();
        head.Children.Add(heading);
        head.Children.Add(detail);
        head.Children.Add(_preview);
        // Two rows of chips in view, the rest scrolled: a tile of
        // twelve elements at the minimum width wraps to three rows
        // or more, and the chips must not be what pushes the size
        // fields and buttons off the bottom.
        var chipScroll = new ScrollViewer
        {
            Content = _chips,
            MaxHeight = 100,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        Grid.SetRow(head, 0);
        Grid.SetRow(chipScroll, 1);
        Grid.SetRow(_surface, 2);
        Grid.SetRow(_sizeBar, 3);
        Grid.SetRow(sizeFields, 4);
        Grid.SetRow(_status, 5);
        Grid.SetRow(buttons, 6);
        root.Children.Add(head);
        root.Children.Add(chipScroll);
        root.Children.Add(_surface);
        root.Children.Add(_sizeBar);
        root.Children.Add(sizeFields);
        root.Children.Add(_status);
        root.Children.Add(buttons);
        Content = root;
        // The tile grows a little into place, once: a connected
        // animation cannot cross into this second window, and the
        // tile stays lit on the dimmed canvas behind it.
        _surface.Loaded += (_, _) => DeckUi.ExpandIn(_surface);
        // A WinUI window takes no keys of its own; its root does, in
        // the preview pass, before a chip or a button can turn an
        // arrow into focus movement.
        root.PreviewKeyDown += (_, e) => OnPreviewKeyDown(root, e);

        _renderDebounce.Tick += (_, _) =>
        {
            RequestRenderNow();
            Refresh();
        };
        _renderPoll.Tick += (_, _) =>
        {
            // A picture landing mid-drag waits for the drag: the
            // hotspots under the mouse do not change in its hand.
            if (_surface.IsDragging || !AppWindow.IsVisible)
            {
                return;
            }

            if (_render.Version() == _renderVersion)
            {
                // No new picture, but the phone may have gone offline
                // or come back, and the status line keeps up.
                DeckUi.SetText(_preview, RenderStatusText());
                return;
            }

            RefreshRenderImages();
            Refresh();
        };
        Closed += (_, _) =>
        {
            _renderDebounce.Stop();
            _renderPoll.Stop();
        };
        _renderPoll.Start();
        RequestRenderNow();
        Refresh();
    }

    /// <summary>This dialog's offsets as the phone's current render
    /// request, now. The same draft again is the same request in
    /// Core, so opening on the layout editor's unchanged draft asks
    /// for nothing and shows the picture already there.</summary>
    private void RequestRenderNow()
    {
        _renderDebounce.Stop();
        _renderRequestId = _render.Request(_tile.Config);
        _renderDraftValid = _renderRequestId is not null;
        RefreshRenderImages();
    }

    private void RefreshRenderImages()
    {
        _renderVersion = _render.Version();
        _render.Images.Update(_render.Snapshot());
        _surface.SetPhonePreview(
            _render.Images.Snapshot.Tile(_render.Page, _tile.Id),
            _render.Images.Image(_render.Page, _tile.Id));
    }

    /// <summary>Whose picture is on the surface, in Core's tested
    /// words: current only when the finished render is these exact
    /// offsets, with no nudge still debouncing.</summary>
    private string RenderStatusText()
    {
        var snapshot = _render.Images.Snapshot;
        var current = _renderDraftValid && !_renderDebounce.IsEnabled
            && _renderRequestId is not null
            && snapshot.RequestId == _renderRequestId
            && snapshot.Page == _render.Page && snapshot.IsComplete;
        return EditorRenderStatus.Text(
            _render.Connected(), _renderDraftValid, current,
            _surface.UsingPhone, _surface.UsingPhone);
    }

    /// <summary>The tile's config as edited; the caller applies it only
    /// on Done.</summary>
    public TileConfig Result => _tile.Config;

    /// <summary>
    /// This dialog in front of its owner until it closes: true only
    /// on Done, false on Cancel and on the X. WinUI has no modal
    /// window of its own, so the owner's content stops taking the
    /// pointer or keyboard while this is open — the draft cannot be
    /// changed under the dialog editing one of its tiles — and takes
    /// it again, with the focus, when this closes.
    /// </summary>
    public Task<bool> ShowModalAsync(Window owner)
    {
        if (_modal is not null)
        {
            return _modal.Task;
        }

        _modal = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var restoreOwner = DeckUi.BlockForModal(owner);

        Closed += (_, _) =>
        {
            restoreOwner();

            try
            {
                owner.Activate();
            }
            catch (Exception ex) when (ex is InvalidOperationException
                                           or System.Runtime.InteropServices.COMException)
            {
                // The owner went first — the agent quitting takes
                // both windows — and there is nothing to hand the
                // focus back to.
            }

            _modal.TrySetResult(_result);
        };
        try
        {
            Activate();
        }
        catch
        {
            // Never leave the owner disabled under a dialog that
            // could not open.
            restoreOwner();
            throw;
        }

        return _modal.Task;
    }

    private void OnPreviewKeyDown(UIElement root, KeyRoutedEventArgs e)
    {
        if (e.OriginalSource is TextBox
            || (root.XamlRoot is { } xamlRoot
                && FocusManager.GetFocusedElement(xamlRoot) is TextBox))
        {
            // A size field has the keyboard: the arrows are its
            // cursor's and Ctrl+Z its own, never a nudge or the
            // tile's undo from under the typing. Enter is the
            // field's own handler. The focused element is asked as
            // well as the source, because a WinUI text box's keys
            // can arrive from a piece inside it.
            return;
        }

        var step = DeckUi.ShiftDown() ? 50 : 10;
        var (dx, dy) = e.Key switch
        {
            VirtualKey.Left => (-step, 0),
            VirtualKey.Right => (step, 0),
            VirtualKey.Up => (0, -step),
            VirtualKey.Down => (0, step),
            _ => (0, 0),
        };
        if ((dx != 0 || dy != 0) && _surface.Selected is { } id)
        {
            var offset = PanelLayoutRules.OffsetOf(_tile, id);
            PushUndo();
            _tile = _tile with
            {
                Config = PanelLayoutRules.WithOffset(
                    _tile.Kind, _tile.Config, id, offset.X + dx, offset.Y + dy),
            };
            _surface.Tile = _tile;
            // Arrows come in runs; the phone is asked once they settle.
            _renderDebounce.Stop();
            _renderDebounce.Start();
            Refresh();
            e.Handled = true;
            return;
        }

        if (DeckUi.CtrlDown() && e.Key == VirtualKey.Z)
        {
            Undo();
            e.Handled = true;
        }
    }

    private void PushUndo()
    {
        _undo.Add(_tile.Config);
        if (_undo.Count > 60)
        {
            _undo.RemoveAt(0);
        }
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        _tile = _tile with { Config = _undo[^1] };
        _undo.RemoveAt(_undo.Count - 1);
        _surface.Tile = _tile;
        RequestRenderNow();
        Refresh();
    }

    private Color Accent() => LayoutCanvas.Colour(
        PanelConfigRules.EffectiveAccent(_settings), DeckUi.BlueBrush.Color);

    private void Refresh()
    {
        _preview.Text = RenderStatusText();
        _chips.Children.Clear();
        foreach (var id in _surface.ElementIds)
        {
            var chosen = id;
            var chip = EditorUi.Toggle(Label(id));
            chip.Margin = new Thickness(0, 0, 8, 8);
            chip.Padding = new Thickness(14, 8, 14, 8);
            chip.MinHeight = 40;
            EditorUi.PaintToggle(chip, _surface.Selected == id, filled: false, Accent());
            chip.Click += (_, _) =>
            {
                _surface.Selected = chosen;
                Refresh();
            };
            _chips.Children.Add(chip);
        }

        _undoButton.IsEnabled = _undo.Count > 0;
        RefreshReadout();
        _surface.InvalidateVisual();
    }

    /// <summary>The size bar, the custom-size fields and the offset
    /// line, from the drag in hand where there is one and the draft
    /// where there is not. This alone runs on every mouse move of a
    /// drag — never the whole <see cref="Refresh"/>, which rebuilds
    /// the chips and would do it under the mouse dozens of times a
    /// second. The instructions the status line used to repeat stand
    /// in the heading already, so what is left under the fields is
    /// the offset, the fields' limits, or why a typed size was
    /// refused. A drag given up (capture lost) clears the live
    /// transform before this runs, so the bar and fields go back to
    /// the draft's real size rather than keeping the size of a
    /// resize that never landed.
    ///
    /// The fields refill only when the element or its scales actually
    /// move — a corner drag, an undo, a reset, another pick. Typing
    /// moves neither, and neither does a phone render landing in the
    /// poll, so no refresh can overwrite a field being typed in; a
    /// move-only drag keeps an unapplied typed size too, because the
    /// size it was typed against is still the size worn.</summary>
    private void RefreshReadout()
    {
        if (_surface.Selected is not { } selected)
        {
            if (_fieldsFor is not null)
            {
                _fieldsFor = null;
                _sizeProblem = null;
                SetSizeBoxes(string.Empty, string.Empty);
            }

            _widthBox.IsEnabled = false;
            _heightBox.IsEnabled = false;
            _applySize.IsEnabled = false;
            _xBox.IsEnabled = false;
            _yBox.IsEnabled = false;
            _applyPlace.IsEnabled = false;
            _placeFor = null;
            _size.Text = "Pick an element to see its size.";
            _size.Foreground = DeckUi.FaintBrush;
            _sizeBar.Background = DeckUi.InkBrush;
            _status.Text = "Drag an element, or pick one above.";
            _status.Foreground = DeckUi.FaintBrush;
            return;
        }

        var offset = _surface.Live is { } live && live.Id == selected
            ? live
            : PanelLayoutRules.OffsetOf(_tile, selected);
        // Absolute grid cells: the stored pair where there is one,
        // and for a default or legacy element its current box as the
        // surface has it — the phone's measured bounds times the
        // tile's cells where its picture landed, the approximation's
        // own rectangle where it has not, which the preview status
        // above already labels.
        var (widthCenti, heightCenti) = _surface.SizeCenti(selected, offset);
        (string Id, int ScaleX, int ScaleY, int? WidthCenti, int? HeightCenti) fieldsFor =
            (selected, offset.ScaleX, offset.ScaleY,
                offset.WidthCellsCenti, offset.HeightCellsCenti);
        var untouched = _widthBox.Text == _filledBoxes.Width
            && _heightBox.Text == _filledBoxes.Height;
        if (_fieldsFor != fieldsFor || untouched)
        {
            if (_fieldsFor != fieldsFor)
            {
                _sizeProblem = null;
            }

            _fieldsFor = fieldsFor;
            SetSizeBoxes(
                ElementSize.CellsText(widthCenti),
                ElementSize.CellsText(heightCenti));
        }

        _widthBox.IsEnabled = true;
        _heightBox.IsEnabled = true;
        _applySize.IsEnabled = true;
        // X/Y: the element's top-left in decimal cells from the
        // tile's top-left, live under a drag. Refill rules are the
        // size fields': a move refills, typing is never overwritten
        // by a render landing.
        var place = _surface.PositionCenti(selected, offset);
        _xBox.IsEnabled = place is not null;
        _yBox.IsEnabled = place is not null;
        _applyPlace.IsEnabled = place is not null;
        if (place is { } at)
        {
            var placeFor = (selected, offset.X, offset.Y);
            var placeUntouched = _xBox.Text == _filledPlace.X
                && _yBox.Text == _filledPlace.Y;
            if (_placeFor != placeFor || placeUntouched)
            {
                _placeFor = placeFor;
                _syncingFields = true;
                try
                {
                    _xBox.Text = EditorCoordinates.CoordinateText(at.X);
                    _yBox.Text = EditorCoordinates.CoordinateText(at.Y);
                    _filledPlace = (_xBox.Text, _yBox.Text);
                }
                finally
                {
                    _syncingFields = false;
                }
            }
        }

        _size.Text = ElementSize.CellsText(Label(selected), widthCenti, heightCenti)
            + (place is { } shown
                ? $" · X {EditorCoordinates.CoordinateText(shown.X)}"
                  + $", Y {EditorCoordinates.CoordinateText(shown.Y)}"
                : string.Empty);
        _size.Foreground = DeckUi.TextBrush;
        _sizeBar.Background = DeckUi.Tint(Accent(), 0x2E);
        _status.Text = _sizeProblem ?? "Cells from the tile's top-left.";
        _status.Foreground = _sizeProblem is null ? DeckUi.FaintBrush : DeckUi.AmberBrush;
    }

    private void SetSizeBoxes(string width, string height)
    {
        _syncingFields = true;
        try
        {
            _widthBox.Text = width;
            _heightBox.Text = height;
            _filledBoxes = (width, height);
        }
        finally
        {
            _syncingFields = false;
        }
    }

    /// <summary>Typing again after a refusal takes the refusal down;
    /// the draft was never touched by it either way.</summary>
    private void SizeFieldTyped()
    {
        if (_syncingFields || _sizeProblem is null)
        {
            return;
        }

        _sizeProblem = null;
        RefreshReadout();
    }

    /// <summary>Both fields together, or neither: a field that is not
    /// a size in grid cells with at most two decimal places is named
    /// in the status line and changes nothing — never a silent clamp
    /// or rounding, and never half a size. A size that lands keeps
    /// the element's place and goes through the same draft, undo and
    /// phone render as a drag; the size already worn records no undo
    /// step, only the fields spelled the draft's way again.</summary>
    private void ApplySize()
    {
        if (_surface.Selected is not { } selected)
        {
            return;
        }

        var width = ElementSize.ParseWidthCells(_widthBox.Text);
        var height = ElementSize.ParseHeightCells(_heightBox.Text);
        if (width is null || height is null)
        {
            _sizeProblem = width is null && height is null
                ? "Width 0.10–48 and height 0.10–24 cells, at most two decimal places. Nothing changed."
                : width is null
                    ? "Width: 0.10–48 cells, at most two decimal places. Nothing changed."
                    : "Height: 0.10–24 cells, at most two decimal places. Nothing changed.";
            RefreshReadout();
            return;
        }

        _sizeProblem = null;
        var current = PanelLayoutRules.OffsetOf(_tile, selected);
        if (width == current.WidthCellsCenti && height == current.HeightCellsCenti)
        {
            _fieldsFor = null;
            RefreshReadout();
            return;
        }

        PushUndo();
        _tile = _tile with
        {
            Config = PanelLayoutRules.WithTransform(
                _tile.Kind, _tile.Config,
                // A resize in v0.7.8 writes the absolute pair and
                // resets the legacy scales, so one size is stored,
                // never two that could disagree.
                current with
                {
                    ScaleX = PanelLayoutRules.DefaultElementScalePermille,
                    ScaleY = PanelLayoutRules.DefaultElementScalePermille,
                    WidthCellsCenti = width,
                    HeightCellsCenti = height,
                }),
        };
        _surface.Tile = _tile;
        RequestRenderNow();
        Refresh();
    }

    /// <summary>A typed element place, both axes or neither. Words
    /// that are not coordinates, a place the stored ±900 permille
    /// cannot reach, and a place that would lose the element outside
    /// its tile are all refused out loud with nothing changed; what
    /// lands goes through the same draft, undo and phone render as a
    /// drag, and the readout then shows the nearest-permille truth.</summary>
    private void ApplyPlace()
    {
        if (_surface.Selected is not { } selected)
        {
            return;
        }

        var x = EditorCoordinates.ParseCoordinate(
            _xBox.Text, PanelLayoutRules.Columns);
        var y = EditorCoordinates.ParseCoordinate(
            _yBox.Text, PanelLayoutRules.Rows);
        if (x is null || y is null)
        {
            _sizeProblem =
                "X and Y in cells, at most two decimal places. Nothing changed.";
            RefreshReadout();
            return;
        }

        if (_surface.OffsetForPosition(selected, x.Value, y.Value) is not { } moved)
        {
            _sizeProblem = "That place is past what this element's stored offset "
                + "can reach, or would lose it outside the tile. Nothing changed.";
            RefreshReadout();
            return;
        }

        _sizeProblem = null;
        if (moved == PanelLayoutRules.OffsetOf(_tile, selected))
        {
            _placeFor = null;
            RefreshReadout();
            return;
        }

        PushUndo();
        _tile = _tile with
        {
            Config = PanelLayoutRules.WithTransform(_tile.Kind, _tile.Config, moved),
        };
        _surface.Tile = _tile;
        RequestRenderNow();
        Refresh();
    }

    /// <summary>One custom-size field: room for "47.99" at the shared
    /// type size, a numeric touch keyboard where Windows offers one,
    /// and no keystroke filter — words that are not a size are
    /// refused out loud on Apply, not silently eaten while typing.</summary>
    private static TextBox SizeBox(string name)
    {
        var box = DeckUi.TextBox();
        box.Width = 86;
        box.InputScope = new InputScope();
        box.InputScope.Names.Add(new InputScopeName(InputScopeNameValue.Number));
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static StackPanel SizeField(string label, TextBox box)
    {
        var words = DeckUi.Text(label, 14, false, DeckUi.MutedBrush);
        words.Margin = new Thickness(0, 0, 8, 0);
        var field = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 10, 6),
        };
        field.Children.Add(words);
        field.Children.Add(box);
        return field;
    }

    private static string Label(string id)
    {
        // row1 reads "Row 1", barValue "Bar value": the chips are
        // words, not ids.
        var words = string.Concat(id.Select((c, i) =>
            i > 0 && (char.IsUpper(c) || (char.IsDigit(c) && !char.IsDigit(id[i - 1])))
                ? $" {char.ToLowerInvariant(c)}"
                : c.ToString()));
        return char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>The tile large, and the pointer over its elements: a
    /// canvas of retained shapes redrawn whole, because WinUI has no
    /// immediate drawing — the phone's picture or the approximation,
    /// the selected hotspot and its handle, in that order.</summary>
    private sealed class TileSurface : Canvas
    {
        private static readonly InputSystemCursor ArrowCursor =
            InputSystemCursor.Create(InputSystemCursorShape.Arrow);
        private static readonly InputSystemCursor MoveCursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        private static readonly InputSystemCursor ResizeCursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);

        private readonly PanelSettings _settings;
        private readonly TilePreview.IconResolver _icons;
        private readonly DeckDrawing _drawing;
        private IReadOnlyDictionary<string, Rect> _elements =
            new Dictionary<string, Rect>();
        private Rect _bounds;
        private EditorRenderedTile? _phone;
        private ImageSource? _phoneImage;
        private string? _dragging;
        private Point _grab;
        private ElementOffset _start = new(string.Empty, 0, 0);
        private ElementOffset? _live;
        private bool _resizing;
        private Rect _dragRect;
        // The one pointer a drag belongs to, so a second touch can
        // neither move it nor end it.
        private uint? _pointerId;

        public TileSurface(
            PanelTile tile, PanelSettings settings,
            TilePreview.IconResolver icons)
        {
            Tile = tile;
            _settings = settings;
            _icons = icons;
            _drawing = new DeckDrawing(this);
            // A ground of its own, or the canvas between the shapes
            // would take no pointer at all.
            Background = DeckUi.TransparentBrush;
            IsTabStop = true;
            AutomationProperties.SetName(this, "Tile element editor");
            AutomationProperties.SetHelpText(this,
                "Drag an element of the tile to move it inside the tile.");
            PointerPressed += OnPointerPressed;
            PointerMoved += OnPointerMoved;
            PointerReleased += OnPointerReleased;
            PointerCaptureLost += OnPointerGivenUp;
            PointerCanceled += OnPointerGivenUp;
            // Retained shapes keep the size they were drawn at, so a
            // window resized is a tile redrawn at its new room.
            SizeChanged += (_, _) => Redraw();
        }

        /// <summary>Drawn again now, the name the WPF surface was
        /// asked by.</summary>
        public void InvalidateVisual() => Redraw();

        public PanelTile Tile { get; set; }

        public string? Selected { get; set; }

        public bool IsDragging => _dragging is not null;

        /// <summary>The drag in hand, before it lands in the draft:
        /// where the hotspot already stands, and what the size bar
        /// reads while the corner handle moves. Null between drags,
        /// and cleared before a given-up drag is reported, so nobody
        /// reads a transform that was never applied.</summary>
        public ElementOffset? Live => _live;

        /// <summary>The phone's picture is on the surface: one landed,
        /// Windows decoded it, and it measured at least one element
        /// this kind of tile has. Anything less is the approximation,
        /// because a picture with no hotspots cannot be edited.</summary>
        public bool UsingPhone =>
            _phone is not null && _phoneImage is not null && PhoneElements().Count > 0;

        public IReadOnlyList<string> ElementIds => UsingPhone
            ? PhoneElements().Select(element => element.Id).ToList()
            : TilePreview.Elements(new Rect(0, 0, 400, 240), Tile, _settings).Keys.ToList();

        /// <summary>The phone's tile and its picture, or neither. An
        /// element the new picture does not hold is no longer
        /// selected, rather than a chip that is not there.</summary>
        public void SetPhonePreview(EditorRenderedTile? tile, ImageSource? image)
        {
            _phone = tile;
            _phoneImage = image;
            if (Selected is not null && !ElementIds.Contains(Selected))
            {
                Selected = null;
            }

            InvalidateVisual();
        }

        // The measured elements this kind of tile really has, in the
        // contract's order, with a size a mouse can land on. An id the
        // contract never named is not a hotspot here.
        private IReadOnlyList<EditorRenderElement> PhoneElements() =>
            _phone is null
                ? []
                : PanelLayoutRules.ElementsFor(Tile.Kind)
                    .Select(id => _phone.Elements.FirstOrDefault(element => element.Id == id))
                    .Where(element => element is { Width: > 0, Height: > 0 })
                    .Select(element => element!)
                    .ToList();

        public event EventHandler<ElementOffset>? ElementMoved;

        public event EventHandler<string?>? SelectionChanged;

        /// <summary>The live transform moved, or stopped being one:
        /// every mouse move of a drag, a mouse-up that changed
        /// nothing, and a drag whose capture was lost. A mouse-up
        /// that landed is <see cref="ElementMoved"/> instead, whose
        /// Refresh reads the same numbers from the draft.</summary>
        public event EventHandler? LiveTransformChanged;

        private Rect Bounds()
        {
            // The phone picture at its own aspect, never stretched to
            // the grid's: cells are not square on a real phone, and a
            // tile squeezed to them would be a replica again. The
            // approximation keeps the grid's shape, bounded.
            var aspect = UsingPhone && PhoneAspect() is { } phone
                ? phone
                : Math.Clamp((double)Tile.Rect.Width / Tile.Rect.Height, 0.5, 4.0);
            var availableWidth = Math.Max(60, ActualWidth - 24);
            var availableHeight = Math.Max(60, ActualHeight - 24);
            var width = Math.Min(availableWidth, availableHeight * aspect);
            var height = width / aspect;
            return new Rect((ActualWidth - width) / 2, (ActualHeight - height) / 2, width, height);
        }

        /// <summary>The phone picture's own shape: its decoded pixels
        /// where they have landed, and the size the phone measured
        /// where they have not yet, so the tile never jumps shape
        /// when the decode finishes.</summary>
        private double? PhoneAspect() =>
            _phoneImage is BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } picture
                ? (double)picture.PixelWidth / picture.PixelHeight
                : _phone is { WidthPx: > 0, HeightPx: > 0 } measured
                    ? (double)measured.WidthPx / measured.HeightPx
                    : null;

        /// <summary>Each measured element where the draft puts it: the
        /// bounds the phone measured, shifted by how far the draft —
        /// or the drag in hand — has moved the element since that
        /// picture was made. The picture itself catches up when the
        /// new render lands; the hotspot never lags the mouse.</summary>
        private Dictionary<string, Rect> PhoneRects(Rect bounds)
        {
            var rects = new Dictionary<string, Rect>(StringComparer.Ordinal);
            foreach (var element in PhoneElements())
            {
                var rendered = RenderedOffset(element.Id);
                var effective = _live?.Id == element.Id
                    ? _live
                    : PanelLayoutRules.OffsetOf(Tile, element.Id);
                rects[element.Id] = new Rect(
                    bounds.X + (element.X + effective.X - rendered.X) / 1000.0 * bounds.Width,
                    bounds.Y + (element.Y + effective.Y - rendered.Y) / 1000.0 * bounds.Height,
                    // An absolute size is its own box, whatever picture
                    // is underneath: its grid cells over this tile's.
                    // A legacy size is the measured bounds taken from
                    // the scale baked into the picture to the scale
                    // asked for now — where the picture was made with an
                    // absolute size the draft no longer has, that is
                    // the interim hotspot until the fresh render the
                    // status line is already waiting for lands, because
                    // a natural size cannot be read back out of an
                    // absolute box.
                    effective.WidthCellsCenti is { } widthCenti && Tile.Rect.Width > 0
                        ? bounds.Width * (widthCenti / 100.0) / Tile.Rect.Width
                        : element.Width / 1000.0 * bounds.Width
                            * effective.ScaleX / Math.Max(1, rendered.ScaleX),
                    effective.HeightCellsCenti is { } heightCenti && Tile.Rect.Height > 0
                        ? bounds.Height * (heightCenti / 100.0) / Tile.Rect.Height
                        : element.Height / 1000.0 * bounds.Height
                            * effective.ScaleY / Math.Max(1, rendered.ScaleY));
            }

            return rects;
        }

        private ElementOffset RenderedOffset(string id) =>
            _phone?.RenderedOffsets.FirstOrDefault(offset => offset.Id == id)
            ?? new ElementOffset(id, 0, 0);

        /// <summary>One element's current outer box in hundredths of
        /// a grid cell: the stored absolute pair where it has one,
        /// otherwise the rectangle this surface really puts it in —
        /// phone-measured or approximate — turned into the tile's
        /// cells. Computed fresh, never from the last render's
        /// rectangles, so a readout after an undo or a reset is the
        /// draft's size and not the picture's leavings.</summary>
        public (int Width, int Height) SizeCenti(string id, ElementOffset offset)
        {
            if (offset.WidthCellsCenti is { } width
                && offset.HeightCellsCenti is { } height)
            {
                return (width, height);
            }

            var bounds = _bounds.Width > 0 ? _bounds : Bounds();
            var rects = UsingPhone
                ? PhoneRects(bounds)
                : TilePreview.Elements(bounds, Tile, _settings).ToDictionary(
                    pair => pair.Key, pair => pair.Value);
            return rects.TryGetValue(id, out var rect)
                ? (ElementSize.CellsCentiFromDrawn(
                        rect.Width, bounds.Width, Tile.Rect.Width,
                        PanelLayoutRules.MaxElementWidthCellsCenti),
                    ElementSize.CellsCentiFromDrawn(
                        rect.Height, bounds.Height, Tile.Rect.Height,
                        PanelLayoutRules.MaxElementHeightCellsCenti))
                : (PanelLayoutRules.MinElementCellsCenti,
                    PanelLayoutRules.MinElementCellsCenti);
        }

        /// <summary>One element's top-left in hundredths of a layout
        /// cell from the tile's top-left: its default place — the
        /// phone's measured bounds where its picture landed, the
        /// approximation's own where it has not — plus the offset in
        /// hand, so a drag reads live and a draft reads exact.</summary>
        public (int X, int Y)? PositionCenti(string id, ElementOffset offset)
        {
            if (_bounds.Width <= 0)
            {
                _bounds = Bounds();
            }

            return DefaultRect(id) is { } basis
                ? (EditorCoordinates.CoordinateCentiFromDrawn(
                        basis.X - _bounds.X + offset.X / 1000.0 * _bounds.Width,
                        _bounds.Width, Tile.Rect.Width),
                    EditorCoordinates.CoordinateCentiFromDrawn(
                        basis.Y - _bounds.Y + offset.Y / 1000.0 * _bounds.Height,
                        _bounds.Height, Tile.Rect.Height))
                : null;
        }

        /// <summary>The stored offset for a typed X/Y, or null where
        /// the ±900 permille contract or the keep-a-piece-in-reach
        /// bound would have to clamp it — typed input is refused,
        /// never quietly moved. Size and scales ride along whole.</summary>
        public ElementOffset? OffsetForPosition(string id, int xCenti, int yCenti)
        {
            if (_bounds.Width <= 0)
            {
                _bounds = Bounds();
            }

            if (DefaultRect(id) is not { } basis
                || EditorCoordinates.OffsetPermilleFor(xCenti,
                    (basis.X - _bounds.X) / _bounds.Width * 1000.0,
                    Tile.Rect.Width) is not { } x
                || EditorCoordinates.OffsetPermilleFor(yCenti,
                    (basis.Y - _bounds.Y) / _bounds.Height * 1000.0,
                    Tile.Rect.Height) is not { } y)
            {
                return null;
            }

            var bounded = Bounded(id, x, y);
            return bounded.X == x && bounded.Y == y ? bounded : null;
        }

        private void Redraw()
        {
            var drawing = _drawing;
            drawing.Clear();
            if (ActualWidth < 60 || ActualHeight < 60)
            {
                return;
            }

            _bounds = Bounds();
            if (UsingPhone)
            {
                drawing.DrawImage(_phoneImage!, _bounds);
                _elements = PhoneRects(_bounds);
                if (Selected is { } selected
                    && _elements.TryGetValue(selected, out var hotspot))
                {
                    var accent = LayoutCanvas.Colour(Tile.Config.ThemeAccent,
                        LayoutCanvas.Colour(
                            PanelConfigRules.EffectiveAccent(_settings), DeckUi.BlueBrush.Color));
                    drawing.DrawRoundedRectangle(
                        DeckUi.BrushFor(Color.FromArgb(36, accent.R, accent.G, accent.B)),
                        new DeckPen(DeckUi.BrushFor(accent), 1.5), hotspot, 8, 8);
                }

                DrawHandle(drawing);
                return;
            }

            var shown = _live is { } live
                ? Tile with
                {
                    Config = PanelLayoutRules.WithTransform(
                        Tile.Kind, Tile.Config, live),
                }
                : Tile;
            _elements = TilePreview.Draw(drawing, _bounds, shown, _settings,
                _icons, highlight: Selected);
            DrawHandle(drawing);
        }

        /// <summary>The selected element's resize handle: a clear
        /// square on its bottom-right corner, in the accent, over
        /// whichever picture is on the surface. Only the selected or
        /// last-touched element wears one, so a tile of thirteen
        /// elements is not a tile of thirteen handles.</summary>
        private void DrawHandle(DeckDrawing drawing)
        {
            if (HandleRect() is not { } handle)
            {
                return;
            }

            var accent = LayoutCanvas.Colour(Tile.Config.ThemeAccent,
                LayoutCanvas.Colour(
                    PanelConfigRules.EffectiveAccent(_settings), DeckUi.BlueBrush.Color));
            drawing.DrawRoundedRectangle(
                DeckUi.BrushFor(accent),
                new DeckPen(DeckUi.BrushFor(Color.FromArgb(255, 255, 255, 255)), 2),
                handle, 5, 5);
        }

        private Rect? HandleRect() =>
            Selected is { } id && _elements.TryGetValue(id, out var rect)
                ? new Rect(rect.Right - 12, rect.Bottom - 12, 24, 24)
                : null;

        private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var current = e.GetCurrentPoint(this);
            if (!current.Properties.IsLeftButtonPressed || _dragging is not null)
            {
                return;
            }

            // The surface takes the keyboard with the pointer, so the
            // arrows after a drag nudge the element rather than
            // walking a size field's cursor.
            _ = Focus(FocusState.Pointer);
            var point = current.Position;
            // The resize handle before everything: it sits on the
            // selected element's corner, inside its own rectangle.
            _resizing = HandleRect() is { } handle
                && new Rect(handle.X - 8, handle.Y - 8,
                    handle.Width + 16, handle.Height + 16).Contains(point);
            // The selected element first, so a chip-picked element under
            // another can still be dragged; then the topmost drawn.
            var hit = _resizing
                ? Selected
                : Selected is { } selected
                && _elements.TryGetValue(selected, out var rect) && rect.Contains(point)
                    ? selected
                    : _elements.Reverse()
                        .FirstOrDefault(pair => pair.Value.Contains(point)).Key;
            if (hit is null)
            {
                return;
            }

            Selected = hit;
            _dragging = hit;
            _grab = point;
            _start = PanelLayoutRules.OffsetOf(Tile, hit);
            _dragRect = _elements.GetValueOrDefault(hit);
            _live = null;
            _pointerId = e.Pointer.PointerId;
            // Captured by the canvas itself, never by a shape in it:
            // the shapes are rebuilt under the drag on every move,
            // and the capture must not go with them.
            _ = CapturePointer(e.Pointer);
            SelectionChanged?.Invoke(this, hit);
            e.Handled = true;
        }

        private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(this).Position;
            if (_dragging is not { } id || _bounds.Width <= 0)
            {
                ProtectedCursor = HandleRect() is { } handle && handle.Contains(point)
                    ? ResizeCursor
                    : _elements.Values.Any(r => r.Contains(point))
                        ? MoveCursor
                        : ArrowCursor;
                return;
            }

            if (e.Pointer.PointerId != _pointerId)
            {
                return;
            }

            var before = _live;
            if (_resizing)
            {
                // The corner follows the mouse, and the box it makes
                // is stored as what it is: absolute grid cells,
                // clamped to the page as a drag may be, with the
                // legacy scales reset. The place does not move, and
                // the same drag in a bigger tile stores the same size
                // where the box on the grid is the same.
                _live = _start with
                {
                    ScaleX = PanelLayoutRules.DefaultElementScalePermille,
                    ScaleY = PanelLayoutRules.DefaultElementScalePermille,
                    WidthCellsCenti = ElementSize.CellsCentiFromDrawn(
                        _dragRect.Width + point.X - _grab.X,
                        _bounds.Width, Tile.Rect.Width,
                        PanelLayoutRules.MaxElementWidthCellsCenti),
                    HeightCellsCenti = ElementSize.CellsCentiFromDrawn(
                        _dragRect.Height + point.Y - _grab.Y,
                        _bounds.Height, Tile.Rect.Height,
                        PanelLayoutRules.MaxElementHeightCellsCenti),
                };
            }
            else
            {
                var x = _start.X
                    + (int)Math.Round((point.X - _grab.X) / _bounds.Width * 1000);
                var y = _start.Y
                    + (int)Math.Round((point.Y - _grab.Y) / _bounds.Height * 1000);
                _live = Bounded(id, x, y);
            }

            if (_live == before)
            {
                return; // the same permille: no redraw for a mouse inside it
            }

            InvalidateVisual();
            LiveTransformChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (_dragging is null || e.Pointer.PointerId != _pointerId
                || e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                // Not this drag's pointer, or another button of it
                // coming up while the one that grabbed is still down.
                return;
            }

            var live = _live;
            _dragging = null;
            _live = null;
            _resizing = false;
            _pointerId = null;
            ReleasePointerCapture(e.Pointer);

            if (live is not null && live != _start)
            {
                ElementMoved?.Invoke(this, live);
            }
            else
            {
                // A click, or a drag brought back to exactly where it
                // began: the readout is the draft's again either way.
                LiveTransformChanged?.Invoke(this, EventArgs.Empty);
            }

            InvalidateVisual();
        }

        /// <summary>Capture lost, or the pointer cancelled under the
        /// drag: the drag is given up whole, nothing applied.</summary>
        private void OnPointerGivenUp(object sender, PointerRoutedEventArgs e)
        {
            if (_dragging is null && _live is null)
            {
                // The pointer-up above already ended this drag and
                // reported it; releasing capture is what led here.
                return;
            }

            _dragging = null;
            _live = null;
            _resizing = false;
            _pointerId = null;
            InvalidateVisual();
            LiveTransformChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>One element at its default place, in whichever
        /// geometry is on the surface: the phone's measured bounds
        /// with the offset baked into them taken back out, or the
        /// approximation's own.</summary>
        private Rect? DefaultRect(string id)
        {
            if (UsingPhone)
            {
                if (PhoneElements().FirstOrDefault(element => element.Id == id)
                    is not { } element)
                {
                    return null;
                }

                var rendered = RenderedOffset(id);
                return new Rect(
                    _bounds.X + (element.X - rendered.X) / 1000.0 * _bounds.Width,
                    _bounds.Y + (element.Y - rendered.Y) / 1000.0 * _bounds.Height,
                    // Unscaled: the measured bounds carry the scale
                    // baked into the picture, and a resize is measured
                    // against the element's own default size.
                    element.Width / 1000.0 * _bounds.Width
                        * 1000.0 / Math.Max(1, rendered.ScaleX),
                    element.Height / 1000.0 * _bounds.Height
                        * 1000.0 / Math.Max(1, rendered.ScaleY));
            }

            var defaults = TilePreview.Elements(_bounds,
                Tile with { Config = Tile.Config with { ElementOffsets = [] } }, _settings);
            return defaults.TryGetValue(id, out var rect) ? rect : null;
        }

        /// <summary>An offset inside the contract and with a piece of
        /// the element always inside the tile, so nothing can be
        /// dragged out of reach.</summary>
        private ElementOffset Bounded(string id, int x, int y)
        {
            x = Math.Clamp(x, -PanelLayoutRules.MaxElementOffsetPermille,
                PanelLayoutRules.MaxElementOffsetPermille);
            y = Math.Clamp(y, -PanelLayoutRules.MaxElementOffsetPermille,
                PanelLayoutRules.MaxElementOffsetPermille);
            var current = PanelLayoutRules.OffsetOf(Tile, id);
            if (DefaultRect(id) is not { } basis)
            {
                return current with { X = x, Y = y };
            }

            var rect = new Rect(basis.X, basis.Y,
                current.WidthCellsCenti is { } widthCenti && Tile.Rect.Width > 0
                    ? _bounds.Width * (widthCenti / 100.0) / Tile.Rect.Width
                    : basis.Width * current.ScaleX / 1000.0,
                current.HeightCellsCenti is { } heightCenti && Tile.Rect.Height > 0
                    ? _bounds.Height * (heightCenti / 100.0) / Tile.Rect.Height
                    : basis.Height * current.ScaleY / 1000.0);

            const double keep = 14;
            var minX = (_bounds.X + keep - rect.Right) / _bounds.Width * 1000;
            var maxX = (_bounds.Right - keep - rect.X) / _bounds.Width * 1000;
            var minY = (_bounds.Y + keep - rect.Bottom) / _bounds.Height * 1000;
            var maxY = (_bounds.Bottom - keep - rect.Y) / _bounds.Height * 1000;
            return current with
            {
                X = (int)Math.Round(Math.Clamp(x, Math.Min(minX, maxX), Math.Max(minX, maxX))),
                Y = (int)Math.Round(Math.Clamp(y, Math.Min(minY, maxY), Math.Max(minY, maxY))),
            };
        }
    }
}
