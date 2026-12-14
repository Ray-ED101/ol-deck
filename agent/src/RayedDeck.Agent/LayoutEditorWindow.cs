using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The PC layout editor: a paired phone's panel on the big screen, with
/// the mouse. It edits the document the phone last synced — or the PC
/// edit still queued for it, said plainly — and Save queues a pending
/// revision the phone applies when it next syncs. An offline phone is no
/// obstacle and no pretence: the status line says the edit is queued.
///
/// The three columns are the work: pages and a tile library in sections
/// (Cards, Actions, Stats, PC apps, Commands, Notes — one on screen at a
/// time, not v0.5's one scroll box), the phone itself
/// (<see cref="LayoutCanvas"/>, the same engine as the phone editor), and
/// an inspector for the selected card or the deck's appearance and
/// settings. PC apps are chosen, renamed and removed in their section
/// here, and custom hotkey commands are made in theirs; the main window
/// only points at this one. Everything the document carries can be
/// edited except the two things that are the phone's alone: a
/// phone-picked logo's picture, which never leaves the phone (its tile
/// shows a labelled placeholder and the id rides through untouched,
/// though it can be removed from the tile), and picking a new logo.
///
/// WPF, built in code, after the WinForms editor's real-device verdict:
/// blank tab labels, dialog buttons below their own window, outdated
/// dropdowns and scrollbars, small low-contrast words. The layout is the
/// framework's now — a wrapping header, three grid columns with
/// splitters, scrolling library and inspector, a status line that wraps,
/// no fixed text heights anywhere, and every measurement in
/// device-independent units, so display scaling cannot clip a box the
/// way hand-scaled pixels did. The tabs are plain labelled toggle
/// buttons, because a label that is a button's own words cannot go
/// missing in a template.
///
/// The v0.5 accent crash still shapes the machinery: rebuilds are
/// deferred through <see cref="DeferredRebuild"/> and the dispatcher, so
/// no control is ever replaced inside its own event, and a colour chosen
/// in the inspector updates its field in place.
///
/// A save based on a panel that is no longer current — the phone synced
/// meanwhile, or another edit is waiting — asks: reload the latest,
/// overwrite it with this draft, or cancel. Nothing is overwritten
/// quietly in either direction, and the store's revision rules are the
/// backstop.
/// </summary>
internal sealed class LayoutEditorWindow : Window
{
    private readonly AgentServer _server;
    private readonly List<PairedDeviceInfo> _devices;
    private readonly IReadOnlyList<string> _drives;
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.Ordinal);
    private readonly List<PanelConfigDocument> _undoStack = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DeferredRebuild _rebuild = new();
    private LayoutCanvas _canvas = null!;
    private ScrollViewer _libraryScroll = null!;
    private ScrollViewer _inspectorScroll = null!;
    private TextBlock _status = null!;
    private Button _undo = null!;
    private Button _addTile = null!;
    private readonly Dictionary<PanelPage, Button> _pageButtons = [];
    private readonly Dictionary<TileLibraryCategory, Button> _categoryButtons = [];
    private readonly List<(LibraryItem Item, Button Button)> _libraryButtons = [];
    private ComboBox? _devicePicker;
    private Button? _tileTab;
    private Button? _appearanceTab;
    private Button? _manageFirst;
    private Button? _manageSecond;
    private Guid _deviceId;
    private PanelConfigDocument _doc;
    private PanelConfigDocument _loaded;
    private long _loadedRevision;
    private string _loadedPending = string.Empty;
    private bool _loadedWasPending;
    private PanelPage _page = PanelPage.Home;
    private TileLibraryCategory _category = TileLibraryCategory.Cards;
    private LibraryItem? _librarySelection;
    private string? _selectedId;
    private bool _appearance;
    private string? _hint;
    private bool _switching;
    private int _hintTicks;

    public LayoutEditorWindow(AgentServer server, List<PairedDeviceInfo> devices)
    {
        _server = server;
        _devices = devices;
        _drives = ReadDrives();
        // The phone heard from most recently is the one on the desk.
        var device = devices.OrderByDescending(d => d.LastSeenAt ?? DateTimeOffset.MinValue).First();
        _deviceId = device.Id;
        (_doc, _loaded) = (null!, null!);
        LoadDevice();

        Title = "Edit layout — ol-DeckAgent";
        WpfUi.Apply(this);
        // Roomy by default, never larger than the work area it opens on,
        // and the minimum gives way too when the work area is smaller —
        // the columns scroll and the phone scales either way.
        WpfUi.FitToWorkArea(this, 1280, 800,
            WindowLayout.MinimumEditorWidth, WindowLayout.MinimumEditorHeight);
        Content = BuildWindow();

        Closing += (_, e) =>
        {
            if (Dirty && !WpfUi.Confirm(this, "Edit layout",
                    "This draft has changes that were not saved to the phone. "
                    + "Close and discard them?", "Discard changes", true))
            {
                e.Cancel = true;
            }
        };
        Closed += (_, _) => _timer.Stop();

        // The phone may connect, apply the queued edit or sync its own
        // while this is open; the status line keeps up.
        _timer.Tick += (_, _) =>
        {
            if (_hint is not null && ++_hintTicks >= 3)
            {
                _hint = null;
                _hintTicks = 0;
            }

            UpdateStatus();
        };
        _timer.Start();
        RefreshAll();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // A text box or dropdown keeps its own Delete, Escape and undo.
        if (Keyboard.FocusedElement is not (TextBoxBase or ComboBox))
        {
            if (e.Key == Key.Delete && _selectedId is not null)
            {
                RemoveSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && _selectedId is not null)
            {
                _selectedId = null;
                RefreshCanvas();
                Schedule(UiRebuild.Inspector);
                e.Handled = true;
            }
            else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.Z)
            {
                Undo();
                e.Handled = true;
            }
        }

        base.OnPreviewKeyDown(e);
    }

    private bool Dirty =>
        PanelConfigCodec.ToJson(_doc).ToJsonString()
        != PanelConfigCodec.ToJson(_loaded).ToJsonString();

    private PairedDeviceInfo? Device =>
        _server.Tokens.Devices.FirstOrDefault(d => d.Id == _deviceId)
        ?? _devices.FirstOrDefault(d => d.Id == _deviceId);

    private PanelTile? Selected =>
        _selectedId is null ? null : _doc.Layout.Page(_page).Tile(_selectedId);

    private static IReadOnlyList<string> ReadDrives()
    {
        try
        {
            return WindowsSystem.Disks().Select(disk => disk.Name).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The draft a device starts from: the queued PC edit when one
    /// is waiting, so it can be amended rather than redone, otherwise the
    /// panel the phone last synced.</summary>
    private void LoadDevice()
    {
        var state = _server.PanelConfigs.Get(_deviceId);
        _loadedRevision = state.Revision;
        _loadedPending = PendingFingerprint(state);
        _loadedWasPending = state.PendingConfig is not null;
        _doc = state.PendingConfig ?? state.Config!;
        _loaded = _doc;
        _selectedId = null;
        _undoStack.Clear();
    }

    private static string PendingFingerprint(PanelConfigState state) =>
        state.PendingConfig is null
            ? string.Empty
            : $"{state.PendingRevision}:{PanelConfigCodec.ToJson(state.PendingConfig).ToJsonString()}";

    // -- deferred rebuilds -------------------------------------------------

    /// <summary>
    /// Marks parts of the window stale and rebuilds them once the event
    /// that asked has returned. Never synchronously from a control's own
    /// event: that is what replaced the accent combo mid-change in v0.5.
    /// Before the window is loaded there is no event to be inside, so the
    /// first build is direct.
    /// </summary>
    private void Schedule(UiRebuild parts)
    {
        if (parts == UiRebuild.None)
        {
            return;
        }

        if (!IsLoaded)
        {
            _rebuild.Request(parts);
            FlushRebuild();
            return;
        }

        if (_rebuild.Request(parts))
        {
            Dispatcher.BeginInvoke(FlushRebuild);
        }
    }

    private void FlushRebuild()
    {
        var parts = _rebuild.Take();
        if (parts.HasFlag(UiRebuild.Library))
        {
            RebuildLibrary();
        }

        if (parts.HasFlag(UiRebuild.Inspector))
        {
            RebuildInspector();
        }
    }

    // -- the window's bones ------------------------------------------------

    private UIElement BuildWindow()
    {
        _canvas = new LayoutCanvas();
        _libraryScroll = WpfUi.Scroll(new StackPanel());
        _inspectorScroll = WpfUi.Scroll(new StackPanel());
        _status = WpfUi.Text(string.Empty, 14, false, WpfUi.MutedBrush);
        _undo = WpfUi.Button("Undo");
        _undo.Click += (_, _) => Undo();

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var toolbar = Toolbar();
        var columns = Columns();
        var status = new Border
        {
            BorderBrush = WpfUi.BorderBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = _status,
            Padding = new Thickness(18, 10, 18, 12),
        };
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(columns, 1);
        Grid.SetRow(status, 2);
        root.Children.Add(toolbar);
        root.Children.Add(columns);
        root.Children.Add(status);

        _canvas.IconFor = IconFor;
        _canvas.SelectionChanged += (_, id) =>
        {
            _selectedId = id;
            _appearance = false;
            RefreshTabs();
            Schedule(UiRebuild.Inspector);
        };
        _canvas.LayoutCommitted += (_, layout) =>
            Change(_doc with { Layout = _doc.Layout.WithPage(_page, layout) },
                rebuild: true);
        _canvas.HintChanged += (_, hint) =>
        {
            _hint = hint;
            _hintTicks = 0;
            UpdateStatus();
        };
        return root;
    }

    /// <summary>The header wraps rather than clips: in a narrow window the
    /// actions take a second line instead of falling off the edge.</summary>
    private UIElement Toolbar()
    {
        var bar = new WrapPanel { Margin = new Thickness(18, 14, 18, 8) };
        var title = WpfUi.Text("Edit layout", 24, true);
        title.Margin = new Thickness(0, 0, 18, 6);
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        if (_devices.Count > 1)
        {
            _devicePicker = WpfUi.Combo();
            _devicePicker.Width = 240;
            _devicePicker.Margin = new Thickness(0, 0, 12, 6);
            _devicePicker.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_devicePicker, "Phone");
            _devicePicker.ItemsSource =
                _devices.Select(d => new Choice(d.Id.ToString(), d.Name)).ToList();
            _devicePicker.SelectedIndex = _devices.FindIndex(d => d.Id == _deviceId);
            _devicePicker.ToolTip = Device?.Name;
            _devicePicker.SelectionChanged += (_, _) => SwitchDevice();
            bar.Children.Add(_devicePicker);
        }
        else
        {
            var name = WpfUi.Text(Device?.Name ?? "Phone", 16, false, WpfUi.MutedBrush);
            name.Margin = new Thickness(0, 0, 18, 6);
            name.MaxWidth = 280;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            name.ToolTip = Device?.Name;
            name.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(name);
        }

        var reset = WpfUi.Button("Reset page");
        reset.ToolTip = "Reset this page to the shipped defaults";
        reset.Click += (_, _) => ResetPage();
        var revert = WpfUi.Button("Revert draft");
        revert.Click += (_, _) => Change(_loaded, rebuild: true);
        var save = WpfUi.Button("Save to phone", true);
        save.Click += (_, _) => Save();
        foreach (var button in new[] { _undo, reset, revert, save })
        {
            button.Margin = new Thickness(8, 0, 0, 6);
            button.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(button);
        }

        return bar;
    }

    private UIElement Columns()
    {
        var grid = new Grid();
        // The library and inspector keep comfortable widths the splitters
        // can trade; the phone takes whatever is left and scales to it.
        var library = new ColumnDefinition { Width = new GridLength(284), MaxWidth = 400 };
        var canvas = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var inspector = new ColumnDefinition { Width = new GridLength(344), MaxWidth = 480 };
        grid.ColumnDefinitions.Add(library);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(canvas);
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(inspector);
        // Fixed comfortable widths would push the inspector off a small
        // or heavily scaled display, so every window resize re-answers
        // the columns from the real width (Core, tested); a splitter
        // drag stands until the next resize.
        grid.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width <= 0)
            {
                return;
            }

            var (leftWidth, _, rightWidth) = WindowLayout.EditorColumns(e.NewSize.Width);
            library.Width = new GridLength(leftWidth);
            inspector.Width = new GridLength(rightWidth);
        };

        var left = LeftColumn();
        var right = RightColumn();
        Grid.SetColumn(left, 0);
        Grid.SetColumn(_canvas, 2);
        Grid.SetColumn(right, 4);
        grid.Children.Add(left);
        grid.Children.Add(Splitter(1));
        grid.Children.Add(_canvas);
        grid.Children.Add(Splitter(3));
        grid.Children.Add(right);
        return grid;
    }

    private static GridSplitter Splitter(int column)
    {
        var splitter = new GridSplitter
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            VerticalAlignment = VerticalAlignment.Stretch,
            Width = 8,
        };
        Grid.SetColumn(splitter, column);
        return splitter;
    }

    private UIElement LeftColumn()
    {
        var panel = new Grid { Margin = new Thickness(18, 2, 6, 14) };
        foreach (var height in new[]
                 {
                     GridLength.Auto, GridLength.Auto, GridLength.Auto, GridLength.Auto,
                     new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto,
                 })
        {
            panel.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        _addTile = WpfUi.Button("Add tile", true);
        _addTile.Margin = new Thickness(0, 12, 0, 4);
        _addTile.Click += (_, _) => AddSelectedTile();
        var rows = new UIElement[]
        {
            Caption("PAGE"),
            PageRow(),
            Caption("ADD A TILE"),
            CategoryChips(),
            _libraryScroll,
            _addTile,
            Small("Drag a card to move or trade places; drag its corner dot to resize. "
                + "The preview shows shapes, words and colours — not live values."),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            panel.Children.Add(rows[i]);
        }

        return panel;
    }

    /// <summary>The three pages. On the real PC the third button of an
    /// equal-thirds row wrapped "Controls" into "Control" over a lone
    /// "s", so that button says "Control" (Core owns which place says
    /// what), its words never wrap, its side padding is a tighter 12
    /// than the template's 16, and the row itself wraps whole buttons
    /// instead: at the editor's minimum the three 80-wide buttons fit
    /// the library column with room to spare, and a column squeezed
    /// narrower than that — a small display, a dragged splitter — puts
    /// a button on the next line whole rather than clipping or
    /// splitting its label.</summary>
    private UIElement PageRow()
    {
        var row = new WrapPanel();
        foreach (var page in new[] { PanelPage.System, PanelPage.Home, PanelPage.Controls })
        {
            var chosen = page;
            var button = EditorUi.Toggle(EditorPages.SelectorLabel(page), singleLine: true);
            button.MinWidth = 80;
            button.Padding = new Thickness(12, 10, 12, 10);
            button.Margin = new Thickness(0, 0, page == PanelPage.Controls ? 0 : 8, 6);
            button.Click += (_, _) =>
            {
                _page = chosen;
                _selectedId = null;
                _hint = null;
                RefreshAll();
            };
            _pageButtons[page] = button;
            row.Children.Add(button);
        }

        return row;
    }

    /// <summary>The library's sections, all six in sight as chips that
    /// wrap to the column's width. One section's tiles are below; nothing
    /// is one long list any more.</summary>
    private UIElement CategoryChips()
    {
        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var category in TileLibrary.Categories)
        {
            var chosen = category;
            var button = EditorUi.Toggle(TileLibrary.Label(category));
            button.Margin = new Thickness(0, 0, 8, 8);
            button.Padding = new Thickness(16, 9, 16, 9);
            button.Click += (_, _) =>
            {
                _category = chosen;
                _librarySelection = null;
                RefreshTabs();
                Schedule(UiRebuild.Library);
            };
            _categoryButtons[category] = button;
            chips.Children.Add(button);
        }

        return chips;
    }

    private UIElement RightColumn()
    {
        var panel = new Grid { Margin = new Thickness(6, 2, 18, 14) };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition
        { Height = new GridLength(1, GridUnitType.Star) });

        // Two labelled toggle buttons, not a tab control: the words are
        // the buttons' own, they wrap if the column is squeezed, and no
        // template can leave them blank the way v0.5's tabs were.
        var tabs = new Grid { Margin = new Thickness(0, 6, 0, 10) };
        tabs.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(38, GridUnitType.Star) });
        tabs.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(62, GridUnitType.Star) });
        _tileTab = EditorUi.Toggle("Tile");
        _tileTab.Margin = new Thickness(0, 0, 4, 0);
        _tileTab.Click += (_, _) =>
        {
            _appearance = false;
            RefreshTabs();
            Schedule(UiRebuild.Inspector);
        };
        _appearanceTab = EditorUi.Toggle("Appearance & deck");
        _appearanceTab.Margin = new Thickness(4, 0, 0, 0);
        _appearanceTab.Click += (_, _) =>
        {
            _appearance = true;
            RefreshTabs();
            Schedule(UiRebuild.Inspector);
        };
        Grid.SetColumn(_tileTab, 0);
        Grid.SetColumn(_appearanceTab, 1);
        tabs.Children.Add(_tileTab);
        tabs.Children.Add(_appearanceTab);
        Grid.SetRow(tabs, 0);
        Grid.SetRow(_inspectorScroll, 1);
        panel.Children.Add(tabs);
        panel.Children.Add(_inspectorScroll);
        return panel;
    }

    /// <summary>What is in force, said by the buttons themselves.</summary>
    private void RefreshTabs()
    {
        if (_tileTab is not null && _appearanceTab is not null)
        {
            EditorUi.PaintToggle(_tileTab, !_appearance, filled: true);
            EditorUi.PaintToggle(_appearanceTab, _appearance, filled: true);
        }

        foreach (var (page, button) in _pageButtons)
        {
            EditorUi.PaintToggle(button, page == _page, filled: true);
        }

        foreach (var (category, button) in _categoryButtons)
        {
            EditorUi.PaintToggle(button, category == _category, filled: false);
        }
    }

    // -- state -------------------------------------------------------------

    private void RefreshAll()
    {
        RefreshTabs();
        RefreshCanvas();
        Schedule(UiRebuild.Library | UiRebuild.Inspector);
        UpdateStatus();
    }

    private void RefreshCanvas()
    {
        _canvas.Page = _doc.Layout.Page(_page);
        _canvas.Settings = _doc.Settings;
        _canvas.DeckName = _doc.Name;
        _canvas.PageName = EditorPages.Name(_page);
        _canvas.SelectedId = _selectedId;
        _canvas.InvalidateVisual();
        _undo.IsEnabled = _undoStack.Count > 0;
    }

    /// <summary>One undoable change. Text fields apply as they are typed
    /// and hand their snapshot over on the way out, so undo is a field at a
    /// time rather than a keystroke at a time. Rebuilds are scheduled,
    /// never run here, whatever event called this.</summary>
    private void Change(PanelConfigDocument next, bool rebuild = false)
    {
        if (PanelConfigCodec.ToJson(next).ToJsonString()
            == PanelConfigCodec.ToJson(_doc).ToJsonString())
        {
            return;
        }

        PushUndo(_doc);
        _doc = next;
        if (_selectedId is not null && Selected is null)
        {
            _selectedId = null;
        }

        RefreshCanvas();
        Schedule(rebuild ? UiRebuild.Library | UiRebuild.Inspector : UiRebuild.Library);
        UpdateStatus();
    }

    private void PushUndo(PanelConfigDocument snapshot)
    {
        _undoStack.Add(snapshot);
        if (_undoStack.Count > 60)
        {
            _undoStack.RemoveAt(0);
        }

        _undo.IsEnabled = true;
    }

    private void Undo()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        _doc = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        if (_selectedId is not null && Selected is null)
        {
            _selectedId = null;
        }

        _hint = null;
        RefreshAll();
    }

    private void ResetPage()
    {
        var defaults = PanelLayoutRules.Defaults(
            _doc.Settings.ControlIds, _doc.Settings.HomeShortcutIds);
        _selectedId = null;
        Change(_doc with { Layout = _doc.Layout.WithPage(_page, defaults.Page(_page)) },
            rebuild: true);
        _hint = $"{EditorPages.Name(_page)} is back to the shipped page. "
            + "Undo brings the draft back.";
        UpdateStatus();
    }

    private void RemoveSelected()
    {
        if (_selectedId is not { } id)
        {
            return;
        }

        _selectedId = null;
        Change(_doc with
        {
            Layout = _doc.Layout.WithPage(
                _page, PanelLayoutEngine.RemoveTile(_doc.Layout.Page(_page), id)),
        }, rebuild: true);
    }

    private PanelConfigDocument WithConfig(string id, TileConfig config) => _doc with
    {
        Layout = _doc.Layout.WithPage(_page, new PageLayout(_doc.Layout.Page(_page).Tiles
            .Select(tile => tile.Id == id ? tile with { Config = config } : tile).ToList())),
    };

    private void SwitchDevice()
    {
        if (_switching || _devicePicker?.SelectedItem is not Choice choice
            || !Guid.TryParse(choice.Value, out var id) || id == _deviceId)
        {
            return;
        }

        if (Dirty && !WpfUi.Confirm(this, "Edit layout",
                "This draft has unsaved changes. Switch phone and discard them?",
                "Discard changes", true))
        {
            _switching = true;
            _devicePicker.SelectedIndex = _devices.FindIndex(d => d.Id == _deviceId);
            _switching = false;
            return;
        }

        _deviceId = id;
        _hint = null;
        _devicePicker.ToolTip = Device?.Name;
        LoadDevice();
        RefreshAll();
    }

    private ImageSource? IconFor(PanelTile tile)
    {
        if (tile.Kind != TileKind.PcApp || tile.Config.AppId is not { } id)
        {
            return null;
        }

        if (_icons.TryGetValue(id, out var cached))
        {
            return cached;
        }

        // A logo that will not decode is a tile without one.
        var image = WpfUi.ImageFromBytes(_server.CustomAppIconPng(id));
        _icons[id] = image;
        return image;
    }

    // -- library -----------------------------------------------------------

    /// <summary>One tile a section offers, with the app or command it
    /// names when the section can also manage those.</summary>
    private sealed record LibraryItem(
        string Key, string Title, string Detail, TileKind Kind, TileConfig Config,
        string? AppId = null, CommandDefinition? Command = null);

    private void RebuildLibrary()
    {
        var offset = _libraryScroll.VerticalOffset;
        _libraryButtons.Clear();
        _manageFirst = _manageSecond = null;
        var content = new StackPanel { Margin = new Thickness(0, 2, 10, 16) };
        switch (_category)
        {
            case TileLibraryCategory.PcApps:
                BuildPcApps(content);
                break;
            case TileLibraryCategory.Commands:
                BuildCommands(content);
                break;
            default:
                // Never empty: every section offers its whole catalogue
                // on every page, whatever is already placed.
                foreach (var item in LibraryItems())
                {
                    content.Children.Add(LibraryButton(item));
                }

                break;
        }

        // Keep the chosen tile chosen across a rebuild, or take the first.
        _librarySelection =
            _libraryButtons.FirstOrDefault(b => b.Item.Key == _librarySelection?.Key).Item
            ?? _libraryButtons.FirstOrDefault().Item;
        RefreshLibrarySelection();
        _libraryScroll.Content = content;
        RestoreScroll(_libraryScroll, offset);
    }

    /// <summary>A rebuilt column keeps its place: the offset is put back
    /// once the new content has been measured, or the scroll viewer would
    /// clamp it against a height it has not seen yet.</summary>
    private static void RestoreScroll(ScrollViewer scroll, double offset)
    {
        if (offset <= 0)
        {
            return;
        }

        scroll.Dispatcher.BeginInvoke(
            () => scroll.ScrollToVerticalOffset(offset), DispatcherPriority.Loaded);
    }

    /// <summary>One section's whole catalogue. Nothing here looks at
    /// the page: every built-in card is offered on every page however
    /// many of it are already placed, and adding a tile never takes
    /// its entry away — only a full grid refuses a placement, said at
    /// the add. The two card pairs that share a tile title are told
    /// apart by their catalogue labels alone.</summary>
    private IReadOnlyList<LibraryItem> LibraryItems() =>
        _category switch
        {
            TileLibraryCategory.Cards => PanelLayoutRules.BuiltInKinds
                .Select(kind =>
                {
                    var config = kind == TileKind.Shortcuts
                        ? new TileConfig { ShortcutIds = [.. _doc.Settings.HomeShortcutIds] }
                        : new TileConfig();
                    var shape = new PanelTile("library", kind,
                        new GridRect(0, 0, PanelLayoutRules.DefaultSize(kind).Width,
                            PanelLayoutRules.DefaultSize(kind).Height), config);
                    return new LibraryItem($"card:{kind}",
                        PanelLayoutRules.CatalogueLabel(kind),
                        PanelLayoutRules.DefaultSubtitle(shape), kind, config);
                })
                .ToList(),
            TileLibraryCategory.Actions => DeckActions.Catalogue
                .Select(action => new LibraryItem($"action:{action.Id}", action.Title,
                    action.Subtitle, TileKind.Action,
                    new TileConfig { ActionId = action.Id }))
                .ToList(),
            TileLibraryCategory.Stats =>
            [
                .. new[]
                    {
                        StatMetric.Cpu, StatMetric.Memory, StatMetric.Network, StatMetric.Ping,
                        StatMetric.Battery, StatMetric.Uptime,
                    }
                    .Select(metric => new LibraryItem($"stat:{metric}",
                        PanelLayoutRules.StatLabel(metric),
                        string.Join(", ", PanelLayoutRules.StatStyles(metric)),
                        TileKind.Stat,
                        new TileConfig { Stat = metric, Style = StatStyle.Number })),
                .. _drives.Select(drive => new LibraryItem($"drive:{drive}", $"Drive {drive}",
                    "Space used", TileKind.Stat,
                    new TileConfig
                    {
                        Stat = StatMetric.Drive, Style = StatStyle.Meter, Drive = drive,
                    })),
            ],
            TileLibraryCategory.Notes =>
            [
                new LibraryItem("note", "Note", "Your own words, up to 140 characters",
                    TileKind.Note, new TileConfig { Note = "New note" }),
            ],
            _ => [],
        };

    /// <summary>One offered tile: its name and what it is, both wrapping,
    /// so a long program or command name takes another line rather than
    /// being cut off. One click chooses it; two add it.</summary>
    private Button LibraryButton(LibraryItem item)
    {
        var words = new StackPanel();
        var title = WpfUi.Text(item.Title, 15, true);
        // The button style centres a button's own words; a library
        // entry reads from the left, said locally so it wins.
        title.TextAlignment = TextAlignment.Left;
        words.Children.Add(title);
        if (!string.IsNullOrWhiteSpace(item.Detail))
        {
            var detail = WpfUi.Text(item.Detail, 14, false, WpfUi.MutedBrush);
            detail.Margin = new Thickness(0, 3, 0, 0);
            detail.TextAlignment = TextAlignment.Left;
            words.Children.Add(detail);
        }

        var button = WpfUi.Button(item.Title);
        button.Content = words;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 4, 0, 4);
        button.Padding = new Thickness(14, 11, 14, 11);
        button.ToolTip = string.IsNullOrWhiteSpace(item.Detail)
            ? item.Title
            : $"{item.Title}\n{item.Detail}";
        AutomationProperties.SetName(button, item.Title);
        button.Click += (_, _) =>
        {
            _librarySelection = item;
            RefreshLibrarySelection();
        };
        button.MouseDoubleClick += (_, _) =>
        {
            _librarySelection = item;
            AddSelectedTile();
        };
        _libraryButtons.Add((item, button));
        return button;
    }

    private void RefreshLibrarySelection()
    {
        foreach (var (item, button) in _libraryButtons)
        {
            EditorUi.PaintToggle(button, item.Key == _librarySelection?.Key, filled: false);
        }

        _addTile.IsEnabled = _librarySelection is not null;
        var text = _librarySelection is { } chosen ? $"Add {chosen.Title}" : "Add tile";
        // A long name ellipsizes in the button; the whole of it is the
        // tooltip, and the chosen tile is lit in the list above.
        _addTile.Content = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };
        _addTile.ToolTip = text;
        AutomationProperties.SetName(_addTile, text);
        if (_manageFirst is not null && _manageSecond is not null)
        {
            var manageable = _category == TileLibraryCategory.PcApps
                ? _librarySelection?.AppId is not null
                : _librarySelection?.Command is { Kind: CommandRules.HotkeyKind };
            _manageFirst.IsEnabled = manageable;
            _manageSecond.IsEnabled = manageable;
        }
    }

    private UIElement ManageRow(string first, string second, Action onFirst, Action onSecond)
    {
        var row = new Grid { Margin = new Thickness(0, 12, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        _manageFirst = WpfUi.Button(first);
        _manageFirst.Margin = new Thickness(0, 0, 4, 0);
        _manageFirst.Click += (_, _) => onFirst();
        _manageSecond = WpfUi.Button(second, false, true);
        _manageSecond.Margin = new Thickness(4, 0, 0, 0);
        _manageSecond.Click += (_, _) => onSecond();
        Grid.SetColumn(_manageFirst, 0);
        Grid.SetColumn(_manageSecond, 1);
        row.Children.Add(_manageFirst);
        row.Children.Add(_manageSecond);
        return row;
    }

    /// <summary>PC apps, managed where their tiles are made. The agent
    /// window had this until v0.5.1 and now only points here.</summary>
    private void BuildPcApps(StackPanel content)
    {
        var add = WpfUi.Button("Add PC app…");
        add.Margin = new Thickness(0, 2, 0, 8);
        add.IsEnabled = _server.CustomApps.Apps.Count < CustomAppRules.MaxApps;
        add.Click += (_, _) =>
        {
            if (PcAppManager.Add(this, _server) is { } added)
            {
                _librarySelection = AppItem(added);
                Schedule(UiRebuild.Library);
            }
        };
        content.Children.Add(add);
        content.Children.Add(Small(
            "A program file only, opened with no arguments as you; the phone "
            + "sees its name and logo, never where it is. Scripts, shortcuts "
            + "and Store apps cannot be added."));
        if (_server.CustomApps.LoadWarning is { } warning)
        {
            content.Children.Add(Small(warning, WpfUi.AmberBrush));
        }

        if (_server.CustomApps.Apps.Count == 0)
        {
            content.Children.Add(Small("No PC apps yet. Add one above and its tile "
                + "carries the program's own logo."));
        }

        foreach (var app in _server.CustomApps.Apps)
        {
            content.Children.Add(LibraryButton(AppItem(app)));
        }

        content.Children.Add(ManageRow("Rename", "Remove",
            () =>
            {
                if (_librarySelection?.AppId is { } id
                    && PcAppManager.Rename(this, _server, id))
                {
                    Schedule(UiRebuild.Library | UiRebuild.Inspector);
                }
            },
            () =>
            {
                if (_librarySelection?.AppId is { } id
                    && PcAppManager.ConfirmRemove(this, _server, id))
                {
                    _librarySelection = null;
                    _icons.Remove(id);
                    Schedule(UiRebuild.Library | UiRebuild.Inspector);
                }
            }));
    }

    private static LibraryItem AppItem(CustomApp app) => new(
        $"app:{app.Id}", app.Label,
        // The file's name, so two similar labels can be told apart at
        // the PC. The folder it is in is shown nowhere.
        System.IO.Path.GetFileName(app.ExecutablePath),
        TileKind.PcApp,
        new TileConfig { AppId = app.Id, AppLabel = app.Label },
        AppId: app.Id);

    /// <summary>Windows shortcuts and the hotkeys made here. A tile sends
    /// the chord and says so; it never claims what Windows did with it.</summary>
    private void BuildCommands(StackPanel content)
    {
        var add = WpfUi.Button("New hotkey…");
        add.Margin = new Thickness(0, 2, 0, 8);
        add.IsEnabled = _server.Commands.Custom.Count < CommandRules.MaxCustomCommands;
        add.Click += (_, _) => NewHotkey();
        content.Children.Add(add);
        content.Children.Add(Small(
            "One shortcut per tile, made on this PC; the phone can only tap "
            + "the ones here. The Game Bar shortcuts need Game Bar enabled in "
            + "Windows settings, and recording needs a game or app window it "
            + "will record — a tile reports that the shortcut was sent, never "
            + "that a recording started."));
        if (_server.Commands.LoadWarning is { } warning)
        {
            content.Children.Add(Small(warning, WpfUi.AmberBrush));
        }

        content.Children.Add(Caption("WINDOWS"));
        foreach (var command in CommandRules.Builtins)
        {
            content.Children.Add(LibraryButton(CommandItem(command)));
        }

        content.Children.Add(Caption("YOUR HOTKEYS"));
        if (_server.Commands.Custom.Count == 0)
        {
            content.Children.Add(Small(
                "None yet. New hotkey makes one — a recorder's scene key, a "
                + "mute chord, anything one shortcut can say."));
        }

        foreach (var command in _server.Commands.Custom.Select(CommandRules.Definition))
        {
            content.Children.Add(LibraryButton(CommandItem(command)));
        }

        content.Children.Add(ManageRow("Edit hotkey", "Remove", EditHotkey, RemoveHotkey));
    }

    private static LibraryItem CommandItem(CommandDefinition command) => new(
        $"command:{command.Id}", command.Label, command.Detail, TileKind.Command,
        new TileConfig
        {
            CommandId = command.Id,
            CommandLabel = command.Label,
            CommandDetail = command.Detail,
            Icon = command.Icon,
        },
        Command: command);

    private void NewHotkey()
    {
        if (HotkeyDialog.Ask(this) is not { } chosen)
        {
            return;
        }

        string? problem;
        CustomCommand? added;
        try
        {
            problem = _server.Commands.TryAdd(
                chosen.Label, chosen.Modifiers, chosen.KeyId, chosen.Icon, out added);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CommandsSaveFailed();
            return;
        }

        if (problem is not null || added is null)
        {
            WpfUi.Message(this, "New hotkey", problem ?? "That command could not be made.");
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-added",
            $"count={_server.Commands.Custom.Count}");
        _librarySelection = CommandItem(CommandRules.Definition(added));
        Schedule(UiRebuild.Library);
    }

    private void EditHotkey()
    {
        if (_librarySelection?.Command is not { Kind: CommandRules.HotkeyKind } chosen
            || _server.Commands.Custom.FirstOrDefault(c => c.Id == chosen.Id) is not { } existing
            || HotkeyDialog.Ask(this, existing) is not { } edited)
        {
            return;
        }

        string? problem;
        try
        {
            problem = _server.Commands.TryUpdate(
                existing.Id, edited.Label, edited.Modifiers, edited.KeyId, edited.Icon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CommandsSaveFailed();
            return;
        }

        if (problem is not null)
        {
            WpfUi.Message(this, "Edit hotkey", problem);
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-edited",
            $"count={_server.Commands.Custom.Count}");
        var command = _server.Commands.Lookup(existing.Id).Command!;
        _librarySelection = CommandItem(command);
        // Tiles in this draft that name it read the new words; a title
        // the user overrode stays theirs. One undoable change, or none.
        var layout = _doc.Layout;
        foreach (var page in Enum.GetValues<PanelPage>())
        {
            layout = layout.WithPage(page, new PageLayout(layout.Page(page).Tiles
                .Select(tile => tile.Kind == TileKind.Command
                        && tile.Config.CommandId == command.Id
                    ? tile with
                    {
                        Config = tile.Config with
                        {
                            CommandLabel = command.Label,
                            CommandDetail = command.Detail,
                            Icon = command.Icon,
                        },
                    }
                    : tile)
                .ToList()));
        }

        Change(_doc with { Layout = layout }, rebuild: true);
        Schedule(UiRebuild.Library | UiRebuild.Inspector);
    }

    private void RemoveHotkey()
    {
        if (_librarySelection?.Command is not { Kind: CommandRules.HotkeyKind } command)
        {
            return;
        }

        if (!WpfUi.Confirm(this, "Remove command",
                $"Remove {command.Label}?\n\nA tile for it on the phone will stop "
                + "working. The built-in Windows shortcuts stay.", "Remove", true))
        {
            return;
        }

        try
        {
            if (!_server.Commands.Remove(command.Id))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CommandsSaveFailed();
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-removed",
            $"count={_server.Commands.Custom.Count}");
        _librarySelection = null;
        Schedule(UiRebuild.Library | UiRebuild.Inspector);
    }

    private void CommandsSaveFailed()
    {
        _server.Log.Write(AgentLogLevel.Warning, "commands-save-failed");
        WpfUi.Message(this, "ol-DeckAgent",
            "The commands file could not be saved, so nothing was changed.");
    }

    private void AddSelectedTile()
    {
        if (_librarySelection is not { } item)
        {
            return;
        }

        var id = $"tile.{Guid.NewGuid():N}";
        var layout = PanelLayoutEngine.AddTile(
            _doc.Layout.Page(_page), id, item.Kind, item.Config);
        if (layout is null)
        {
            _hint = "No room on this page for that tile — move or remove a card first.";
            _hintTicks = 0;
            UpdateStatus();
            return;
        }

        _selectedId = id;
        _appearance = false;
        _hint = null;
        Change(_doc with { Layout = _doc.Layout.WithPage(_page, layout) }, rebuild: true);
        RefreshTabs();
    }

    // -- inspector ---------------------------------------------------------

    private void RebuildInspector()
    {
        var offset = _inspectorScroll.VerticalOffset;
        var content = new StackPanel { Margin = new Thickness(2, 4, 10, 20) };
        if (_appearance)
        {
            BuildAppearance(content);
        }
        else
        {
            BuildTileInspector(content);
        }

        _inspectorScroll.Content = content;
        RestoreScroll(_inspectorScroll, offset);
    }

    private void BuildTileInspector(StackPanel content)
    {
        if (Selected is not { } tile)
        {
            content.Children.Add(Small(
                "Select a card on the phone to edit its words and settings, or add "
                + "one from the library. Delete removes the selected card; Escape "
                + "deselects; Ctrl+Z undoes."));
            return;
        }

        var id = tile.Id;
        var heading = WpfUi.Text(PanelLayoutRules.DefaultTitle(tile), 21, true);
        heading.Margin = new Thickness(0, 2, 0, 2);
        heading.ToolTip = PanelLayoutRules.DefaultTitle(tile);
        content.Children.Add(heading);
        // The kind line uses catalogue words, so Memory (detailed) and
        // Network (large) are told apart here too; the heading above
        // keeps the tile's own default title, and a custom kind's label
        // is the same either way.
        content.Children.Add(Small(
            $"{PanelLayoutRules.CatalogueLabel(tile.Kind)} · column {tile.Rect.Column}, "
            + $"row {tile.Rect.Row} · {tile.Rect.Width} × {tile.Rect.Height} cells"));
        content.Children.Add(TextField("Title", tile.Config.TitleOverride ?? string.Empty,
            PanelLayoutRules.MaxTitleOverrideLength,
            text => ApplyConfig(id, c => c with { TitleOverride = OrNull(text) }),
            placeholder: PanelLayoutRules.DefaultTitle(tile)));
        content.Children.Add(TextField("Subtitle", tile.Config.SubtitleOverride ?? string.Empty,
            PanelLayoutRules.MaxSubtitleOverrideLength,
            text => ApplyConfig(id, c => c with { SubtitleOverride = OrNull(text) }),
            placeholder: tile.Kind == TileKind.Note
                ? "The note itself"
                : PanelLayoutRules.DefaultSubtitle(tile)));
        content.Children.Add(Small("Blank keeps the card's own words."));

        switch (tile.Kind)
        {
            case TileKind.Action:
                content.Children.Add(ComboField("Action",
                    DeckActions.Catalogue.Select(a => new Choice(a.Id, a.Title)),
                    tile.Config.ActionId ?? DeckActions.Chrome,
                    value => Change(WithConfig(id,
                        Current(id) with { ActionId = value }), rebuild: true)));
                content.Children.Add(TextField("Tile label", tile.Config.Label ?? string.Empty,
                    PanelLayoutRules.MaxLabelLength,
                    text => ApplyConfig(id, c => c with { Label = OrNull(text) }),
                    placeholder: DeckActions.TileAction(tile.Config.ActionId)?.Title));
                content.Children.Add(IconField("Drawn icon", tile.Config.Icon,
                    "The action's own",
                    icon => Change(WithConfig(id, Current(id) with { Icon = icon }))));
                break;
            case TileKind.PcApp:
                var apps = _server.CustomApps.Apps
                    .Select(a => new Choice(a.Id, a.Label)).ToList();
                if (tile.Config.AppId is { } appId && apps.All(a => a.Value != appId))
                {
                    apps.Insert(0, new Choice(appId,
                        $"{tile.Config.AppLabel} (not on this PC any more)"));
                }

                content.Children.Add(ComboField("PC app", apps, tile.Config.AppId ?? string.Empty,
                    value =>
                    {
                        var app = _server.CustomApps.Apps.FirstOrDefault(a => a.Id == value);
                        Change(WithConfig(id, Current(id) with
                        {
                            AppId = value,
                            AppLabel = app?.Label ?? Current(id).AppLabel,
                        }), rebuild: true);
                    }));
                content.Children.Add(TextField("Tile label", tile.Config.AppLabel ?? string.Empty,
                    PanelLayoutRules.MaxPcAppLabelLength,
                    text => ApplyConfig(id, c => c with { AppLabel = text })));
                content.Children.Add(Small(
                    "Apps are added, renamed and removed in the PC apps section "
                    + "of the library."));
                break;
            case TileKind.Command:
                BuildCommandInspector(content, tile);
                break;
            case TileKind.Stat:
                content.Children.Add(ComboField("Metric",
                    Enum.GetValues<StatMetric>().Select(m =>
                        new Choice(m.ToString(), PanelLayoutRules.StatLabel(m))),
                    (tile.Config.Stat ?? StatMetric.Cpu).ToString(),
                    value =>
                    {
                        var metric = Enum.Parse<StatMetric>(value);
                        var style = Current(id).Style ?? StatStyle.Number;
                        Change(WithConfig(id, Current(id) with
                        {
                            Stat = metric,
                            Style = PanelLayoutRules.StatStyles(metric).Contains(style)
                                ? style
                                : StatStyle.Number,
                            Drive = metric == StatMetric.Drive
                                ? Current(id).Drive ?? _drives.FirstOrDefault() ?? "C:"
                                : null,
                        }), rebuild: true);
                    }));
                var stat = tile.Config.Stat ?? StatMetric.Cpu;
                content.Children.Add(ComboField("Style",
                    PanelLayoutRules.StatStyles(stat).Select(s => new Choice(s.ToString(), s.ToString())),
                    (tile.Config.Style ?? StatStyle.Number).ToString(),
                    value => Change(WithConfig(id,
                        Current(id) with { Style = Enum.Parse<StatStyle>(value) }))));
                if (stat == StatMetric.Drive)
                {
                    content.Children.Add(TextField("Drive", tile.Config.Drive ?? string.Empty,
                        PanelLayoutRules.MaxDriveLength,
                        text => ApplyConfig(id, c => c with { Drive = text }),
                        placeholder: "C:"));
                }

                break;
            case TileKind.Note:
                content.Children.Add(TextField("Note text", tile.Config.Note ?? string.Empty,
                    300, text => ApplyConfig(id,
                        c => c with { Note = text.Replace("\r\n", "\n") }),
                    multiline: true));
                content.Children.Add(Small(
                    "Up to 140 characters, lines kept. "
                    + "Start a line with “- ” for a bullet."));
                break;
            case TileKind.Shortcuts:
                for (var i = 0; i < PanelLayoutRules.ShortcutCount; i++)
                {
                    var index = i;
                    content.Children.Add(ComboField($"Shortcut {i + 1}",
                        DeckActions.Catalogue.Select(a => new Choice(a.Id, a.Title)),
                        tile.Config.ShortcutIds[i],
                        value => Change(WithConfig(id, SwapShortcut(Current(id), index, value)),
                            rebuild: true)));
                    content.Children.Add(TextField("Its label",
                        i < tile.Config.ShortcutLabels.Count
                            ? tile.Config.ShortcutLabels[i]
                            : string.Empty,
                        PanelLayoutRules.MaxLabelLength,
                        text => ApplyConfig(id, c => WithShortcutLabel(c, index, text)),
                        placeholder: DeckActions.TileAction(tile.Config.ShortcutIds[i])?.Title));
                }

                content.Children.Add(Small(
                    "Choosing an action already on the card trades the two places. "
                    + "A blank label keeps the action's own title."));
                break;
        }

        if (tile.Config.LogoId is not null)
        {
            content.Children.Add(Small(
                "This tile carries a logo picked on the phone. The picture stays on "
                + "the phone, so the preview shows a placeholder and the logo itself "
                + "is kept."));
            var removeLogo = WpfUi.Button("Remove phone logo from this tile");
            removeLogo.Content = EditorUi.Wrapping("Remove phone logo from this tile");
            removeLogo.Margin = new Thickness(0, 12, 0, 0);
            removeLogo.Click += (_, _) =>
                Change(WithConfig(id, Current(id) with { LogoId = null }), rebuild: true);
            content.Children.Add(removeLogo);
        }

        var remove = WpfUi.Button("Remove tile", false, true);
        remove.Margin = new Thickness(0, 22, 0, 0);
        remove.Click += (_, _) => RemoveSelected();
        content.Children.Add(remove);
    }

    private void BuildCommandInspector(StackPanel content, PanelTile tile)
    {
        var id = tile.Id;
        var commands = _server.Commands.All()
            .Select(c => new Choice(c.Id, $"{c.Label} · {c.Detail}")).ToList();
        if (tile.Config.CommandId is { } commandId
            && commands.All(c => c.Value != commandId))
        {
            commands.Insert(0, new Choice(commandId,
                $"{tile.Config.CommandLabel} (not on this PC any more)"));
        }

        content.Children.Add(ComboField("Command", commands, tile.Config.CommandId ?? string.Empty,
            value =>
            {
                var command = _server.Commands.Lookup(value).Command;
                Change(WithConfig(id, Current(id) with
                {
                    CommandId = value,
                    CommandLabel = command?.Label ?? Current(id).CommandLabel,
                    CommandDetail = command?.Detail ?? Current(id).CommandDetail,
                    Icon = command?.Icon ?? Current(id).Icon,
                }), rebuild: true);
            }));
        content.Children.Add(TextField("Tile label", tile.Config.CommandLabel ?? string.Empty,
            PanelLayoutRules.MaxCommandLabelLength,
            text => ApplyConfig(id, c => c with { CommandLabel = text })));
        content.Children.Add(TextField("Shortcut words", tile.Config.CommandDetail ?? string.Empty,
            PanelLayoutRules.MaxCommandDetailLength,
            text => ApplyConfig(id, c => c with { CommandDetail = OrNull(text) }),
            placeholder: "Win+Shift+S"));
        content.Children.Add(IconField("Drawn icon", tile.Config.Icon, "None",
            icon => Change(WithConfig(id, Current(id) with { Icon = icon }))));
        content.Children.Add(Small(
            "The tile sends this shortcut and reports that it was sent. Game "
            + "Bar has to be enabled for its shortcuts, recording needs a game "
            + "or app window it will record, and an administrator program in "
            + "front will refuse keys from the agent. Hotkeys are made and "
            + "edited in the Commands section of the library."));
    }

    private UIElement IconField(
        string label, string? current, string none, Action<string?> apply) =>
        ComboField(label,
            new[] { new Choice("", none) }.Concat(
                PanelLayoutRules.IconNames.Select(n => new Choice(n, EditorUi.Pretty(n)))),
            current ?? string.Empty,
            value => apply(value.Length == 0 ? null : value));

    private TileConfig Current(string id) =>
        _doc.Layout.Page(_page).Tile(id)?.Config ?? new TileConfig();

    private void ApplyConfig(string id, Func<TileConfig, TileConfig> change)
    {
        if (_doc.Layout.Page(_page).Tile(id) is not null)
        {
            _doc = WithConfig(id, change(Current(id)));
            RefreshCanvas();
            UpdateStatus();
        }
    }

    /// <summary>One Shortcuts place given an action, trading places when
    /// the card already holds it, so the four stay four different
    /// actions.</summary>
    private static TileConfig SwapShortcut(TileConfig config, int index, string actionId)
    {
        var ids = config.ShortcutIds.ToList();
        var other = ids.IndexOf(actionId);
        if (other >= 0 && other != index)
        {
            ids[other] = ids[index];
        }

        ids[index] = actionId;
        return config with { ShortcutIds = ids };
    }

    private static TileConfig WithShortcutLabel(TileConfig config, int index, string text)
    {
        var labels = Enumerable.Range(0, PanelLayoutRules.ShortcutCount)
            .Select(i => i < config.ShortcutLabels.Count ? config.ShortcutLabels[i] : string.Empty)
            .ToList();
        labels[index] = text;
        return config with { ShortcutLabels = labels };
    }

    private void BuildAppearance(StackPanel content)
    {
        var settings = _doc.Settings;
        content.Children.Add(Caption("DECK"));
        content.Children.Add(TextField("First name", _doc.Name, PanelConfigRules.MaxNameLength,
            text =>
            {
                _doc = _doc with { Name = text };
                RefreshCanvas();
                UpdateStatus();
            }));
        content.Children.Add(Caption("COLOURS"));
        content.Children.Add(ComboField("Accent",
            PanelConfigRules.Accents.Select(a => new Choice(a, EditorUi.Pretty(a))),
            settings.Accent,
            value => Change(_doc with
            {
                Settings = PanelConfigRules.WithAccentPreset(_doc.Settings, value),
            }, rebuild: true)));
        content.Children.Add(ColourField("Custom accent",
            settings.CustomAccent ?? PanelConfigRules.EffectiveAccent(settings),
            colour => Change(_doc with
            {
                Settings = PanelConfigRules.WithCustomAccent(_doc.Settings, colour),
            }),
            settings.CustomAccent is null
                ? "Pick or type a colour to use it instead of the preset."
                : "In use instead of the preset; choosing a preset above clears it."));
        content.Children.Add(ColourField("Warning colour", settings.WarningColour,
            colour => Change(_doc with
            {
                Settings = _doc.Settings with { WarningColour = colour },
            })));
        content.Children.Add(ColourField("Critical colour", settings.CriticalColour,
            colour => Change(_doc with
            {
                Settings = _doc.Settings with { CriticalColour = colour },
            })));
        var resetColours = WpfUi.Button("Reset warning and critical colours");
        resetColours.Content = EditorUi.Wrapping("Reset warning and critical colours");
        resetColours.Margin = new Thickness(0, 14, 0, 0);
        resetColours.Click += (_, _) => Change(_doc with
        {
            Settings = _doc.Settings with
            {
                WarningColour = new PanelSettings().WarningColour,
                CriticalColour = new PanelSettings().CriticalColour,
            },
        }, rebuild: true);
        content.Children.Add(resetColours);

        content.Children.Add(Caption("PANEL"));
        content.Children.Add(ChoiceField("Theme", PanelConfigRules.Themes, settings.Theme,
            v => _doc.Settings with { Theme = v }));
        content.Children.Add(ChoiceField("Card corners", PanelConfigRules.CardCorners,
            settings.CardCorners, v => _doc.Settings with { CardCorners = v }));
        content.Children.Add(ChoiceField("Text size", PanelConfigRules.TextSizes, settings.TextSize,
            v => _doc.Settings with { TextSize = v }));
        content.Children.Add(ChoiceField("Start page", PanelConfigRules.StartPages, settings.StartPage,
            v => _doc.Settings with { StartPage = v }));
        content.Children.Add(Check("Header battery", settings.ShowHeaderBattery,
            v => _doc.Settings with { ShowHeaderBattery = v }));
        content.Children.Add(Check("Header PC name", settings.ShowHeaderPcName,
            v => _doc.Settings with { ShowHeaderPcName = v }));
        content.Children.Add(Check("Header connection", settings.ShowHeaderConnection,
            v => _doc.Settings with { ShowHeaderConnection = v }));

        content.Children.Add(Caption("CLOCK AND IDLE"));
        content.Children.Add(Check("24-hour clock", settings.Use24HourClock,
            v => _doc.Settings with { Use24HourClock = v }));
        content.Children.Add(Check("Clock seconds", settings.ShowClockSeconds,
            v => _doc.Settings with { ShowClockSeconds = v }));
        content.Children.Add(Check("Clock date", settings.ShowClockDate,
            v => _doc.Settings with { ShowClockDate = v }));
        content.Children.Add(ComboField("Dim after",
            PanelConfigRules.IdleDimChoices.Select(m =>
                new Choice(m.ToString(), m == 0 ? "Off" : $"{m} min")),
            settings.IdleDimMinutes.ToString(),
            value => Change(_doc with
            {
                Settings = _doc.Settings with { IdleDimMinutes = int.Parse(value) },
            })));
        content.Children.Add(ChoiceField("Dim level", PanelConfigRules.IdleDimLevels,
            settings.IdleDimLevel, v => _doc.Settings with { IdleDimLevel = v }));
        content.Children.Add(ComboField("Sustained usage alert",
            PanelConfigRules.AlertThresholds.Select(t => new Choice(t, t switch
            {
                "EIGHTY" => "80%",
                "NINETY" => "90%",
                "NINETY_FIVE" => "95%",
                _ => "Off",
            })),
            settings.AlertThreshold,
            value => Change(_doc with
            {
                Settings = _doc.Settings with { AlertThreshold = value },
            })));

        content.Children.Add(Caption("GITHUB CI"));
        content.Children.Add(Check("Show the CI line", settings.ShowGitHubCi,
            v => _doc.Settings with { ShowGitHubCi = v }));
        content.Children.Add(TextField("Public repository", settings.GithubRepo, 140,
            text =>
            {
                _doc = _doc with { Settings = _doc.Settings with { GithubRepo = text } };
                UpdateStatus();
            },
            placeholder: "owner/repo"));
        content.Children.Add(Small(
            "Blank turns it off. The phone asks GitHub directly; no token, and "
            + "only a public repository can show."));
    }

    // -- fields ------------------------------------------------------------

    private sealed record Choice(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    private static string? OrNull(string text) =>
        string.IsNullOrWhiteSpace(text) ? null : text;

    private UIElement TextField(
        string label, string value, int maxLength, Action<string> apply,
        bool multiline = false, string? placeholder = null)
    {
        var box = WpfUi.TextBox(value, maxLength);
        box.Padding = new Thickness(12, 9, 12, 9);
        AutomationProperties.SetName(box, label);
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.MinHeight = 104;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }

        PanelConfigDocument? snapshot = null;
        var typed = false;
        box.GotKeyboardFocus += (_, _) =>
        {
            snapshot = _doc;
            typed = false;
        };
        box.TextChanged += (_, _) =>
        {
            typed = true;
            apply(box.Text);
        };
        box.LostKeyboardFocus += (_, _) =>
        {
            // No rebuild here, ever: this box is inside its own focus
            // change, and replacing it now is the v0.5 accent crash.
            if (typed && snapshot is not null && DirtyFrom(snapshot))
            {
                PushUndo(snapshot);
            }

            typed = false;
            UpdateStatus();
        };
        return Field(label, EditorUi.WithPlaceholder(box, placeholder, multiline));
    }

    private bool DirtyFrom(PanelConfigDocument snapshot) =>
        PanelConfigCodec.ToJson(_doc).ToJsonString()
        != PanelConfigCodec.ToJson(snapshot).ToJsonString();

    private UIElement ComboField(
        string label, IEnumerable<Choice> choices, string current, Action<string> apply)
    {
        var combo = WpfUi.Combo();
        AutomationProperties.SetName(combo, label);
        var items = choices.ToList();
        combo.ItemsSource = items;
        combo.SelectedIndex = Math.Max(0, items.FindIndex(c => c.Value == current));
        // The dropdown sizes itself to its longest item; the closed box
        // carries the whole of a long choice as its tooltip.
        combo.ToolTip = (combo.SelectedItem as Choice)?.Label;
        var chosen = current;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Choice choice && choice.Value != chosen)
            {
                chosen = choice.Value;
                combo.ToolTip = choice.Label;
                // The apply may schedule a rebuild of the inspector this
                // combo sits in; the schedule is deferred through the
                // dispatcher, so the combo outlives its own event and its
                // closing dropdown.
                apply(choice.Value);
            }
        };
        return Field(label, combo);
    }

    private UIElement ChoiceField(
        string label, IReadOnlyList<string> values, string current,
        Func<string, PanelSettings> settings) =>
        ComboField(label, values.Select(v => new Choice(v, EditorUi.Pretty(v))), current,
            value => Change(_doc with { Settings = settings(value) }));

    private UIElement Check(string label, bool current, Func<bool, PanelSettings> settings)
    {
        var check = WpfUi.Check(label, current);
        check.Margin = new Thickness(0, 12, 0, 0);
        check.Click += (_, _) => Change(_doc with { Settings = settings(check.IsChecked == true) });
        return check;
    }

    /// <summary>
    /// One colour: its swatch, a #RRGGBB box and the colour picker. A
    /// chosen colour updates this field in place — swatch, box and the
    /// canvas — and rebuilds no part of the inspector, which is the other
    /// half of the accent fix: v0.5 rebuilt the whole inspector from the
    /// hex box's Leave and the picker's Click, disposing both mid-event.
    /// An unusable hex is never applied; the box goes back to the colour
    /// in force.
    /// </summary>
    private UIElement ColourField(
        string label, string current, Action<string> apply, string? hint = null)
    {
        var inForce = PanelConfigRules.CleanColour(current) ?? "#2997FF";
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var swatch = new Border
        {
            Background = WpfUi.BrushFor(LayoutCanvas.Colour(inForce, WpfUi.BlueBrush.Color)),
            BorderBrush = WpfUi.BorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 2, 10, 2),
            MinHeight = 38,
        };
        AutomationProperties.SetName(swatch, $"{label} swatch");
        var box = WpfUi.TextBox(inForce, 7);
        box.Padding = new Thickness(12, 9, 12, 9);
        AutomationProperties.SetName(box, $"{label} hex");

        void Use(string colour)
        {
            inForce = colour;
            swatch.Background =
                WpfUi.BrushFor(LayoutCanvas.Colour(colour, WpfUi.BlueBrush.Color));
            box.Text = colour;
            apply(colour);
        }

        box.LostKeyboardFocus += (_, _) =>
        {
            if (PanelConfigRules.ParseTypedColour(box.Text) is { } colour
                && colour != inForce)
            {
                Use(colour);
            }
            else
            {
                box.Text = inForce;
            }
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _canvas.Focus(); // Losing focus applies it, in place.
            }
        };
        var pick = WpfUi.Button("Pick…");
        pick.Margin = new Thickness(10, 0, 0, 0);
        AutomationProperties.SetName(pick, $"Pick {label}");
        pick.Click += (_, _) =>
        {
            if (WpfUi.PickColour(this,
                    LayoutCanvas.Colour(inForce, WpfUi.BlueBrush.Color)) is { } chosen
                && PanelConfigRules.CleanColour(WpfUi.HexFor(chosen)) is { } colour)
            {
                Use(colour);
            }
        };
        Grid.SetColumn(swatch, 0);
        Grid.SetColumn(box, 1);
        Grid.SetColumn(pick, 2);
        row.Children.Add(swatch);
        row.Children.Add(box);
        row.Children.Add(pick);
        var field = Field(label, row);
        if (hint is not null)
        {
            field.Children.Add(Small(hint));
        }

        return field;
    }

    private static StackPanel Field(string label, UIElement control)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        var words = WpfUi.Text(label, 14, true, WpfUi.MutedBrush);
        words.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(words);
        panel.Children.Add(control);
        return panel;
    }

    // -- saving ------------------------------------------------------------

    private void Save()
    {
        if (!PanelConfigRules.TryValidate(_doc, out var safe, out var error) || safe is null)
        {
            WpfUi.Message(this, "Edit layout",
                (error ?? "This draft is not a panel the phone can show.")
                + "\n\nCheck the name, note and label lengths, the drive and the "
                + "repository (owner/repo, or blank). Nothing was saved.");
            return;
        }

        var state = _server.PanelConfigs.Get(_deviceId);
        if (state.Revision != _loadedRevision
            || PendingFingerprint(state) != _loadedPending)
        {
            // The one question a conflict deserves, with its three real
            // answers as buttons rather than a Yes that means something
            // else. Every button is in the dialog by construction; v0.5's
            // fixed height clipped two of the three below its own edge.
            switch (WpfUi.Choice(this, "The panel changed",
                        "This phone's panel changed since the draft was loaded — the phone "
                        + "synced its own edit, or another edit is waiting for it. Reload the "
                        + "latest and discard this draft, overwrite the latest with this "
                        + "draft, or cancel and keep editing.",
                        "Reload the latest", "Overwrite with this draft", "Cancel"))
            {
                case 0:
                    _hint = "Reloaded the latest panel; the draft was discarded.";
                    _hintTicks = 0;
                    LoadDevice();
                    RefreshAll();
                    return;
                case 1:
                    // Based on the latest from here: the person at the PC
                    // saw the choice and made it.
                    _loadedRevision = state.Revision;
                    _loadedPending = PendingFingerprint(state);
                    break;
                default:
                    return;
            }
        }

        PanelConfigWriteResult result;
        try
        {
            result = _server.PanelConfigs.SavePending(_deviceId, safe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WpfUi.Message(this, "Edit layout",
                $"The panel config file could not be saved, so nothing was queued.\n\n{ex.Message}");
            return;
        }

        if (result.Status != PanelConfigWriteStatus.Accepted)
        {
            WpfUi.Message(this, "Edit layout",
                result.Error ?? "That edit could not be queued. The phone's panel may "
                + "have changed; reopen the editor to see the latest.");
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "panel-config-queued",
            $"revision={result.PendingRevision}");
        _doc = safe;
        _loaded = safe;
        _loadedWasPending = true;
        _loadedPending = PendingFingerprint(_server.PanelConfigs.Get(_deviceId));
        // Queued and waiting, never "applied": the phone decides when
        // it takes an edit, and one that cannot show this layout leaves
        // it queued rather than the agent claiming it landed.
        _hint = Connected
            ? $"Saved as revision {result.PendingRevision} — queued for the phone to apply."
            : $"Saved as revision {result.PendingRevision} and queued — the phone is offline "
              + "and the edit waits for it.";
        _hintTicks = 0;
        RefreshAll();
    }

    private bool Connected =>
        Device?.LastSeenAt is { } seen
        && DateTimeOffset.UtcNow - seen < TimeSpan.FromSeconds(15);

    private void UpdateStatus()
    {
        if (_status is null)
        {
            return;
        }

        string text;
        if (_hint is not null)
        {
            text = _hint;
            _status.Foreground = WpfUi.TextBrush;
        }
        else
        {
            var state = _server.PanelConfigs.Get(_deviceId);
            var changed = state.Revision != _loadedRevision
                || PendingFingerprint(state) != _loadedPending;
            var parts = new List<string>
            {
                Device?.Name ?? "Phone",
                Connected ? "connected" : "offline — edits queue",
                $"synced revision {state.Revision}",
            };
            if (state.PendingRevision is { } pending)
            {
                parts.Add($"revision {pending} queued for the phone");
            }

            if (_loadedWasPending && !changed)
            {
                parts.Add("editing the queued edit");
            }

            if (changed)
            {
                parts.Add("the panel changed since this draft was loaded — Save will ask");
            }

            if (Dirty)
            {
                parts.Add("unsaved changes");
            }

            text = string.Join(" · ", parts);
            _status.Foreground = changed ? WpfUi.AmberBrush : WpfUi.MutedBrush;
        }

        _status.Text = text;
        // The line wraps in a narrow window rather than clipping, and the
        // whole of it is a hover away as well.
        _status.ToolTip = text;
    }

    // -- small shared pieces -------------------------------------------------

    private static TextBlock Caption(string text)
    {
        var caption = WpfUi.Text(text, 13, true, WpfUi.FaintBrush);
        caption.Margin = new Thickness(0, 18, 0, 8);
        return caption;
    }

    private static TextBlock Small(string text, Brush? brush = null)
    {
        var words = WpfUi.Text(text, 14, false, brush ?? WpfUi.MutedBrush);
        words.Margin = new Thickness(0, 8, 0, 4);
        return words;
    }
}

/// <summary>
/// The editor's own small pieces on top of <see cref="WpfUi"/>: toggle
/// buttons whose state is painted in place, a text box's placeholder, and
/// enum names as words. Shared by the editor window and its hotkey dialog
/// so the two cannot drift apart.
/// </summary>
internal static class EditorUi
{
    /// <summary>A button that stays chosen: its words wrap and centre, so a
    /// squeezed column gives "Appearance &amp; deck" a second line instead
    /// of cutting it off, and the label can never be a blank box. A
    /// single-line toggle is the page selector's: the words are one line
    /// by construction, and the row around it wraps whole buttons, so
    /// no width can split a label the way "Controls" was split.</summary>
    public static Button Toggle(string text, bool singleLine = false)
    {
        var button = WpfUi.Button(text);
        button.Content = singleLine
            ? new TextBlock
            {
                Text = text,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
            }
            : Wrapping(text);
        AutomationProperties.SetName(button, text);
        PaintToggle(button, active: false, filled: false);
        return button;
    }

    public static TextBlock Wrapping(string text) => new()
    {
        Text = text,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Chosen or not, said in place: a filled blue button for the
    /// page and the inspector's two halves, a blue-tinted one with a blue
    /// rim for a library section or tile. Nothing is rebuilt to say it.</summary>
    public static void PaintToggle(Button button, bool active, bool filled)
    {
        button.Background = !active ? WpfUi.RaisedBrush
            : filled ? WpfUi.BlueBrush
            : WpfUi.BlueTintBrush;
        button.BorderBrush = active ? WpfUi.BlueBrush : WpfUi.BorderBrush;
        button.BorderThickness = new Thickness(active ? 1.5 : 1);
        button.Foreground = WpfUi.TextBrush;
        button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
    }

    /// <summary>WPF text boxes have no placeholder of their own, so the
    /// card's own words sit over an empty box, muted and untouchable, and
    /// go the moment anything is typed.</summary>
    public static UIElement WithPlaceholder(TextBox box, string? placeholder, bool multiline)
    {
        if (string.IsNullOrWhiteSpace(placeholder))
        {
            return box;
        }

        var words = WpfUi.Text(placeholder, 14, false, WpfUi.FaintBrush);
        words.IsHitTestVisible = false;
        words.Margin = new Thickness(13, multiline ? 10 : 0, 12, 0);
        words.TextTrimming = TextTrimming.CharacterEllipsis;
        words.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
        words.VerticalAlignment = multiline
            ? VerticalAlignment.Top
            : VerticalAlignment.Center;
        words.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) =>
            words.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var grid = new Grid();
        grid.Children.Add(box);
        grid.Children.Add(words);
        return grid;
    }

    /// <summary>An enum name as words: "SOFT_DARK" is "Soft dark". An
    /// empty piece is skipped rather than indexed — v0.5's version read
    /// the first character of every piece unconditionally.</summary>
    public static string Pretty(string name) =>
        string.Join(' ', name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word switch
            {
                "OLED" => "OLED",
                "PC" => "PC",
                _ => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant(),
            }));
}
