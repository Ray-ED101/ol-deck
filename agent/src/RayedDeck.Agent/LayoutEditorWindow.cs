using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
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
/// an inspector for the selected card only, with the deck's
/// appearance on its own navigation page. PC apps are chosen, renamed and removed in their section
/// here, and custom hotkey commands are made in theirs; the main window
/// only points at this one. Everything the document carries can be
/// edited: per-tile theme colours and icon theming, custom icons for
/// action, PC app, command and individual Shortcuts buttons (synced
/// by opaque id through the tile-icon store), and each tile's elements
/// in its own editor. The canvas is the synced phone's own aspect
/// when it has reported one, and the tiles are the phone's own
/// rendered pictures of this draft in the static sample values
/// whenever it has sent them — the draft is asked for on open, on a
/// page switch and debounced after changes, the last pictures stay
/// under an updating status while it works, and only a tile with no
/// picture yet is the drawn approximation, labelled so. The draft is
/// never applied to the live panel by being rendered, and the
/// sampler is asked for nothing.
///
/// WinUI 3, built in code, keeping the structure the WPF editor earned
/// from the WinForms editor's real-device verdict: blank tab labels,
/// dialog buttons below their own window, outdated dropdowns and
/// scrollbars, small low-contrast words. A wrapping header, three grid
/// columns with splitters, scrolling library and inspector, a status
/// line that wraps, no fixed text heights anywhere, and every
/// measurement in device-independent units, so display scaling cannot
/// clip a box the way hand-scaled pixels did. The tabs are plain
/// labelled toggle buttons, because a label that is a button's own
/// words cannot go missing in a template. WinUI has no wrapping panel
/// or grid splitter of its own, so the two small pieces at the foot of
/// this file are: a wrap that measures its children at their natural
/// size, and a splitter dragged by pointer capture. Dialogs are
/// asynchronous here, so every flow that asked a question and waited —
/// a page rename, a hotkey, a file picker, the save conflict, the
/// dirty close — awaits its answer in the same order, with the same
/// words, and changes nothing before the answer lands.
///
/// The v0.5 accent crash still shapes the machinery: rebuilds are
/// deferred through <see cref="DeferredRebuild"/> and the dispatcher queue, so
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
    private readonly PhoneRenderImages _phoneImages = new();
    private readonly DispatcherTimer _renderDebounce =
        new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _renderPoll =
        new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DeferredRebuild _rebuild = new();
    private Grid? _root;
    private LayoutCanvas _canvas = null!;
    private ScrollViewer _libraryScroll = null!;
    private ScrollViewer _inspectorScroll = null!;
    private TextBlock _status = null!;
    private Button _undo = null!;
    private Button? _save;
    private string _accentShown = string.Empty;
    // Which collapsed inspector groups the person opened, kept
    // across rebuilds and selections: opening Theme once is a
    // preference for this sitting, not a question per tile.
    private readonly HashSet<string> _openGroups = [];
    private string? _inspectorFor;
    private readonly DispatcherTimer _saveFeedback =
        new() { Interval = TimeSpan.FromMilliseconds(1400) };
    private Button _addTile = null!;
    private StackPanel _pagePanel = null!;
    private readonly Dictionary<TileLibraryCategory, Button> _categoryButtons = [];
    private readonly List<(LibraryItem Item, Button Button)> _libraryButtons = [];
    private ComboBox? _devicePicker;
    private Button? _tileTab;
    private Button? _appearanceTab;
    private Button? _manageFirst;
    private Button? _manageSecond;
    private FrameworkElement? _layoutColumns;
    private ScrollViewer? _appearanceScroll;
    private bool _libraryPreview;
    // The library drag, by pointer capture: the item in hand from
    // the press, where it was pressed, whether it has travelled
    // far enough to be a drag rather than a click, and the canvas
    // ghost it is over. The overlay carries its label across the
    // whole window, above every column, answering no pointer.
    private LibraryItem? _dragItem;
    private Canvas _dragOverlay = null!;
    private Border? _dragGhost;
    private Point _dragStart;
    private uint? _dragPointer;
    private bool _dragActive;
    private GridRect? _dragRect;
    private bool _dragFits;
    private DateTime _dragEndedAt;
    private Guid _deviceId;
    private PanelConfigDocument _doc;
    private PanelConfigDocument _loaded;
    private long _loadedRevision;
    private string _loadedPending = string.Empty;
    private bool _loadedWasPending;
    private string _page = "home";
    private TileLibraryCategory _category = TileLibraryCategory.Cards;
    private LibraryItem? _librarySelection;
    private bool _libraryToTop;
    private string? _selectedId;
    private bool _appearance;
    private string? _hint;
    private bool _switching;
    private int _hintTicks;
    private string? _renderRequestId;
    private bool _renderDraftValid = true;
    private long _renderVersion = -1;
    private bool _closeConfirmed;
    private bool _closeAsking;
    private string _query = string.Empty;
    private TextBox? _search;
    // The inspector's X/Y fields while a tile is selected, so a drag
    // can write the live place into them without rebuilding anything.
    private TextBox? _tileX;
    private TextBox? _tileY;
    private string? _tilePositionId;
    // Drafts are immutable records replaced whole, so identity is a
    // sound cache key: the status timer used to serialise the draft,
    // the loaded panel and any queued edit to JSON every two seconds
    // to answer questions whose answers had not moved.
    private (PanelConfigDocument Doc, PanelConfigDocument Loaded, bool Dirty)? _dirtyCache;
    private (long? Revision, PanelConfigDocument? Pending, string Text)? _pendingCache;

    public LayoutEditorWindow(
        AgentServer server, List<PairedDeviceInfo> devices, bool appearance = false)
    {
        _appearance = appearance;
        _server = server;
        _devices = devices;
        _drives = ReadDrives();
        // The phone heard from most recently is the one on the desk.
        var device = devices.OrderByDescending(d => d.LastSeenAt ?? DateTimeOffset.MinValue).First();
        _deviceId = device.Id;
        (_doc, _loaded) = (null!, null!);
        LoadDevice();

        Title = "Edit layout — ol-DeckAgent";
        DeckUi.Apply(this);
        // Roomy by default, never larger than the work area it opens on,
        // and the minimum gives way too when the work area is smaller —
        // the columns scroll and the phone scales either way.
        DeckUi.FitToWorkArea(this, 1440, 860,
            WindowLayout.MinimumEditorWidth, WindowLayout.MinimumEditorHeight);
        Content = BuildWindow();

        // A dirty close is stopped first and asked about after: the
        // question is asynchronous in WinUI, so the window cannot be
        // held half-closed while it is answered. Discarding closes it
        // again, this time confirmed; cancelling simply leaves the
        // draft where it was. Shutdown never asks.
        AppWindow.Closing += (sender, e) =>
        {
            if (_server.Shutdown.Begun || _closeConfirmed || !Dirty)
            {
                return;
            }

            e.Cancel = true;
            if (_closeAsking)
            {
                return;
            }

            _closeAsking = true;
            _ = ConfirmCloseAsync();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _renderDebounce.Stop();
            _renderPoll.Stop();
        };

        // The phone may connect, apply the queued edit or sync its own
        // while this is open; the status line keeps up.
        _timer.Tick += (_, _) =>
        {
            if (!AppWindow.IsVisible)
            {
                return;
            }

            if (_hint is not null && ++_hintTicks >= 3)
            {
                _hint = null;
                _hintTicks = 0;
            }

            UpdateStatus();
        };
        _timer.Start();

        // The phone-rendered preview: a draft change asks once the
        // typing or dragging has settled, and a cheap poll of Core's
        // change counter brings finished pictures over — the server
        // threads never call into this window.
        _renderDebounce.Tick += (_, _) =>
        {
            RequestRenderNow();
            _canvas.InvalidateVisual();
            UpdateStatus();
        };
        _renderPoll.Tick += (_, _) =>
        {
            if (!AppWindow.IsVisible
                || _server.EditorRenders.Version == _renderVersion)
            {
                return;
            }

            RefreshRenderImages();
            _canvas.InvalidateVisual();
            UpdateStatus();
        };
        _renderPoll.Start();
        RequestRenderNow();
        RefreshAll();
    }

    private async Task ConfirmCloseAsync()
    {
        try
        {
            if (await DeckUi.ConfirmAsync(this, "Edit layout",
                    "This draft has changes that were not saved to the phone. "
                    + "Close and discard them?", "Discard changes", true))
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _closeAsking = false;
        }
    }

    /// <summary>The editor over the agent window, until it closes.
    /// WinUI has no modal window, so the owner stops taking pointer
    /// and keyboard while this is open and the caller awaits the close — the
    /// same one-editor-at-a-time shape ShowDialog gave.</summary>
    public async Task ShowModalAsync(Window owner)
    {
        var restoreOwner = DeckUi.BlockForModal(owner);

        var closed = new TaskCompletionSource();
        Closed += (_, _) => closed.TrySetResult();
        try
        {
            Activate();
            await closed.Task;
        }
        finally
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
        }
    }

    /// <summary>Delete, Escape and Ctrl+Z for the canvas, heard at the
    /// window's root on the way down. A text box or dropdown keeps its
    /// own Delete, Escape and undo.</summary>
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_root?.XamlRoot is { } xamlRoot
            && FocusManager.GetFocusedElement(xamlRoot) is TextBox or ComboBox)
        {
            return;
        }

        if (e.Key == VirtualKey.Delete && _selectedId is not null)
        {
            RemoveSelected();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape && _selectedId is not null)
        {
            _selectedId = null;
            RefreshCanvas();
            Schedule(UiRebuild.Inspector);
            e.Handled = true;
        }
        else if (DeckUi.CtrlDown() && e.Key == VirtualKey.Z)
        {
            Undo();
            e.Handled = true;
        }
    }

    private bool Dirty
    {
        get
        {
            if (_dirtyCache is not { } cache
                || !ReferenceEquals(cache.Doc, _doc)
                || !ReferenceEquals(cache.Loaded, _loaded))
            {
                _dirtyCache = (_doc, _loaded,
                    !ReferenceEquals(_doc, _loaded)
                    && PanelConfigCodec.ToJson(_doc).ToJsonString()
                        != PanelConfigCodec.ToJson(_loaded).ToJsonString());
            }

            return _dirtyCache.Value.Dirty;
        }
    }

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
        if (_doc.Layout.PageByKey(_page) is null)
        {
            _page = _doc.Layout.PageKeys.FirstOrDefault() ?? "home";
        }
    }

    private string PendingFingerprint(PanelConfigState state)
    {
        if (_pendingCache is not { } cache
            || cache.Revision != state.PendingRevision
            || !ReferenceEquals(cache.Pending, state.PendingConfig))
        {
            _pendingCache = (state.PendingRevision, state.PendingConfig,
                state.PendingConfig is null
                    ? string.Empty
                    : $"{state.PendingRevision}:"
                      + PanelConfigCodec.ToJson(state.PendingConfig).ToJsonString());
        }

        return _pendingCache.Value.Text;
    }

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

        if (_root is not { IsLoaded: true })
        {
            _rebuild.Request(parts);
            FlushRebuild();
            return;
        }

        if (_rebuild.Request(parts))
        {
            DispatcherQueue.TryEnqueue(FlushRebuild);
        }
    }

    private void FlushRebuild()
    {
        var parts = _rebuild.Take();
        if (parts.HasFlag(UiRebuild.Library))
        {
            RebuildLibrary();
        }

        if (parts.HasFlag(UiRebuild.Pages))
        {
            RebuildPages();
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
        _libraryScroll = DeckUi.Scroll(new StackPanel());
        _inspectorScroll = DeckUi.Scroll(new StackPanel());
        _status = DeckUi.Text(string.Empty, 12.5, false, DeckUi.MutedBrush);
        _undo = DeckUi.Button("Undo");
        _undo.Click += (_, _) => Undo();

        // Edge to edge, solid, lightness between regions: a compact
        // navigation rail, then command bar, the section, and status.
        // No floating rounded boxes on a backdrop (Windows 10 has no
        // Mica, and the screenshot judged that look directly).
        var root = new Grid { Background = DeckUi.BackgroundBrush };
        _root = root;
        root.PreviewKeyDown += OnPreviewKeyDown;
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        var main = new Grid();
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition
        { Height = new GridLength(1, GridUnitType.Star) });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var toolbar = Toolbar();
        _layoutColumns = Columns();
        _appearanceScroll = DeckUi.Scroll(new StackPanel());
        _appearanceScroll.Background = DeckUi.BackgroundBrush;
        var sections = new Grid();
        sections.Children.Add(_layoutColumns);
        sections.Children.Add(_appearanceScroll);
        var status = DeckUi.Panel(_status, DeckUi.BarBrush,
            new Thickness(16, 7, 16, 7), new Thickness(0, 1, 0, 0));
        Grid.SetRow(toolbar, 0);
        Grid.SetRow(sections, 1);
        Grid.SetRow(status, 2);
        main.Children.Add(toolbar);
        main.Children.Add(sections);
        main.Children.Add(status);
        var nav = NavigationRail();
        Grid.SetColumn(nav, 0);
        Grid.SetColumn(main, 1);
        root.Children.Add(nav);
        root.Children.Add(main);
        // Above everything, hit-testing nothing: the library drag's
        // label follows the pointer across columns that would clip
        // a ghost living in any one of them.
        _dragOverlay = new Canvas { IsHitTestVisible = false };
        Grid.SetColumnSpan(_dragOverlay, 2);
        root.Children.Add(_dragOverlay);
        ShowSection(_appearance, rebuild: false);

        _canvas.IconFor = IconFor;
        _canvas.PhoneImageFor = tile => _phoneImages.Image(_page, tile.Id);
        _canvas.SelectionChanged += (_, id) => SelectCanvas(id);
        _canvas.LayoutCommitted += (_, layout) =>
            Change(_doc with { Layout = _doc.Layout.WithPage(_page, layout) },
                rebuild: true);
        _canvas.LiveRectChanged += (_, rect) =>
        {
            // The exact place under the mouse, in the inspector's own
            // fields, written in place: no rebuild, no status work.
            if (rect is { } live && _tilePositionId == _selectedId)
            {
                if (_tileX is not null && _tileX.Text != live.Column.ToString())
                {
                    _tileX.Text = live.Column.ToString();
                }

                if (_tileY is not null && _tileY.Text != live.Row.ToString())
                {
                    _tileY.Text = live.Row.ToString();
                }
            }
        };
        _canvas.HintChanged += (_, hint) =>
        {
            _hint = hint;
            _hintTicks = 0;
            UpdateStatus();
        };
        return root;
    }

    /// <summary>The editor's left navigation: Layout and the deck's
    /// own Appearance page, icons over words in a compact rail so the
    /// phone keeps its room. Appearance is a place, not an inspector
    /// tab; the inspector is the selected tile only. The rail and the
    /// columns beside it keep their measured widths: the user called
    /// the phone's ratio perfect as it stands.</summary>
    private FrameworkElement NavigationRail()
    {
        var rail = new StackPanel { Width = 84 };
        var brand = DeckUi.Text("ol.", 20, true);
        brand.HorizontalAlignment = HorizontalAlignment.Center;
        brand.Margin = new Thickness(0, 14, 0, 18);
        rail.Children.Add(brand);
        Button Item(Symbol glyph, string label, string name, bool appearance)
        {
            var words = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var icon = DeckUi.Icon(glyph);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var text = DeckUi.Text(label, 11.5, wrap: false);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Margin = new Thickness(0, 4, 0, 0);
            words.Children.Add(icon);
            words.Children.Add(text);
            var button = DeckUi.Button(name);
            button.Content = words;
            button.Background = DeckUi.TransparentBrush;
            button.CornerRadius = new CornerRadius(8);
            button.Margin = new Thickness(8, 2, 8, 2);
            button.MinHeight = 58;
            button.Padding = new Thickness(2, 8, 2, 8);
            AutomationProperties.SetName(button, name);
            Tip(button, name);
            button.Click += (_, _) => ShowSection(appearance);
            rail.Children.Add(button);
            return button;
        }

        _tileTab = Item(Symbol.ViewAll, "Layout", "Layout", false);
        _appearanceTab = Item(Symbol.FontColor, "Appearance", "Appearance & deck", true);
        return DeckUi.Panel(rail, DeckUi.NavBrush,
            new Thickness(0), new Thickness(0, 0, 1, 0));
    }

    // -- one selection ---------------------------------------------------
    // A canvas tile or a library tile, never both. The screenshot
    // bug: clicking a placed tile left the library card lit,
    // because the canvas handler cleared only the preview flag and
    // the library rebuild auto-picked the first entry whenever the
    // selection was null. Now the library selection is only ever
    // an explicit pick, and these two are the only doors.

    /// <summary>A placed tile chosen (or empty canvas: nothing
    /// chosen). The library pick and its highlight go with it, and
    /// the inspector is the tile.</summary>
    private void SelectCanvas(string? id)
    {
        _selectedId = id;
        _librarySelection = null;
        _libraryPreview = false;
        RefreshLibrarySelection();
        RefreshTabs();
        Schedule(UiRebuild.Inspector);
    }

    /// <summary>A library tile chosen: the canvas ring goes, the
    /// inspector is its preview.</summary>
    private void SelectLibrary(LibraryItem item)
    {
        _librarySelection = item;
        _libraryPreview = true;
        _selectedId = null;
        RefreshLibrarySelection();
        RefreshCanvas();
        Schedule(UiRebuild.Inspector);
    }

    private void ShowSection(bool appearance, bool rebuild = true)
    {
        _appearance = appearance;
        if (_layoutColumns is not null)
        {
            _layoutColumns.Visibility = appearance
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        if (_appearanceScroll is not null)
        {
            _appearanceScroll.Visibility = appearance
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        RefreshTabs();
        if (rebuild)
        {
            Schedule(UiRebuild.Inspector);
        }
    }

    /// <summary>The header wraps rather than clips: in a narrow window the
    /// actions take a second line instead of falling off the edge.</summary>
    private FrameworkElement Toolbar()
    {
        var bar = new EditorWrapPanel();
        var title = DeckUi.Text("Edit layout", 20, true);
        title.Margin = new Thickness(0, 0, 18, 6);
        title.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(title);
        if (_devices.Count > 1)
        {
            _devicePicker = DeckUi.Combo();
            _devicePicker.Width = 240;
            _devicePicker.Margin = new Thickness(0, 0, 12, 6);
            _devicePicker.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(_devicePicker, "Phone");
            _devicePicker.ItemsSource =
                _devices.Select(d => new Choice(d.Id.ToString(), d.Name)).ToList();
            _devicePicker.SelectedIndex = _devices.FindIndex(d => d.Id == _deviceId);
            Tip(_devicePicker, Device?.Name);
            _devicePicker.SelectionChanged += async (_, _) => await SwitchDeviceAsync();
            bar.Children.Add(_devicePicker);
        }
        else
        {
            var name = DeckUi.Text(Device?.Name ?? "Phone", 14, false, DeckUi.FaintBrush);
            name.Margin = new Thickness(0, 0, 18, 6);
            name.MaxWidth = 280;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.TextWrapping = TextWrapping.NoWrap;
            Tip(name, Device?.Name);
            name.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(name);
        }

        var reset = DeckUi.Button("Reset page");
        Tip(reset, "Reset this page to the shipped defaults");
        reset.Click += (_, _) => ResetPage();
        var revert = DeckUi.Button("Revert draft");
        revert.Click += (_, _) => Change(_loaded, rebuild: true);
        var save = DeckUi.Button("Save to phone", true);
        _save = save;
        DeckUi.PaintPrimary(save, AccentColour());
        _saveFeedback.Tick += (_, _) =>
        {
            _saveFeedback.Stop();
            save.Content = "Save to phone";
            AutomationProperties.SetName(save, "Save to phone");
            DeckUi.PaintPrimary(save, AccentColour());
        };
        save.Click += async (_, _) => await SaveAsync();
        foreach (var button in new[] { _undo, reset, revert, save })
        {
            button.Margin = new Thickness(8, 0, 0, 6);
            button.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(button);
        }

        return DeckUi.Panel(bar, DeckUi.BarBrush,
            new Thickness(16, 10, 16, 4), new Thickness(0, 0, 0, 1));
    }

    private FrameworkElement Columns()
    {
        var grid = new Grid();
        // The library and inspector keep comfortable widths the splitters
        // can trade; the phone takes whatever is left and scales to it.
        var library = new ColumnDefinition
        { Width = new GridLength(WindowLayout.EditorLibraryWidth), MaxWidth = 400 };
        var canvas = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        var inspector = new ColumnDefinition
        { Width = new GridLength(WindowLayout.EditorInspectorWidth), MaxWidth = 480 };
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
        // The canvas as one curved, darker panel: the pages segmented
        // over the phone, the dots under it, no outline anywhere.
        var centre = new Grid();
        centre.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        centre.RowDefinitions.Add(new RowDefinition
        { Height = new GridLength(1, GridUnitType.Star) });
        var pages = PageRow();
        Grid.SetRow(pages, 0);
        Grid.SetRow(_canvas, 1);
        centre.Children.Add(pages);
        centre.Children.Add(_canvas);
        var canvasPanel = DeckUi.Panel(centre, DeckUi.CanvasBrush,
            new Thickness(WindowLayout.EditorCanvasPadding, 10,
                WindowLayout.EditorCanvasPadding, 0), new Thickness(0));
        Grid.SetColumn(left, 0);
        Grid.SetColumn(canvasPanel, 2);
        Grid.SetColumn(right, 4);
        grid.Children.Add(left);
        // Each splitter trades its own column against the phone, which
        // takes whatever is left; the floors are the ones Core's column
        // arithmetic keeps, so a drag cannot squeeze a column's fields
        // out of sight, and the next window resize re-answers all three.
        grid.Children.Add(new EditorSplitter(grid, 1,
            x => library.Width = new GridLength(
                Math.Clamp(x, WindowLayout.EditorLibraryFloor, 400))));
        grid.Children.Add(canvasPanel);
        grid.Children.Add(new EditorSplitter(grid, 3,
            x => inspector.Width = new GridLength(
                Math.Clamp(grid.ActualWidth - x - 8, WindowLayout.EditorInspectorFloor, 480))));
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>Search, sections and the library, on one curved
    /// panel. The library's scroll list is the one flexible row and
    /// everything around it is compact and bounded (Core owns the
    /// arithmetic, tested): v0.7.5 let wrapping page buttons, page
    /// tools, category chips and a help paragraph take what they
    /// asked for first, and on the real PC the list itself was a
    /// sliver. The pages live over the canvas now and the help is a
    /// line in the inspector, which is what makes room for the
    /// search box without taking it from the list.</summary>
    private FrameworkElement LeftColumn()
    {
        var panel = new Grid();
        foreach (var height in new[]
                 {
                     GridLength.Auto, GridLength.Auto, GridLength.Auto,
                     new GridLength(1, GridUnitType.Star), GridLength.Auto,
                 })
        {
            panel.RowDefinitions.Add(new RowDefinition { Height = height });
        }

        var search = DeckUi.TextBox();
        _search = search;
        search.PlaceholderText = "Search tiles";
        search.Background = DeckUi.RaisedBrush;
        search.Resources["TextControlBackground"] = DeckUi.RaisedBrush;
        search.Resources["TextControlBackgroundFocused"] = DeckUi.RaisedBrush;
        search.BorderBrush = DeckUi.TransparentBrush;
        search.Margin = new Thickness(0, 0, 0, 10);
        AutomationProperties.SetName(search, "Search tiles");
        search.TextChanged += (_, _) =>
        {
            // The list under it, never the box itself: rebuilding the
            // library is deferred, and the search stands outside it.
            _query = search.Text;
            _libraryToTop = true;
            Schedule(UiRebuild.Library);
        };

        _addTile = DeckUi.Button("Add tile");
        _addTile.Margin = new Thickness(0, 10, 0, 0);
        _addTile.Click += (_, _) => AddSelectedTile();
        // A visible scrollbar, not one that appears on hover: the list
        // being scrollable is part of what it says.
        _libraryScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
        var heading = DeckUi.Text("Tiles", 16, true);
        heading.Margin = new Thickness(0, 0, 0, 10);
        var rows = new FrameworkElement[]
        {
            heading,
            search,
            CategoryChips(),
            _libraryScroll,
            _addTile,
        };
        for (var i = 0; i < rows.Length; i++)
        {
            Grid.SetRow(rows[i], i);
            panel.Children.Add(rows[i]);
        }

        return DeckUi.Panel(panel, DeckUi.PanelBrush,
            new Thickness(10, 10, 4, 10), new Thickness(0));
    }

    /// <summary>The pages, segmented over the canvas: one pill of
    /// choices, the page in force lit, Add page beside it, and — for
    /// an extra page only — one compact row of tools under it. Eight
    /// pages cannot fit a sidebar and buttons that wrapped starved
    /// the library (v0.7.5's screenshot), so the pill scrolls
    /// sideways in its own row instead: one row at three pages and at
    /// eight, every label whole, the library untouched. The third
    /// page still says "Control" (Core owns which place says what).
    /// The core three have no rename, delete or move: they are the
    /// panel, preserved.</summary>
    private FrameworkElement PageRow()
    {
        _pagePanel = new StackPanel();
        RebuildPages();
        return _pagePanel;
    }

    private void RebuildPages()
    {
        if (_pagePanel is null)
        {
            return;
        }

        _pagePanel.Children.Clear();
        var choices = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var key in _doc.Layout.PageKeys)
        {
            var chosen = key;
            var button = EditorUi.Toggle(
                EditorPages.SelectorLabel(_doc.Layout, key), singleLine: true);
            button.Margin = new Thickness(2, 0, 2, 0);
            button.Padding = new Thickness(16, 6, 16, 6);
            button.MinHeight = 36;
            button.FontSize = 13.5;
            Tip(button, _doc.Layout.PageName(key));
            button.CornerRadius = DeckUi.SegmentedItemRadius;
            EditorUi.PaintToggle(button, key == _page, filled: true, AccentColour());
            if (key != _page)
            {
                // Inside the pill, an unchosen page is words alone;
                // the pill itself is the surface.
                button.Background = DeckUi.TransparentBrush;
                button.Resources["ButtonBackgroundPointerOver"] = DeckUi.RaisedBrush;
                button.Resources["ButtonBackgroundPressed"] = DeckUi.RaisedBrush;
                button.Foreground = DeckUi.MutedBrush;
                button.Resources["ButtonForegroundPointerOver"] = DeckUi.TextBrush;
                button.Resources["ButtonForegroundPressed"] = DeckUi.TextBrush;
            }

            button.Click += (_, _) =>
            {
                if (chosen != _page)
                {
                    _page = chosen;
                    _selectedId = null;
                    _hint = null;
                    RequestRenderNow();
                    RefreshAll();
                }
            };
            choices.Children.Add(button);
        }

        var pill = new Border
        {
            Background = DeckUi.InkBrush,
            Child = choices,
            CornerRadius = DeckUi.SegmentedRadius,
            Padding = new Thickness(EditorDesign.SegmentedPadding),
        };
        var scroll = new ScrollViewer
        {
            Content = pill,
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Disabled,
            ZoomMode = ZoomMode.Disabled,
        };
        var add = DeckUi.Button("Add page");
        add.CornerRadius = DeckUi.ChipRadius;
        add.Margin = new Thickness(8, 0, 0, 0);
        add.Padding = new Thickness(14, 6, 14, 6);
        add.MinHeight = 36;
        add.VerticalAlignment = VerticalAlignment.Center;
        add.IsEnabled = _doc.Layout.PageKeys.Count < PanelLayoutRules.MaxPages;
        add.Click += async (_, _) => await AddPageAsync();
        // Every visible page can be renamed or deleted, core pages
        // included; only extras move, because core order is fixed,
        // and the last page cannot be deleted. The tools stand in
        // the page row itself, beside Add page -- the screenshot
        // had Rename and Delete floating at the far left of a
        // second row, away from the pages they act on. The pill is
        // the flexible column and scrolls sideways, so at the
        // minimum window the tools keep their room and eight pages
        // still fit one row.
        var extra = _doc.Layout.ExtraPage(_page);
        var index = extra is null
            ? -1
            : _doc.Layout.ExtraPages.ToList().FindIndex(p => p.Id == extra.Id);
        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        void Tool(string text, string tip, Action click,
            bool enabled = true, bool danger = false)
        {
            var button = DeckUi.Button(text, false, danger);
            button.CornerRadius = DeckUi.ChipRadius;
            button.Margin = new Thickness(6, 0, 0, 0);
            button.Padding = new Thickness(12, 5, 12, 5);
            button.MinHeight = 36;
            button.VerticalAlignment = VerticalAlignment.Center;
            Tip(button, tip);
            AutomationProperties.SetName(button, tip);
            button.IsEnabled = enabled;
            button.Click += (_, _) => click();
            tools.Children.Add(button);
        }

        var page = _page;
        Tool("Rename", "Rename page", () => _ = RenamePageAsync(page));
        if (extra is not null)
        {
            Tool("\u2039", "Move page earlier", () => Change(_doc with
            {
                Layout = ExtraPageRules.Move(_doc.Layout, extra.Id, -1),
            }, rebuild: true), index > 0);
            Tool("\u203a", "Move page later", () => Change(_doc with
            {
                Layout = ExtraPageRules.Move(_doc.Layout, extra.Id, 1),
            }, rebuild: true), index < _doc.Layout.ExtraPages.Count - 1);
        }

        Tool("Delete",
            _doc.Layout.PageKeys.Count <= 1
                ? "A panel keeps at least one page"
                : "Delete page",
            () => _ = DeletePageAsync(page),
            _doc.Layout.PageKeys.Count > 1, danger: true);
        var row = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(scroll, 0);
        Grid.SetColumn(tools, 1);
        Grid.SetColumn(add, 2);
        row.Children.Add(scroll);
        row.Children.Add(tools);
        row.Children.Add(add);
        _pagePanel.Children.Add(row);
        RefreshTabs();
    }

    private async Task RenamePageAsync(string key)
    {
        if (await DeckUi.PromptTextAsync(this, "Rename page",
                "The name the panel shows for this page.", _doc.Layout.PageName(key),
                PanelLayoutRules.MaxPageNameLength) is { } name)
        {
            var layout = PageRules.Rename(_doc.Layout, key, name);
            if (layout == _doc.Layout && name.Trim() != _doc.Layout.PageName(key))
            {
                await DeckUi.MessageAsync(this, "Rename page",
                    "Give the page a name of at most 24 characters.");
            }
            else
            {
                Change(_doc with { Layout = layout }, rebuild: true);
            }
        }
    }

    private async Task DeletePageAsync(string key)
    {
        if (_doc.Layout.PageKeys.Count <= PanelLayoutRules.MinPages
            || !await DeckUi.ConfirmAsync(this, "Delete page",
                $"Delete {_doc.Layout.PageName(key)} and its tiles from this draft? "
                + "Undo brings it back until you save. A panel keeps at "
                + "least one page.", "Delete page", true))
        {
            return;
        }

        var layout = PageRules.Delete(_doc.Layout, key);
        if (layout == _doc.Layout)
        {
            return;
        }

        _page = layout.PageKeys[0];
        _selectedId = null;
        _librarySelection = null;
        _libraryPreview = false;
        // Validation would clear a deleted extra start page anyway;
        // the draft says so at once. A deleted core start page falls
        // back in Core's StartPageKey order.
        Change(_doc with
        {
            Layout = layout,
            Settings = _doc.Settings.StartPageId == key
                ? _doc.Settings with { StartPageId = null }
                : _doc.Settings,
        }, rebuild: true);
        RequestRenderNow();
    }

    private async Task AddPageAsync()
    {
        var suggested = $"Page {_doc.Layout.PageKeys.Count + 1}";
        if (await DeckUi.PromptTextAsync(this, "Add page",
                "A new page, up to eight visible pages in all. "
                + "The phone swipes through them in this order.",
                suggested, PanelLayoutRules.MaxPageNameLength) is not { } name)
        {
            return;
        }

        var id = PanelLayoutRules.NewExtraPageId();
        var layout = ExtraPageRules.Add(_doc.Layout, name, id);
        if (layout == _doc.Layout)
        {
            await DeckUi.MessageAsync(this, "Add page",
                "Give the page a name of at most 24 characters.");
            return;
        }

        _page = id;
        _selectedId = null;
        Change(_doc with { Layout = layout }, rebuild: true);
        RequestRenderNow();
    }

    /// <summary>The library's six sections in a fixed three-by-two
    /// grid: all in sight, two rows at every width. Wrapping chips
    /// took three rows in the screenshot and a different number at
    /// every column width. At the chosen library each cell is about
    /// 70 units -- "Commands" at 12 units with 2 of padding fits
    /// whole, on one line.</summary>
    private FrameworkElement CategoryChips()
    {
        var chips = new Grid { Margin = new Thickness(0, 0, 6, 6) };
        for (var column = 0; column < 3; column++)
        {
            chips.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (var row = 0; row < 2; row++)
        {
            chips.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        var index = 0;
        foreach (var category in TileLibrary.Categories)
        {
            var chosen = category;
            var button = EditorUi.Toggle(TileLibrary.Label(category), singleLine: true);
            button.Margin = new Thickness(index % 3 == 0 ? 0 : 4, 0, 0, 4);
            button.Padding = new Thickness(2, 5, 2, 5);
            button.MinHeight = 32;
            button.FontSize = 12;
            button.Click += (_, _) =>
            {
                _category = chosen;
                // A new section is no pick at all: the old section's
                // card cannot stay lit, and its preview cannot stay
                // in the inspector. A placed tile stays chosen.
                _librarySelection = null;
                _libraryPreview = false;
                if (_search is not null && _search.Text.Length > 0)
                {
                    // A section asked for by name ends the search; the
                    // box's own event schedules the same rebuild.
                    _search.Text = string.Empty;
                    _query = string.Empty;
                }

                _libraryToTop = true;
                RefreshTabs();
                Schedule(UiRebuild.Library | UiRebuild.Inspector);
            };
            Grid.SetColumn(button, index % 3);
            Grid.SetRow(button, index / 3);
            index++;
            _categoryButtons[category] = button;
            chips.Children.Add(button);
        }

        return chips;
    }

    private FrameworkElement RightColumn()
    {
        var panel = new Grid();
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition
        { Height = new GridLength(1, GridUnitType.Star) });
        var heading = DeckUi.Text("Inspector", 16, true);
        heading.Margin = new Thickness(0, 0, 0, 6);
        Grid.SetRow(heading, 0);
        Grid.SetRow(_inspectorScroll, 1);
        panel.Children.Add(heading);
        panel.Children.Add(_inspectorScroll);
        return DeckUi.Panel(panel, DeckUi.PanelBrush,
            new Thickness(12, 10, 4, 10), new Thickness(0));
    }

    /// <summary>What is in force, said by the buttons themselves.</summary>
    private void RefreshTabs()
    {
        if (_tileTab is not null && _appearanceTab is not null)
        {
            EditorUi.PaintToggle(_tileTab, !_appearance, filled: true, AccentColour());
            EditorUi.PaintToggle(_appearanceTab, _appearance, filled: true, AccentColour());
            foreach (var (button, active) in new[]
                     { (_tileTab, !_appearance), (_appearanceTab, _appearance) })
            {
                if (!active)
                {
                    button.Background = DeckUi.TransparentBrush;
                    button.Resources["ButtonBackgroundPointerOver"] = DeckUi.RaisedBrush;
                    button.Resources["ButtonBackgroundPressed"] = DeckUi.RaisedBrush;
                }
            }
        }

        foreach (var (category, button) in _categoryButtons)
        {
            EditorUi.PaintToggle(button, category == _category, filled: false, AccentColour());
        }
    }

    // -- state -------------------------------------------------------------

    private void RefreshAll()
    {
        RefreshTabs();
        RefreshCanvas();
        Schedule(UiRebuild.Library | UiRebuild.Inspector | UiRebuild.Pages);
        UpdateStatus();
    }

    /// <summary>The deck's own accent, the editor's one accent too:
    /// Save, Edit, the page and tab in force and the canvas ring all
    /// wear it, where the screenshot had a purple phone arguing with
    /// a bright blue agent.</summary>
    private Windows.UI.Color AccentColour() => LayoutCanvas.Colour(
        PanelConfigRules.EffectiveAccent(_doc.Settings), DeckUi.BlueBrush.Color);

    private void RefreshCanvas()
    {
        var accent = PanelConfigRules.EffectiveAccent(_doc.Settings);
        if (accent != _accentShown)
        {
            // The accent moved (a preset, a picked colour, another
            // phone): the chrome follows at once. The inspector is
            // never rebuilt for this — a colour field may be inside
            // its own event — and the pages are deferred as always.
            _accentShown = accent;
            if (_save is not null && !_saveFeedback.IsEnabled)
            {
                DeckUi.PaintPrimary(_save, AccentColour());
            }

            RefreshTabs();
            Schedule(UiRebuild.Pages | UiRebuild.Library);
        }

        _canvas.Page = _doc.Layout.Page(_page);
        _canvas.Settings = _doc.Settings;
        _canvas.DeckName = _doc.Name;
        _canvas.PageName = _doc.Layout.PageName(_page);
        _canvas.SelectedId = _selectedId;
        _canvas.Phone = _doc.Phone;
        _canvas.InvalidateVisual();
        _undo.IsEnabled = _undoStack.Count > 0;
    }

    // -- the phone-rendered preview ---------------------------------------

    /// <summary>This draft and page as the phone's current render
    /// request, now: on open, a page or device switch, a save, and
    /// when the debounce settles. The same draft again is the same
    /// request in Core, so this never asks the phone twice; a draft
    /// that is not a valid panel yet is not asked for at all, and the
    /// status line says so over the last pictures.</summary>
    private void RequestRenderNow()
    {
        _renderDebounce.Stop();
        _renderRequestId = _server.EditorRenders.SetRequest(_deviceId, _page, _doc);
        _renderDraftValid = _renderRequestId is not null;
        RefreshRenderImages();
    }

    /// <summary>The draft moved: ask the phone again once the changes
    /// settle, rather than on every keystroke. Every draft mutation
    /// comes through here — the undoable change, the text fields that
    /// apply as they are typed, and undo itself.</summary>
    private void DraftChanged()
    {
        _renderDebounce.Stop();
        _renderDebounce.Start();
    }

    private void RefreshRenderImages()
    {
        // The counter first: a render landing between the two reads
        // leaves the counter behind the snapshot, so the next poll
        // simply brings the same pictures over again.
        _renderVersion = _server.EditorRenders.Version;
        _phoneImages.Update(_server.EditorRenders.Snapshot(_deviceId));
    }

    /// <summary>Whose picture is on the canvas, in Core's tested words:
    /// current only when the finished render is this exact draft and
    /// page, with no change still debouncing.</summary>
    private string RenderStatusText()
    {
        var tiles = _doc.Layout.Page(_page).Tiles;
        var snapshot = _phoneImages.Snapshot;
        var shown = tiles.Count(tile => _phoneImages.Image(_page, tile.Id) is not null);
        var current = _renderDraftValid && !_renderDebounce.IsEnabled
            && _renderRequestId is not null
            && snapshot.RequestId == _renderRequestId
            && snapshot.Page == _page && snapshot.IsComplete;
        return EditorRenderStatus.Text(
            Connected, _renderDraftValid, current, shown == tiles.Count, shown > 0);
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
        if (_doc.Layout.PageByKey(_page) is null)
        {
            _page = _doc.Layout.PageKeys.FirstOrDefault() ?? "home";
        }
        if (_selectedId is not null && Selected is null)
        {
            _selectedId = null;
        }

        DraftChanged();
        RefreshCanvas();
        Schedule(rebuild
            ? UiRebuild.Library | UiRebuild.Inspector | UiRebuild.Pages
            : UiRebuild.Library);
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
        if (_doc.Layout.PageByKey(_page) is null)
        {
            _page = _doc.Layout.PageKeys.FirstOrDefault() ?? "home";
        }
        if (_selectedId is not null && Selected is null)
        {
            _selectedId = null;
        }

        _hint = null;
        DraftChanged();
        RefreshAll();
    }

    private void ResetPage()
    {
        var defaults = PanelLayoutRules.Defaults(
            _doc.Settings.ControlIds, _doc.Settings.HomeShortcutIds);
        _selectedId = null;
        // A core page goes back to the shipped one; an extra page has
        // no shipped one, so resetting it empties it, undoably.
        Change(_doc with
        {
            Layout = _doc.Layout.WithPage(_page,
                defaults.PageByKey(_page) ?? new PageLayout([])),
        }, rebuild: true);
        _hint = defaults.PageByKey(_page) is not null
            ? $"{_doc.Layout.PageName(_page)} is back to the shipped page. "
              + "Undo brings the draft back."
            : $"{_doc.Layout.PageName(_page)} is empty. Undo brings the draft back.";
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

    private PanelConfigDocument WithConfig(string id, TileConfig config) =>
        DraftWithConfig(_doc, _page, id, config);

    private static PanelConfigDocument DraftWithConfig(
        PanelConfigDocument draft, string page, string id, TileConfig config) => draft with
        {
            Layout = draft.Layout.WithPage(page, new PageLayout(draft.Layout.Page(page).Tiles
            .Select(tile => tile.Id == id ? tile with { Config = config } : tile).ToList())),
        };

    private async Task SwitchDeviceAsync()
    {
        var picker = _devicePicker;
        if (_switching || picker?.SelectedItem is not Choice choice
            || !Guid.TryParse(choice.Value, out var id) || id == _deviceId)
        {
            return;
        }

        // Held for the whole question, so no second selection change
        // can start a switch of its own while this one is answered.
        _switching = true;
        try
        {
            if (Dirty && !await DeckUi.ConfirmAsync(this, "Edit layout",
                    "This draft has unsaved changes. Switch phone and discard them?",
                    "Discard changes", true))
            {
                picker.SelectedIndex = _devices.FindIndex(d => d.Id == _deviceId);
                return;
            }

            _deviceId = id;
            _hint = null;
            Tip(picker, Device?.Name);
            LoadDevice();
            RequestRenderNow();
            RefreshAll();
        }
        finally
        {
            _switching = false;
        }
    }

    /// <summary>A tile's icon picture: a custom icon by its opaque id
    /// (picked on either side, synced through the store), or a PC
    /// app's own logo when the tile carries no custom one. Themed to
    /// the tile's accent unless the tile says original colours, and
    /// cached by everything that could change the picture. A missing
    /// picture is not cached: the phone may upload it while this is
    /// open.</summary>
    private ImageSource? IconFor(PanelTile tile, string? logoId)
    {
        if (logoId == "none")
        {
            return null;
        }

        var accent = tile.Config.ThemeAccent
            ?? PanelConfigRules.EffectiveAccent(_doc.Settings);
        var key = $"{_deviceId:N}|{logoId ?? tile.Config.AppId ?? tile.Config.TaskbarId}|"
            + $"{tile.Config.IconThemed}|{accent}";
        if (_icons.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var bytes = logoId is not null
            ? _server.TileIcons.Get(_deviceId, logoId)
            : tile.Kind == TileKind.PcApp && tile.Config.AppId is { } appId
                ? _server.CustomAppIconPng(appId)
                : tile.Kind == TileKind.TaskbarApp && tile.Config.TaskbarId is { } taskbarId
                    ? _server.TaskbarIconPng(taskbarId)
                    : null;
        var image = TilePreview.Image(bytes, tile.Config.IconThemed, accent);
        if (image is not null)
        {
            _icons[key] = image;
        }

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
        var offset = _libraryToTop ? 0 : _libraryScroll.VerticalOffset;
        _libraryToTop = false;
        _libraryButtons.Clear();
        _manageFirst = _manageSecond = null;
        var content = new StackPanel { Margin = new Thickness(0, 2, 8, 16) };
        // Arrows walk the entries and the focused one is scrolled
        // into sight by the viewer; Tab reaches them too.
        content.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
        if (!string.IsNullOrWhiteSpace(_query))
        {
            // The whole catalogue, every section, PC apps and commands
            // included: a search that only looked in the open section
            // would answer "no such tile" for a tile one chip away.
            // Each result says its section, and clearing the box is
            // the sections exactly as they were.
            var found = SearchItems();
            if (found.Count == 0)
            {
                content.Children.Add(Small($"No tiles match \"{_query.Trim()}\"."));
            }

            foreach (var item in found)
            {
                content.Children.Add(LibraryButton(item));
            }
        }
        else
        {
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
        }

        // Keep an explicit pick chosen across a rebuild, and only
        // that: no first entry picked for the user, which is how a
        // card stayed lit beside a chosen canvas tile. A pick this
        // list no longer offers (a search, a removed app) is gone,
        // preview and all.
        _librarySelection =
            _libraryButtons.FirstOrDefault(b => b.Item.Key == _librarySelection?.Key).Item;
        if (_librarySelection is null && _libraryPreview)
        {
            _libraryPreview = false;
            Schedule(UiRebuild.Inspector);
        }

        RefreshLibrarySelection();
        _libraryScroll.Content = content;
        RestoreScroll(_libraryScroll, Math.Max(0, offset));
    }

    /// <summary>A rebuilt column keeps its place: the offset is put back
    /// once the new content has been measured, or the scroll viewer would
    /// clamp it against a height it has not seen yet.</summary>
    private static void RestoreScroll(ScrollViewer scroll, double offset)
    {
        // Zero is put back too: a new library section starts at its
        // top, never at the last section's offset.
        scroll.DispatcherQueue.TryEnqueue(
            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                scroll.UpdateLayout();
                scroll.ChangeView(null, offset, null, disableAnimation: true);
            });
    }

    /// <summary>One section's whole catalogue. Nothing here looks at
    /// the page: every built-in card is offered on every page however
    /// many of it are already placed, and adding a tile never takes
    /// its entry away — only a full grid refuses a placement, said at
    /// the add. The two card pairs that share a tile title are told
    /// apart by their catalogue labels alone.</summary>
    private IReadOnlyList<LibraryItem> LibraryItems() => LibraryItems(_category);

    private IReadOnlyList<LibraryItem> LibraryItems(TileLibraryCategory category) =>
        (category switch
        {
            TileLibraryCategory.Cards => TileCatalogue.Cards(_doc.Settings.HomeShortcutIds),
            TileLibraryCategory.Actions => TileCatalogue.Actions(),
            // One entry per metric and style: choosing "CPU — Graph"
            // adds the graph, never a silent number.
            TileLibraryCategory.Stats => TileCatalogue.Stats(_drives),
            TileLibraryCategory.Notes => TileCatalogue.Notes(),
            _ => (IReadOnlyList<CatalogueEntry>)[],
        })
        // One CPU card offered, not two. Home's CPU and System's CPU
        // history were different kinds drawn differently for the same
        // reading; both kinds now render the one CPU design (the
        // phone's, and this preview's), a saved history tile keeps
        // its kind, place and elements, and the catalogue simply
        // stops offering the duplicate — the card below can be sized
        // to the wide graph it used to be.
        .Where(entry => entry.Kind != TileKind.CpuHistory)
        .Select(entry => new LibraryItem(
            entry.Key,
            entry.Kind == TileKind.Cpu ? "CPU" : entry.Label,
            entry.Kind == TileKind.Cpu
                ? "Percent, history graph and temperature when available"
                : entry.Detail,
            entry.Kind, entry.Config)).ToList();

    /// <summary>Every tile there is that answers the search, section
    /// said in each result: the static catalogue whole, the PC apps
    /// registered here and every command, built-in and made.</summary>
    private IReadOnlyList<LibraryItem> SearchItems()
    {
        var all = new List<(string Section, LibraryItem Item)>();
        foreach (var category in TileLibrary.Categories)
        {
            var section = TileLibrary.Label(category);
            all.AddRange((category switch
            {
                TileLibraryCategory.PcApps =>
                    _server.CustomApps.Apps.Select(AppItem),
                TileLibraryCategory.Commands => CommandRules.Builtins
                    .Concat(_server.Commands.Custom.Select(CommandRules.Definition))
                    .Select(CommandItem),
                _ => LibraryItems(category).AsEnumerable(),
            }).Select(item => (section, item)));
        }

        return all
            .Where(pair => EditorCoordinates.MatchesSearch(
                _query, pair.Item.Title, pair.Item.Detail, pair.Section))
            .Select(pair => pair.Item with
            {
                Detail = string.IsNullOrWhiteSpace(pair.Item.Detail)
                    ? pair.Section
                    : $"{pair.Section} · {pair.Item.Detail}",
            })
            .ToList();
    }

    private static Symbol LibrarySymbol(TileKind kind) => kind switch
    {
        TileKind.Clock => Symbol.Clock,
        // Not Symbol.Target: it rendered as a tofu box for CPU in
        // the real Windows 10 screenshot. The exact font/template
        // reason is unknown; Setting is a long-standing classic
        // symbol, as are the others here.
        TileKind.Cpu or TileKind.CpuHistory or TileKind.Gpu => Symbol.Setting,
        TileKind.Memory or TileKind.SystemMemory => Symbol.Calculator,
        TileKind.Network or TileKind.SystemNetwork => Symbol.Globe,
        TileKind.Media => Symbol.MusicInfo,
        TileKind.Shortcuts or TileKind.Action or TileKind.WindowsControl => Symbol.AllApps,
        TileKind.Volume or TileKind.AppVolume => Symbol.Volume,
        TileKind.Storage => Symbol.Folder,
        TileKind.Processes => Symbol.List,
        TileKind.Brightness or TileKind.BrightnessMixer => Symbol.Highlight,
        TileKind.Note => Symbol.Memo,
        TileKind.PcApp or TileKind.TaskbarApp => Symbol.NewWindow,
        TileKind.Command => Symbol.Keyboard,
        _ => Symbol.ShowResults,
    };

    /// <summary>One offered tile: icon, name and what it is. A click
    /// shows its actual sample in the inspector; dragging it onto
    /// the phone places it, with the canvas ghost saying whether it
    /// fits. Double-click and the quiet button under the list stay
    /// as the keyboard-accessible first-free-space fallback.</summary>
    private Button LibraryButton(LibraryItem item)
    {
        // Icon and name only, the name whole and wrapping: the
        // screenshot's ellipses ("Memory - number +...") hid
        // exactly the words that tell the card pairs apart, and a
        // description under every card was the height that did it.
        // The description lives in the preview on the right.
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = DeckUi.Text(item.Title, 13.5, true);
        title.TextAlignment = TextAlignment.Left;
        words.Children.Add(title);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        var icon = DeckUi.Icon(LibrarySymbol(item.Kind));
        icon.Foreground = DeckUi.MutedBrush;
        icon.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(words, 1);
        row.Children.Add(icon);
        row.Children.Add(words);
        var button = DeckUi.Button(item.Title);
        button.Content = row;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.CornerRadius = new CornerRadius(EditorDesign.CardRadius);
        button.Margin = new Thickness(0, 2, 0, 2);
        button.Padding = new Thickness(9, 6, 9, 6);
        button.MinHeight = 40;
        Tip(button, item.Title);
        AutomationProperties.SetName(button, item.Title);
        button.Click += (_, _) =>
        {
            // The release that ended a drag is not also a click.
            if (DateTime.UtcNow - _dragEndedAt < TimeSpan.FromMilliseconds(350))
            {
                return;
            }

            SelectLibrary(item);
        };
        AttachLibraryDrag(button, item);
        button.DoubleTapped += (_, _) =>
        {
            SelectLibrary(item);
            AddSelectedTile();
        };
        _libraryButtons.Add((item, button));
        return button;
    }

    /// <summary>
    /// A library card dragged by hand. On the real PC the stock
    /// path (a Button with CanDrag/DragStarting inside a
    /// ScrollViewer, dropping on the canvas) did not drag, while
    /// click preview worked. No drag-event instrumentation was
    /// present, so exactly where that path failed is unknown;
    /// button/scroll-viewer pointer handling is a plausible
    /// suspect, not an established cause. This is basic
    /// pointer events instead, heard with handledEventsToo so the
    /// button marking them handled cannot starve them: a press
    /// remembers the card, seven units of travel make it a drag
    /// (under that it is still the click), capture keeps the
    /// pointer across every column, a label ghost follows it on
    /// the window overlay and the canvas draws the exact drop
    /// rectangle, and the drop is revalidated in
    /// <see cref="AddTileAt"/> against the draft in force. Touch
    /// is left to the scroll viewer, so the list still pans by
    /// finger; wheel and scrollbar were never in the way of a
    /// mouse. Fixed log words only: the kind, never a label.
    /// </summary>
    private void AttachLibraryDrag(Button button, LibraryItem item)
    {
        button.AddHandler(UIElement.PointerPressedEvent,
            new PointerEventHandler((_, e) =>
            {
                if (_dragItem is not null
                    || e.Pointer.PointerDeviceType == PointerDeviceType.Touch
                    || (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
                        && !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed))
                {
                    return;
                }

                _dragItem = item;
                _dragPointer = e.Pointer.PointerId;
                _dragStart = e.GetCurrentPoint(_root).Position;
                _dragActive = false;
                _dragRect = null;
                _dragFits = false;
            }), true);
        button.AddHandler(UIElement.PointerMovedEvent,
            new PointerEventHandler((_, e) =>
            {
                if (_dragItem != item || e.Pointer.PointerId != _dragPointer)
                {
                    return;
                }

                var point = e.GetCurrentPoint(_root).Position;
                if (!_dragActive)
                {
                    var x = point.X - _dragStart.X;
                    var y = point.Y - _dragStart.Y;
                    if (x * x + y * y < 49)
                    {
                        return;
                    }

                    _dragActive = true;
                    _ = button.CapturePointer(e.Pointer);
                    _canvas.BeginLibraryDrag(item.Kind);
                    _dragGhost = new Border
                    {
                        Background = DeckUi.HoverBrush,
                        Child = DeckUi.Text(item.Title, 13, true),
                        CornerRadius = new CornerRadius(10),
                        Opacity = 0.94,
                        Padding = new Thickness(12, 7, 12, 7),
                    };
                    _dragOverlay.Children.Add(_dragGhost);
                    _server.Log.Write(AgentLogLevel.Info, "library-drag",
                        $"kind={item.Kind} outcome=started");
                }

                Canvas.SetLeft(_dragGhost, point.X + 14);
                Canvas.SetTop(_dragGhost, point.Y + 16);
                var onCanvas = e.GetCurrentPoint(_canvas).Position;
                if (onCanvas.X >= 0 && onCanvas.Y >= 0
                    && onCanvas.X <= _canvas.ActualWidth
                    && onCanvas.Y <= _canvas.ActualHeight)
                {
                    (_dragRect, _dragFits) = _canvas.UpdateLibraryDrag(onCanvas);
                }
                else
                {
                    _dragRect = null;
                    _dragFits = false;
                    _canvas.ClearLibraryDrag();
                }

                e.Handled = true;
            }), true);
        void End(PointerRoutedEventArgs e, bool drop)
        {
            if (_dragItem != item || e.Pointer.PointerId != _dragPointer)
            {
                return;
            }

            var (active, rect, fits) = (_dragActive, _dragRect, _dragFits);
            _dragItem = null;
            _dragPointer = null;
            _dragActive = false;
            _dragRect = null;
            _dragFits = false;
            if (_dragGhost is not null)
            {
                _dragOverlay.Children.Remove(_dragGhost);
                _dragGhost = null;
            }

            _canvas.EndLibraryDrag();
            button.ReleasePointerCapture(e.Pointer);
            if (!active)
            {
                return;
            }

            _dragEndedAt = DateTime.UtcNow;
            _server.Log.Write(AgentLogLevel.Info, "library-drag",
                $"kind={item.Kind} outcome="
                + (drop && fits && rect is not null ? "dropped"
                    : drop && rect is not null ? "refused" : "cancelled"));
            if (drop && fits && rect is { } place)
            {
                AddTileAt(item, place);
            }
        }

        button.AddHandler(UIElement.PointerReleasedEvent,
            new PointerEventHandler((_, e) => End(e, drop: true)), true);
        button.AddHandler(UIElement.PointerCanceledEvent,
            new PointerEventHandler((_, e) => End(e, drop: false)), true);
        button.AddHandler(UIElement.PointerCaptureLostEvent,
            new PointerEventHandler((_, e) => End(e, drop: false)), true);
    }

    private void RefreshLibrarySelection()
    {
        foreach (var (item, button) in _libraryButtons)
        {
            // One selection in the whole editor: this is lit only
            // while no canvas tile is, and the other way round.
            EditorUi.PaintLibrary(button, item.Key == _librarySelection?.Key);
        }

        _addTile.IsEnabled = _librarySelection is not null;
        // Short on the button, whole in the tooltip: the long form
        // ellipsized in the screenshot, and the chosen tile is lit
        // in the list above anyway.
        var text = _librarySelection is { } chosen
            ? $"Add {chosen.Title} to first free space"
            : "Add to first free space";
        _addTile.Content = "Add to first free space";
        Tip(_addTile, text);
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
        _manageFirst = DeckUi.Button(first);
        _manageFirst.Margin = new Thickness(0, 0, 4, 0);
        _manageFirst.Click += (_, _) => onFirst();
        _manageSecond = DeckUi.Button(second, false, true);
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
        var add = DeckUi.Button("Add PC app…");
        add.Margin = new Thickness(0, 2, 0, 8);
        add.IsEnabled = _server.CustomApps.Apps.Count < CustomAppRules.MaxApps;
        add.Click += async (_, _) =>
        {
            if (await PcAppManager.AddAsync(this, _server) is { } added)
            {
                SelectLibrary(AppItem(added));
                Schedule(UiRebuild.Library);
            }
        };
        content.Children.Add(add);
        content.Children.Add(Small(
            "Program files only, no arguments; the phone never sees the path. "
            + "Tap again closes gracefully."));
        if (_server.CustomApps.LoadWarning is { } warning)
        {
            content.Children.Add(Small(warning, DeckUi.AmberBrush));
        }

        if (_server.CustomApps.Apps.Count == 0)
        {
            content.Children.Add(Small("No PC apps yet."));
        }

        foreach (var app in _server.CustomApps.Apps)
        {
            content.Children.Add(LibraryButton(AppItem(app)));
        }

        content.Children.Add(ManageRow("Rename app", "Remove app",
            () => _ = RenamePcAppAsync(),
            () => _ = RemovePcAppAsync()));
    }

    private async Task RenamePcAppAsync()
    {
        if (_librarySelection?.AppId is { } id
            && await PcAppManager.RenameAsync(this, _server, id))
        {
            Schedule(UiRebuild.Library | UiRebuild.Inspector);
        }
    }

    private async Task RemovePcAppAsync()
    {
        if (_librarySelection?.AppId is { } id
            && await PcAppManager.ConfirmRemoveAsync(this, _server, id))
        {
            _librarySelection = null;
            _libraryPreview = false;
            _icons.Clear();
            Schedule(UiRebuild.Library | UiRebuild.Inspector);
        }
    }

    private static LibraryItem AppItem(CustomApp app)
    {
        // The file's name, so two similar labels can be told apart at
        // the PC. The folder it is in is shown nowhere.
        var entry = TileCatalogue.PcApp(
            app.Id, app.Label, System.IO.Path.GetFileName(app.ExecutablePath));
        return new LibraryItem(entry.Key, entry.Label, entry.Detail, entry.Kind,
            entry.Config, AppId: app.Id);
    }

    /// <summary>Windows shortcuts and the hotkeys made here. A tile sends
    /// the chord and says so; it never claims what Windows did with it.</summary>
    private void BuildCommands(StackPanel content)
    {
        var add = DeckUi.Button("New hotkey…");
        add.Margin = new Thickness(0, 2, 0, 8);
        add.IsEnabled = _server.Commands.Custom.Count < CommandRules.MaxCustomCommands;
        add.Click += async (_, _) => await NewHotkeyAsync();
        content.Children.Add(add);
        content.Children.Add(Small(
            "Made on this PC; the phone only taps these. A tile reports the "
            + "shortcut sent, never a recording started."));
        if (_server.Commands.LoadWarning is { } warning)
        {
            content.Children.Add(Small(warning, DeckUi.AmberBrush));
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
"None yet."));
        }

        foreach (var command in _server.Commands.Custom.Select(CommandRules.Definition))
        {
            content.Children.Add(LibraryButton(CommandItem(command)));
        }

        content.Children.Add(ManageRow("Edit hotkey", "Remove",
            () => _ = EditHotkeyAsync(), () => _ = RemoveHotkeyAsync()));
    }

    private static LibraryItem CommandItem(CommandDefinition command)
    {
        var entry = TileCatalogue.Command(command);
        return new LibraryItem(entry.Key, entry.Label, entry.Detail, entry.Kind,
            entry.Config, Command: command);
    }

    private async Task NewHotkeyAsync()
    {
        if (await HotkeyDialog.AskAsync(this) is not { } chosen)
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
            await CommandsSaveFailedAsync();
            return;
        }

        if (problem is not null || added is null)
        {
            await DeckUi.MessageAsync(this, "New hotkey",
                problem ?? "That command could not be made.");
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-added",
            $"count={_server.Commands.Custom.Count}");
        SelectLibrary(CommandItem(CommandRules.Definition(added)));
        Schedule(UiRebuild.Library);
    }

    private async Task EditHotkeyAsync()
    {
        if (_librarySelection?.Command is not { Kind: CommandRules.HotkeyKind } chosen
            || _server.Commands.Custom.FirstOrDefault(c => c.Id == chosen.Id) is not { } existing
            || await HotkeyDialog.AskAsync(this, existing) is not { } edited)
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
            await CommandsSaveFailedAsync();
            return;
        }

        if (problem is not null)
        {
            await DeckUi.MessageAsync(this, "Edit hotkey", problem);
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-edited",
            $"count={_server.Commands.Custom.Count}");
        var command = _server.Commands.Lookup(existing.Id).Command!;
        _librarySelection = CommandItem(command);
        // Tiles in this draft that name it read the new words; a title
        // the user overrode stays theirs. One undoable change, or none.
        var layout = _doc.Layout;
        foreach (var page in layout.PageKeys)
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

    private async Task RemoveHotkeyAsync()
    {
        if (_librarySelection?.Command is not { Kind: CommandRules.HotkeyKind } command)
        {
            return;
        }

        if (!await DeckUi.ConfirmAsync(this, "Remove command",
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
            await CommandsSaveFailedAsync();
            return;
        }

        _server.Log.Write(AgentLogLevel.Info, "command-removed",
            $"count={_server.Commands.Custom.Count}");
        _librarySelection = null;
        _libraryPreview = false;
        Schedule(UiRebuild.Library | UiRebuild.Inspector);
    }

    private async Task CommandsSaveFailedAsync()
    {
        _server.Log.Write(AgentLogLevel.Warning, "commands-save-failed");
        await DeckUi.MessageAsync(this, "ol-DeckAgent",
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
        _librarySelection = null;
        _libraryPreview = false;
        _hint = null;
        Change(_doc with { Layout = _doc.Layout.WithPage(_page, layout) }, rebuild: true);
        RefreshTabs();
    }

    /// <summary>A dropped library tile at the ghost's rectangle,
    /// re-checked here against the draft in force: a drag is never
    /// trusted over Core validation.</summary>
    private void AddTileAt(LibraryItem item, GridRect rect)
    {
        var page = _doc.Layout.Page(_page);
        var id = $"tile.{Guid.NewGuid():N}";
        if (page.Tiles.Count >= PanelLayoutRules.MaxTilesPerPage
            || page.Tiles.Any(tile => tile.Rect.Overlaps(rect))
            || PanelLayoutRules.ValidTile(
                new PanelTile(id, item.Kind, rect, item.Config)) is not { } placed)
        {
            _hint = "That tile does not fit there.";
            _hintTicks = 0;
            UpdateStatus();
            return;
        }

        _selectedId = id;
        _librarySelection = null;
        _libraryPreview = false;
        _hint = null;
        Change(_doc with
        {
            Layout = _doc.Layout.WithPage(
                _page, new PageLayout([.. page.Tiles, placed])),
        }, rebuild: true);
    }

    // -- inspector ---------------------------------------------------------

    private void RebuildInspector()
    {
        // The inspector is the selected tile (or a clicked library
        // tile's sample) only. Appearance has its own page, rebuilt
        // on the same deferred pass when it is showing.
        var showing = _libraryPreview && _librarySelection is { } preview
            ? $"library:{preview.Key}"
            : _selectedId ?? "none";
        var offset = showing == _inspectorFor ? _inspectorScroll.VerticalOffset : 0;
        _inspectorFor = showing;
        _tileX = _tileY = null;
        _tilePositionId = null;
        // 14 on the right is the scrollbar's lane, named in Core's
        // content arithmetic: no row may spend it.
        var content = new StackPanel { Margin = new Thickness(0, 4, 14, 20) };
        BuildTileInspector(content);
        _inspectorScroll.Content = content;
        RestoreScroll(_inspectorScroll, offset);
        if (_appearance && _appearanceScroll is not null)
        {
            var page = new StackPanel
            {
                Margin = new Thickness(36, 28, 36, 40),
                MaxWidth = 680,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            var title = DeckUi.Text("Appearance & deck", 26, true);
            page.Children.Add(title);
            page.Children.Add(Small(
                "The whole deck: name, colours, panel, clock and idle. "
                + "Tile settings stay in the Layout inspector."));
            BuildAppearance(page);
            _appearanceScroll.Content = page;
        }
    }

    /// <summary>A clicked library tile as it will look: the actual
    /// sample tile drawn by the shared renderer (sample values, the
    /// deck's colours and settings), not a text description. It is
    /// the labelled PC approximation, because a tile not yet in the
    /// draft has no phone-rendered picture (the phone renders whole
    /// drafts; a loose library tile would be a protocol change).
    /// The whole content width, height from the tile's real aspect
    /// through Core -- cells are not square, and the old 1.55
    /// factor in a fixed 176 canvas squished Now playing to a
    /// 248x70 strip in the screenshot.</summary>
    private void BuildLibraryPreview(StackPanel content, LibraryItem item)
    {
        var heading = DeckUi.Text(item.Title, 19, true);
        heading.Margin = new Thickness(0, 2, 0, 2);
        content.Children.Add(heading);
        if (!string.IsNullOrWhiteSpace(item.Detail))
        {
            content.Children.Add(Small(item.Detail));
        }

        var (width, height) = PanelLayoutRules.DefaultSize(item.Kind);
        var tile = new PanelTile("library-preview", item.Kind,
            new GridRect(0, 0, width, height), item.Config);
        var canvas = new Canvas { Height = 120, Margin = new Thickness(0, 12, 0, 4) };
        AutomationProperties.SetName(canvas, $"{item.Title} sample preview");
        void Draw()
        {
            if (canvas.ActualWidth < 40)
            {
                return;
            }

            var (boxWidth, boxHeight) = WindowLayout.TilePreviewSize(
                canvas.ActualWidth, width, height, _doc.Phone);
            if (Math.Abs(canvas.Height - (boxHeight + 8)) > 0.5)
            {
                canvas.Height = boxHeight + 8;
            }

            var drawing = new DeckDrawing(canvas);
            drawing.Clear();
            TilePreview.Draw(drawing,
                new Rect(0, 4, boxWidth, boxHeight),
                tile, _doc.Settings, IconFor);
        }

        canvas.SizeChanged += (_, _) => Draw();
        canvas.Loaded += (_, _) => Draw();
        content.Children.Add(canvas);
        content.Children.Add(Small(
            $"Sample values \u00b7 {width} \u00d7 {height} cells by default. "
            + "Drag it onto the phone to place it."));
        var add = DeckUi.Button("Add to first free space");
        add.Margin = new Thickness(0, 14, 0, 0);
        add.Click += (_, _) => AddSelectedTile();
        content.Children.Add(add);
    }

    private void BuildTileInspector(StackPanel content)
    {
        if (Selected is not { } tile)
        {
            if (_libraryPreview && _librarySelection is { } preview)
            {
                BuildLibraryPreview(content, preview);
                return;
            }

            var empty = DeckUi.Text("Select a tile", 17, true);
            empty.Margin = new Thickness(0, 6, 0, 2);
            content.Children.Add(empty);
            content.Children.Add(Small(
                "Drag a library tile onto the phone, or click one to see it. "
                + "Drag placed tiles to move or trade places; drag the corner "
                + "dot to resize. Delete removes, Ctrl+Z undoes."));
            return;
        }

        var id = tile.Id;
        var title = tile.Kind == TileKind.CpuHistory
            ? "CPU"
            : PanelLayoutRules.DefaultTitle(tile);
        var heading = DeckUi.Text(title, 19, true);
        heading.Margin = new Thickness(0, 2, 0, 2);
        Tip(heading, title);
        content.Children.Add(heading);
        // The kind line uses catalogue words, so Memory detailed and
        // Network large are told apart here too; the heading above
        // keeps the tile's own default title, and a custom kind's label
        // is the same either way.
        content.Children.Add(Small(
            (tile.Kind is TileKind.Cpu or TileKind.CpuHistory
                ? "CPU"
                : PanelLayoutRules.CatalogueLabel(tile.Kind))
            + $" · X {tile.Rect.Column}, Y {tile.Rect.Row}"
            + $" · {tile.Rect.Width} × {tile.Rect.Height} cells"));
        BuildTileSize(content, tile);
        if (StaticTilePreview.HardwareOf(tile) is { } hardware)
        {
            // The name the card really shows, editable at last: the
            // same titleOverride the phone renders the hardware name
            // from, said as what it is. Blank is automatic — the
            // processor Windows names, the adapter the sampler last
            // selected, or an honest "Automatic" where neither has
            // answered yet — and the preview's sample is never passed
            // off as this PC's.
            var auto = hardware == "CPU" ? WindowsSystem.CpuName() : _server.GpuName();
            content.Children.Add(TextField($"{hardware} name",
                tile.Config.TitleOverride ?? string.Empty,
                PanelLayoutRules.MaxTitleOverrideLength,
                text => ApplyConfig(id, c => c with { TitleOverride = OrNull(text) }),
                placeholder: auto ?? "Automatic"));
            if (tile.Config.TitleOverride is not null)
            {
                var automatic = DeckUi.Button("Use automatic name");
                automatic.Margin = new Thickness(0, 8, 0, 0);
                automatic.Click += (_, _) => Change(
                    WithConfig(id, Current(id) with { TitleOverride = null }),
                    rebuild: true);
                content.Children.Add(automatic);
            }
        }
        else
        {
            content.Children.Add(TextField("Title", tile.Config.TitleOverride ?? string.Empty,
                PanelLayoutRules.MaxTitleOverrideLength,
                text => ApplyConfig(id, c => c with { TitleOverride = OrNull(text) }),
                placeholder: PanelLayoutRules.DefaultTitle(tile)));
        }
        content.Children.Add(TextField("Subtitle", tile.Config.SubtitleOverride ?? string.Empty,
            PanelLayoutRules.MaxSubtitleOverrideLength,
            text => ApplyConfig(id, c => c with { SubtitleOverride = OrNull(text) }),
            placeholder: tile.Kind == TileKind.Note
                ? "The note itself"
                : PanelLayoutRules.DefaultSubtitle(tile)));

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
                break;
            case TileKind.Brightness:
                {
                    var displays = _server.Displays() ?? [];
                    var choices = new List<Choice>
                {
                    new("", "First controllable display"),
                };
                    choices.AddRange(displays.Select(d => new Choice(d.Id,
                        d.Available ? d.Name : $"{d.Name} (brightness unavailable)")));
                    if (tile.Config.DisplayId is { } displayId
                        && choices.All(c => c.Value != displayId))
                    {
                        choices.Add(new Choice(displayId,
                            $"{tile.Config.DisplayLabel ?? "Display"} (not on this PC now)"));
                    }

                    content.Children.Add(ComboField("Display", choices,
                        tile.Config.DisplayId ?? string.Empty,
                        value =>
                        {
                            var display = displays.FirstOrDefault(d => d.Id == value);
                            Change(WithConfig(id, Current(id) with
                            {
                                DisplayId = value.Length == 0 ? null : value,
                                DisplayLabel = value.Length == 0
                                    ? null
                                    : display?.Name ?? Current(id).DisplayLabel,
                            }), rebuild: true);
                        }));
                    break;
                }
            case TileKind.TaskbarApp:
                {
                    var pinned = _server.Taskbar() ?? [];
                    var choices = pinned.Select(a => new Choice(a.Id,
                        a.Running ? $"{a.Label} · running" : a.Label)).ToList();
                    if (tile.Config.TaskbarId is { } taskbarId
                        && choices.All(c => c.Value != taskbarId))
                    {
                        choices.Insert(0, new Choice(taskbarId,
                            $"{tile.Config.TaskbarLabel} (not pinned any more)"));
                    }

                    content.Children.Add(ComboField("Pinned app", choices,
                        tile.Config.TaskbarId ?? string.Empty,
                        value =>
                        {
                            var app = pinned.FirstOrDefault(a => a.Id == value);
                            Change(WithConfig(id, Current(id) with
                            {
                                TaskbarId = value,
                                TaskbarLabel = app?.Label ?? Current(id).TaskbarLabel,
                            }), rebuild: true);
                        }));
                    content.Children.Add(TextField("Tile label",
                        tile.Config.TaskbarLabel ?? string.Empty,
                        PanelLayoutRules.MaxTaskbarLabelLength,
                        text => ApplyConfig(id, c => c with { TaskbarLabel = text })));
                    break;
                }
            case TileKind.WindowsControl:
                content.Children.Add(ComboField("Windows control",
                    WindowsControls.All.Select(c => new Choice(c.Id, c.Label)),
                    tile.Config.ControlId ?? WindowsControls.All[0].Id,
                    value =>
                    {
                        var control = WindowsControls.Find(value);
                        Change(WithConfig(id, Current(id) with
                        {
                            ControlId = value,
                            Icon = control?.Icon ?? Current(id).Icon,
                        }), rebuild: true);
                    }));
                content.Children.Add(IconField("Drawn icon", tile.Config.Icon,
                    "None",
                    icon => Change(WithConfig(id, Current(id) with { Icon = icon }))));
                content.Children.Add(Small(
                    WindowsControls.Find(tile.Config.ControlId) is { } control
                        ? WindowsControls.EditorNote(control)
                        : "One fixed Windows panel control."));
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
                    content.Children.Add(ShortcutIconRow(id, index, tile));
                }

                break;
        }

        if (PanelLayoutRules.SupportsSliderOrientation(tile.Kind))
        {
            // The four slider tiles alone. Default keeps the stored
            // absence, so an old layout is unchanged and a tile nobody
            // turned never gains a direction it did not ask for; the
            // media seek bar is part of the media card, not a slider
            // tile, and is never offered this.
            var shipped = PanelLayoutRules.EffectiveSliderOrientation(
                tile with { Config = tile.Config with { SliderOrientation = null } });
            content.Children.Add(ComboField("Sliders",
                new[]
                {
                    new Choice("", shipped == SliderOrientation.Vertical
                        ? "Default (vertical)"
                        : "Default (horizontal)"),
                    new Choice("HORIZONTAL", "Horizontal"),
                    new Choice("VERTICAL", "Vertical"),
                },
                tile.Config.SliderOrientation switch
                {
                    SliderOrientation.Horizontal => "HORIZONTAL",
                    SliderOrientation.Vertical => "VERTICAL",
                    _ => string.Empty,
                },
                value => Change(WithConfig(id, Current(id) with
                {
                    SliderOrientation = value switch
                    {
                        "HORIZONTAL" => SliderOrientation.Horizontal,
                        "VERTICAL" => SliderOrientation.Vertical,
                        _ => null,
                    },
                }), rebuild: true)));
        }

        if (tile.Kind is TileKind.Action or TileKind.PcApp or TileKind.Command
            or TileKind.TaskbarApp or TileKind.WindowsControl)
        {
            Group(content, "icon", "Custom icon", body =>
            {
                body.Children.Add(Small(tile.Config.LogoId is null
                    ? "None set."
                    : "Synced with the phone."));
                var pick = DeckUi.Button(
                    tile.Config.LogoId is null ? "Pick an icon…" : "Replace icon…");
                pick.Margin = new Thickness(0, 8, 0, 0);
                pick.Click += async (_, _) =>
                {
                    if (await TileIconPicker.PickAsync(this, _server, _deviceId) is { } logoId)
                    {
                        Change(WithConfig(id, Current(id) with { LogoId = logoId }),
                            rebuild: true);
                    }
                };
                body.Children.Add(pick);
                if (tile.Config.LogoId is not null)
                {
                    var removeIcon = DeckUi.Button("Remove custom icon");
                    removeIcon.Margin = new Thickness(0, 8, 0, 0);
                    removeIcon.Click += (_, _) =>
                        Change(WithConfig(id, Current(id) with { LogoId = null }), rebuild: true);
                    body.Children.Add(removeIcon);
                }
            });
        }

        Group(content, "theme", "Tile theme", body => BuildTileTheme(body, tile));

        {
            // One command, one direct button: no collapsed Elements
            // group around a single thing to click.
            var elements = DeckUi.Button("Edit Elements", true);
            DeckUi.PaintPrimary(elements, AccentColour());
            elements.Margin = new Thickness(0, 14, 0, 0);
            Tip(elements, "Move or resize every element of this tile");
            elements.Click += async (_, _) =>
            {
                if (Selected is not { } current)
                {
                    return;
                }

                // The draft as it stands first, so no debounce of this
                // window's can land mid-dialog and take the request back
                // from the tile being edited. The dialog's own draft is
                // this one with its offsets applied, rendered by the
                // phone and never applied to its live panel.
                RequestRenderNow();
                var (draft, page, deviceId) = (_doc, _page, _deviceId);
                var editor = new TileElementEditor(
                    current, _doc.Settings, IconFor,
                    new TileRenderSource(
                        page,
                        _phoneImages,
                        config => _server.EditorRenders.SetRequest(
                            deviceId, page, DraftWithConfig(draft, page, id, config)),
                        () => _server.EditorRenders.Snapshot(deviceId),
                        () => _server.EditorRenders.Version,
                        () => Connected));
                if (await editor.ShowModalAsync(this))
                {
                    Change(WithConfig(id, editor.Result), rebuild: true);
                }

                // This window's draft again, done or cancelled: the dialog
                // may have left the phone rendering offsets that were
                // never kept.
                RequestRenderNow();
                _canvas.InvalidateVisual();
                UpdateStatus();
            };
            content.Children.Add(elements);
        }

        var remove = DeckUi.Button("Remove tile", false, true);
        remove.Margin = new Thickness(0, 10, 0, 0);
        remove.Click += (_, _) => RemoveSelected();
        content.Children.Add(remove);
    }

    /// <summary>
    /// The selected tile's custom size, typed in grid cells. Built with
    /// the inspector, so a selection change or a finished corner drag —
    /// both of which rebuild it — prefills the fields with the size the
    /// tile really has, and the fields sit in the inspector column where
    /// no canvas drag can fight them. Apply is Core's exact-or-refused
    /// rule, never the clamping drag resize: a refusal is written under
    /// the fields over a layout nothing has touched, and a size that
    /// applies is one ordinary undoable change, synced like any other.
    /// The two fields share the column's width and the words wrap, so
    /// the narrowest inspector squeezes them rather than cutting one off.
    /// </summary>
    private void BuildTileSize(StackPanel content, PanelTile tile)
    {
        var id = tile.Id;
        var xBox = TileSizeBox("Tile X in cells", tile.Rect.Column);
        var yBox = TileSizeBox("Tile Y in cells", tile.Rect.Row);
        _tileX = xBox;
        _tileY = yBox;
        _tilePositionId = id;
        var width = TileSizeBox("Tile width in cells", tile.Rect.Width);
        var height = TileSizeBox("Tile height in cells", tile.Rect.Height);
        var error = Small(string.Empty, DeckUi.RedBrush);
        error.Visibility = Visibility.Collapsed;

        void Apply()
        {
            // The page as it stands now, not as the inspector was
            // built; Core judges the final rectangle exact or
            // refused whole, and a refusal changes nothing and
            // records no undo step. Enter or the one Apply, never
            // lost focus: leaving X on the way to Y would judge a
            // half-typed rectangle and rebuild the field being
            // tabbed into.
            var result = EditorCoordinates.ApplyTileRect(
                _doc.Layout.Page(_page), id,
                xBox.Text, yBox.Text, width.Text, height.Text);
            if (result.Layout is not { } next)
            {
                error.Text = result.Message ?? "That cannot be applied.";
                error.Visibility = Visibility.Visible;
                return;
            }

            var rect = next.Tile(id)!.Rect;
            Change(_doc with { Layout = _doc.Layout.WithPage(_page, next) },
                rebuild: true);
            _hint = $"X {rect.Column}, Y {rect.Row} · "
                + $"{rect.Width} × {rect.Height} cells.";
            _hintTicks = 0;
            UpdateStatus();
        }

        // One row of four, labels over fields, one small Apply
        // under it: the screenshot's two rows, two Apply buttons
        // and a paragraph about the grid. Star columns, so the row
        // is the content width by construction (58 a field at the
        // chosen inspector, 48 at the floor -- Core).
        var row = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        var fields = new[] { ("X", xBox), ("Y", yBox), ("W", width), ("H", height) };
        for (var i = 0; i < fields.Length; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
            var (label, box) = fields[i];
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    e.Handled = true;
                    Apply();
                }
            };
            var field = Field(label, box);
            field.Margin = new Thickness(i == 0 ? 0 : WindowLayout.EditorRowGap, 0, 0, 0);
            Grid.SetColumn(field, i);
            row.Children.Add(field);
        }

        content.Children.Add(row);
        content.Children.Add(error);
        var apply = DeckUi.Button("Apply");
        apply.HorizontalAlignment = HorizontalAlignment.Right;
        apply.Margin = new Thickness(0, 8, 0, 0);
        apply.MinHeight = 34;
        apply.Padding = new Thickness(16, 5, 16, 5);
        AutomationProperties.SetName(apply, "Apply position and size");
        Tip(apply, "Exact or refused; Enter in a field does the same");
        apply.Click += (_, _) => Apply();
        content.Children.Add(apply);
    }

    /// <summary>One cell-count field: a number input scope for a touch
    /// keyboard, and no filtering or length cap of its own — what was
    /// typed is what Core judges, so an unusable size gets its reason
    /// rather than being quietly edited into another number.</summary>
    private static TextBox TileSizeBox(string name, int value)
    {
        var box = DeckUi.TextBox(value.ToString());
        box.Padding = new Thickness(8, 6, 8, 6);
        box.MinHeight = 36;
        box.FontSize = 13;
        box.InputScope = new InputScope
        {
            Names = { new InputScopeName(InputScopeNameValue.Number) },
        };
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>One Shortcuts button's own custom icon: pick, replace
    /// or remove, parallel to its action and label.</summary>
    private UIElement ShortcutIconRow(string id, int index, PanelTile tile)
    {
        var has = index < tile.Config.ShortcutLogoIds.Count
            && tile.Config.ShortcutLogoIds[index].Length > 0;
        var row = new EditorWrapPanel { Margin = new Thickness(0, 8, 0, 4) };
        var pick = DeckUi.Button(has ? "Replace its icon…" : "Pick its icon…");
        pick.Margin = new Thickness(0, 0, 8, 6);
        pick.Click += async (_, _) =>
        {
            if (await TileIconPicker.PickAsync(this, _server, _deviceId) is { } logoId)
            {
                Change(WithConfig(id, WithShortcutLogo(Current(id), index, logoId)),
                    rebuild: true);
            }
        };
        row.Children.Add(pick);
        if (has)
        {
            var remove = DeckUi.Button("Remove its icon");
            remove.Margin = new Thickness(0, 0, 8, 6);
            remove.Click += (_, _) => Change(
                WithConfig(id, WithShortcutLogo(Current(id), index, string.Empty)),
                rebuild: true);
            row.Children.Add(remove);
        }

        return row;
    }

    private static TileConfig WithShortcutLogo(TileConfig config, int index, string logoId)
    {
        var logos = Enumerable.Range(0, PanelLayoutRules.ShortcutCount)
            .Select(i => i < config.ShortcutLogoIds.Count
                ? config.ShortcutLogoIds[i]
                : string.Empty)
            .ToList();
        logos[index] = logoId;
        return config with { ShortcutLogoIds = logos };
    }

    /// <summary>This tile's own colours and icon theming. A colour not
    /// set shows the deck's, said in the hint; picking one sets this
    /// tile's alone, and Reset hands all three back to the deck.</summary>
    private void BuildTileTheme(StackPanel content, PanelTile tile)
    {
        var id = tile.Id;
        var deckBackground = _doc.Settings.Theme switch
        {
            "SOFT_DARK" => "#1D1D24",
            "OLED_MINIMAL" => "#000000",
            _ => "#14141A",
        };
        content.Children.Add(ColourField("Accent",
            tile.Config.ThemeAccent ?? PanelConfigRules.EffectiveAccent(_doc.Settings),
            colour => Change(WithConfig(id, Current(id) with { ThemeAccent = colour })),
            null));
        content.Children.Add(ColourField("Background",
            tile.Config.ThemeBackground ?? deckBackground,
            colour => Change(WithConfig(id, Current(id) with { ThemeBackground = colour })),
            null));
        content.Children.Add(ColourField("Text",
            tile.Config.ThemeText ?? "#FFFFFF",
            colour => Change(WithConfig(id, Current(id) with { ThemeText = colour })),
            null));
        if (tile.Kind is TileKind.Action or TileKind.PcApp or TileKind.Command
            or TileKind.TaskbarApp or TileKind.WindowsControl or TileKind.Shortcuts)
        {
            var themed = DeckUi.Check(
                "Theme icons to the accent",
                tile.Config.IconThemed);
            themed.Margin = new Thickness(0, 14, 0, 0);
            themed.Click += (_, _) => Change(WithConfig(id,
                Current(id) with { IconThemed = themed.IsChecked == true }));
            content.Children.Add(themed);
        }

        var reset = DeckUi.Button("Reset tile theme");
        reset.Margin = new Thickness(0, 12, 0, 0);
        reset.Click += (_, _) => Change(WithConfig(id, Current(id) with
        {
            ThemeAccent = null,
            ThemeBackground = null,
            ThemeText = null,
            IconThemed = true,
        }), rebuild: true);
        content.Children.Add(reset);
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
    }

    private UIElement IconField(
        string label, string? current, string none, Action<string?> apply) =>
        ComboField(label,
            new[] { new Choice("", none) }.Concat(
                PanelLayoutRules.IconNames.Select(n => new Choice(n, EditorUi.Pretty(n)))),
            current ?? string.Empty,
            value => apply(value.Length == 0 ? null : value));

    private new TileConfig Current(string id) =>
        _doc.Layout.Page(_page).Tile(id)?.Config ?? new TileConfig();

    private void ApplyConfig(string id, Func<TileConfig, TileConfig> change)
    {
        if (_doc.Layout.Page(_page).Tile(id) is not null)
        {
            _doc = WithConfig(id, change(Current(id)));
            DraftChanged();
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
                DraftChanged();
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
            settings.CustomAccent is null ? null : "In use; a preset clears it."));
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
        var resetColours = DeckUi.Button("Reset warning and critical colours");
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
        content.Children.Add(ComboField("Start page",
            _doc.Layout.PageKeys.Select(key => new Choice(
                PanelLayoutRules.IsCorePageKey(key) ? key.ToUpperInvariant() : key,
                _doc.Layout.PageName(key))),
            ExtraPageRules.StartPageKey(_doc) is { } startKey
            && PanelLayoutRules.IsCorePageKey(startKey)
                ? startKey.ToUpperInvariant()
                : ExtraPageRules.StartPageKey(_doc),
            value => Change(_doc with
            {
                Settings = PanelLayoutRules.IsExtraPageId(value)
                    ? _doc.Settings with { StartPageId = value }
                    : _doc.Settings with { StartPage = value, StartPageId = null },
            })));
        content.Children.Add(Check("Cycle pages", settings.PageCycleEnabled,
            v => _doc.Settings with { PageCycleEnabled = v }));
        content.Children.Add(Small("Off stops at the first and last page."));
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
                DraftChanged();
                UpdateStatus();
            },
            placeholder: "owner/repo"));
        content.Children.Add(Small("Public repo only; blank is off."));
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
        var box = DeckUi.TextBox(value, maxLength);
        box.Padding = new Thickness(12, 9, 12, 9);
        AutomationProperties.SetName(box, label);
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.MinHeight = 104;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        }

        PanelConfigDocument? snapshot = null;
        var typed = false;
        box.GotFocus += (_, _) =>
        {
            snapshot = _doc;
            typed = false;
        };
        box.TextChanged += (_, _) =>
        {
            typed = true;
            apply(box.Text);
        };
        box.LostFocus += (_, _) =>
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
        var combo = DeckUi.Combo();
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(combo, label);
        var items = choices.ToList();
        combo.ItemsSource = items;
        combo.SelectedIndex = Math.Max(0, items.FindIndex(c => c.Value == current));
        // The dropdown sizes itself to its longest item; the closed box
        // carries the whole of a long choice as its tooltip.
        Tip(combo, (combo.SelectedItem as Choice)?.Label);
        var chosen = current;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Choice choice && choice.Value != chosen)
            {
                chosen = choice.Value;
                Tip(combo, choice.Label);
                // The apply may schedule a rebuild of the inspector this
                // combo sits in; the schedule is deferred through the
                // dispatcher queue, so the combo outlives its own event and its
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
        var check = DeckUi.Check(label, current);
        check.Margin = new Thickness(0, 8, 0, 0);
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
        // Fixed swatch, fixed hex, the wheel takes what is left:
        // nothing Auto, so no label can push the hex off the
        // window the way the screenshot's 42+Auto+92 row did in a
        // 248-unit content. Core names the pieces and tests them
        // at the chosen inspector and at its floor.
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(WindowLayout.EditorSwatchWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(WindowLayout.EditorHexWidth) });
        var swatch = new Border
        {
            Background = DeckUi.BrushFor(LayoutCanvas.Colour(inForce, DeckUi.BlueBrush.Color)),
            CornerRadius = new CornerRadius(10),
            MinHeight = 38,
        };
        AutomationProperties.SetName(swatch, $"{label} swatch");
        var box = DeckUi.TextBox(inForce, 7);
        box.Padding = new Thickness(8, 8, 8, 8);
        AutomationProperties.SetName(box, $"{label} hex, optional exact colour");
        box.FontSize = 12.5;

        void Use(string colour)
        {
            inForce = colour;
            swatch.Background =
                DeckUi.BrushFor(LayoutCanvas.Colour(colour, DeckUi.BlueBrush.Color));
            box.Text = colour;
            apply(colour);
        }

        void ApplyTyped()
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
        }

        box.LostFocus += (_, _) => ApplyTyped();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                // Applied in place here, not left to a focus change the
                // canvas might not take; losing focus after it finds
                // the colour already in force and changes nothing.
                ApplyTyped();
                _canvas.Focus(FocusState.Programmatic);
            }
        };
        var pick = DeckUi.Button("Wheel…");
        pick.Margin = new Thickness(
            WindowLayout.EditorRowGap, 0, WindowLayout.EditorRowGap, 0);
        pick.MinHeight = 40;
        pick.Padding = new Thickness(8, 7, 8, 7);
        AutomationProperties.SetName(pick, $"Pick {label} on the colour wheel");
        Tip(pick, "Colour wheel");
        pick.Click += async (_, _) =>
        {
            // Every colour in the editor -- deck accent, warning,
            // critical, tile theme -- through this one own wheel,
            // traced before and after with fixed words only.
            if (await DeckUi.PickColourAsync(this,
                    LayoutCanvas.Colour(inForce, DeckUi.BlueBrush.Color),
                    outcome => _server.Log.Write(AgentLogLevel.Info,
                        "colour-wheel", $"outcome={outcome}")) is { } chosen
                && PanelConfigRules.CleanColour(DeckUi.HexFor(chosen)) is { } colour)
            {
                Use(colour);
            }
        };
        // Wheel first; hex is the small exact input beside it.
        Grid.SetColumn(swatch, 0);
        Grid.SetColumn(pick, 1);
        Grid.SetColumn(box, 2);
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
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var words = DeckUi.Text(label, 13, true, DeckUi.FaintBrush);
        words.Margin = new Thickness(0, 0, 0, 4);
        panel.Children.Add(words);
        panel.Children.Add(control);
        return panel;
    }

    // -- saving ------------------------------------------------------------

    /// <summary>The save's answer where the hand is, at once: a
    /// check and one brief pulse where it queued, a plain red-washed
    /// "Not saved" where it did not — never the same signal, and the
    /// status line and any dialog still say the whole of it. The
    /// button is itself again in a little over a second.</summary>
    private void SaveFeedback(bool saved)
    {
        if (_save is not { } save)
        {
            return;
        }

        _saveFeedback.Stop();
        if (saved)
        {
            DeckUi.PaintPrimary(save, AccentColour());
            save.Content = "✓ Queued for phone";
            DeckUi.Pulse(save);
        }
        else
        {
            save.Background = DeckUi.Tint(DeckUi.RedBrush.Color, 0x40);
            save.BorderBrush = DeckUi.TransparentBrush;
            save.Foreground = DeckUi.RedBrush;
            save.Resources["ButtonBackgroundPointerOver"] =
                DeckUi.Tint(DeckUi.RedBrush.Color, 0x40);
            save.Resources["ButtonBorderBrushPointerOver"] = DeckUi.TransparentBrush;
            save.Resources["ButtonForegroundPointerOver"] = DeckUi.RedBrush;
            save.Content = "Not saved";
        }

        AutomationProperties.SetName(save, saved ? "Saved, queued for phone" : "Not saved");
        _saveFeedback.Start();
    }

    private async Task SaveAsync()
    {
        if (!PanelConfigRules.TryValidate(_doc, out var safe, out var error) || safe is null)
        {
            SaveFeedback(false);
            await DeckUi.MessageAsync(this, "Edit layout",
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
            switch (await DeckUi.ChoiceAsync(this, "The panel changed",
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
                    RequestRenderNow();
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
            SaveFeedback(false);
            await DeckUi.MessageAsync(this, "Edit layout",
                $"The panel config file could not be saved, so nothing was queued.\n\n{ex.Message}");
            return;
        }

        if (result.Status != PanelConfigWriteStatus.Accepted)
        {
            SaveFeedback(false);
            await DeckUi.MessageAsync(this, "Edit layout",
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
            ? $"Saved · revision {result.PendingRevision} queued"
            : $"Saved · revision {result.PendingRevision} queued (phone offline)";
        _hintTicks = 0;
        RequestRenderNow();
        RefreshAll();
        SaveFeedback(true);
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

        // Short, and only the warning is amber: the screenshot's
        // whole line glowed orange for one clause of it, and the
        // phone's size is already labelled under the phone.
        string text;
        string? warning = null;
        if (_hint is not null)
        {
            text = $"{_hint} · {RenderStatusText()}";
        }
        else
        {
            var state = _server.PanelConfigs.Get(_deviceId);
            var changed = state.Revision != _loadedRevision
                || PendingFingerprint(state) != _loadedPending;
            var parts = new List<string>
            {
                Device?.Name ?? "Phone",
                Connected ? "connected" : "offline",
                $"revision {state.Revision}",
            };
            if (state.PendingRevision is { } pending)
            {
                parts.Add($"{pending} queued");
            }

            if (_loadedWasPending && !changed)
            {
                parts.Add("editing queued edit");
            }

            if (Dirty)
            {
                parts.Add("unsaved changes");
            }

            parts.Add(RenderStatusText());
            text = string.Join(" · ", parts);
            warning = changed ? " · Panel changed — Save will ask" : null;
        }

        var shown = text + warning;
        if (_status.Text != shown)
        {
            _status.Inlines.Clear();
            _status.Inlines.Add(new Run { Text = text, Foreground = DeckUi.MutedBrush });
            if (warning is not null)
            {
                _status.Inlines.Add(new Run
                {
                    Text = warning,
                    Foreground = DeckUi.AmberBrush,
                });
            }
        }

        Tip(_status, shown);
    }

    // -- small shared pieces -------------------------------------------------

    /// <summary>A tooltip, WinUI's attached way; no words, no tooltip.</summary>
    private static void Tip(DependencyObject element, string? text) =>
        ToolTipService.SetToolTip(element, string.IsNullOrEmpty(text) ? null! : text);

    private static TextBlock Caption(string text)
    {
        var caption = DeckUi.Text(text, 12, true, DeckUi.FaintBrush);
        caption.CharacterSpacing = 80;
        caption.Margin = new Thickness(0, 16, 0, 0);
        return caption;
    }

    /// <summary>One collapsed inspector group: a plain header row
    /// that shows or hides what is under it in place. Position, size
    /// and the tile's own words stay in sight; theme, icon and
    /// elements are one click away rather than one long scroll, and
    /// nothing is removed — the fields are built whole, hidden.
    /// What was opened stays open for the sitting.</summary>
    private void Group(StackPanel content, string key, string title, Action<StackPanel> build)
    {
        var body = new StackPanel();
        build(body);
        var open = _openGroups.Contains(key);
        body.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        var header = DeckUi.Button(title);
        header.HorizontalContentAlignment = HorizontalAlignment.Left;
        header.Background = DeckUi.TransparentBrush;
        header.Resources["ButtonBackgroundPointerOver"] = DeckUi.RaisedBrush;
        header.Resources["ButtonBackgroundPressed"] = DeckUi.RaisedBrush;
        header.Margin = new Thickness(0, 10, 0, 0);
        header.MinHeight = 40;
        header.Padding = new Thickness(8, 6, 8, 6);
        void Paint() => header.Content = DeckUi.Text(
            $"{(_openGroups.Contains(key) ? "⌄" : "›")}  {title}", 13, true, DeckUi.MutedBrush);
        Paint();
        AutomationProperties.SetName(header, title);
        header.Click += (_, _) =>
        {
            if (!_openGroups.Remove(key))
            {
                _openGroups.Add(key);
            }

            body.Visibility = _openGroups.Contains(key)
                ? Visibility.Visible
                : Visibility.Collapsed;
            Paint();
        };
        content.Children.Add(header);
        content.Children.Add(body);
    }

    private static TextBlock Small(string text, Brush? brush = null)
    {
        var words = DeckUi.Text(text, 12.5, false, brush ?? DeckUi.FaintBrush);
        words.Margin = new Thickness(0, 4, 0, 0);
        return words;
    }
}

/// <summary>
/// The editor's own small pieces on top of <see cref="DeckUi"/>: toggle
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
        var button = DeckUi.Button(text);
        button.CornerRadius = DeckUi.ChipRadius;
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

    /// <summary>Chosen or not, said in place: a wash of the deck's
    /// own accent for the page, tab or section in
    /// force, a quiet surface for the rest. The accent is the
    /// caller's — the editor hands over the deck's, a dialog with no
    /// deck keeps the agent blue. Nothing is rebuilt to say it.</summary>
    public static void PaintToggle(
        Button button, bool active, bool filled, Windows.UI.Color? accent = null)
    {
        _ = filled;
        var colour = accent ?? DeckUi.BlueBrush.Color;
        Paint(button, active,
            DeckUi.Tint(colour, 0x59), DeckUi.BrushFor(colour));
    }

    /// <summary>The library's pick: a lighter neutral surface,
    /// never the accent and never an outline.</summary>
    public static void PaintLibrary(Button button, bool active)
    {
        Paint(button, active, DeckUi.HoverBrush, DeckUi.MutedBrush);
        if (!active)
        {
            // Quiet rows on the panel, not a stack of boxes.
            button.Background = DeckUi.TransparentBrush;
            button.Resources["ButtonBackgroundPointerOver"] = DeckUi.RaisedBrush;
            button.Resources["ButtonBackgroundPressed"] = DeckUi.HoverBrush;
        }
    }

    private static void Paint(Button button, bool active, Brush face, Brush rim)
    {
        // No outlines, chosen or not: the lighter surface is the
        // state. The rim parameter stays for the callers' sake.
        _ = rim;
        button.Background = active ? face : DeckUi.RaisedBrush;
        button.BorderBrush = DeckUi.TransparentBrush;
        button.BorderThickness = new Thickness(1);
        button.Foreground = active ? DeckUi.TextBrush : DeckUi.MutedBrush;
        button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        // Fluent's own hover and pressed colours would wash the chosen
        // state out from under the mouse, so the paint is said in the
        // button's resources too.
        var over = active ? button.Background : DeckUi.HoverBrush;
        button.Resources["ButtonBackgroundPointerOver"] = over;
        button.Resources["ButtonBackgroundPressed"] = over;
        button.Resources["ButtonBorderBrushPointerOver"] = button.BorderBrush;
        button.Resources["ButtonBorderBrushPressed"] = button.BorderBrush;
        button.Resources["ButtonForegroundPointerOver"] = DeckUi.TextBrush;
        button.Resources["ButtonForegroundPressed"] = DeckUi.TextBrush;
    }

    /// <summary>The card's own words in an empty box, muted, gone the
    /// moment anything is typed: WinUI's own placeholder, where WPF
    /// needed words laid over the box. The multiline shape is the
    /// box's already, so nothing more is said here.</summary>
    public static UIElement WithPlaceholder(TextBox box, string? placeholder, bool multiline)
    {
        _ = multiline;
        if (!string.IsNullOrWhiteSpace(placeholder))
        {
            box.PlaceholderText = placeholder;
        }

        return box;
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

/// <summary>
/// Children at their natural size, in rows, wrapping whole children to
/// the next row rather than squeezing or cutting one: the wrapping
/// header, the library's category chips and a shortcut's icon buttons.
/// WinUI ships no panel that does this — its wrap grids give every
/// child one fixed cell — so this is that one piece, and nothing more.
/// A child wider than the room there is was measured against that room,
/// so its own words wrap inside it instead of running off the edge.
/// </summary>
internal sealed class EditorWrapPanel : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            if (child.Visibility != Visibility.Collapsed)
            {
                child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            }
        }

        double widest = 0, height = 0;
        foreach (var row in Rows(availableSize.Width))
        {
            widest = Math.Max(widest, row.Sum(child => child.DesiredSize.Width));
            height += row.Max(child => child.DesiredSize.Height);
        }

        return new Size(
            double.IsInfinity(availableSize.Width)
                ? widest
                : Math.Min(widest, availableSize.Width),
            height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var row in Rows(finalSize.Width))
        {
            // The row's height, so a child that asked to centre in it
            // — the header's title and buttons — does.
            var height = row.Max(child => child.DesiredSize.Height);
            double x = 0;
            foreach (var child in row)
            {
                child.Arrange(new Rect(x, y, child.DesiredSize.Width, height));
                x += child.DesiredSize.Width;
            }

            y += height;
        }

        return finalSize;
    }

    private List<List<UIElement>> Rows(double width)
    {
        var rows = new List<List<UIElement>>();
        var row = new List<UIElement>();
        double x = 0;
        foreach (var child in Children)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            if (row.Count > 0 && x + child.DesiredSize.Width > width + 0.5)
            {
                rows.Add(row);
                row = [];
                x = 0;
            }

            row.Add(child);
            x += child.DesiredSize.Width;
        }

        if (row.Count > 0)
        {
            rows.Add(row);
        }

        return rows;
    }
}

/// <summary>
/// One column divider, dragged: eight invisible units of grip,
/// the resize cursor over it, and the pointer captured for the
/// drag so a fast mouse cannot leave it behind. The caller is handed
/// where the divider's left edge was dragged to, in the grid's own
/// units, and says what its column does with that — floors and ceilings
/// included. No operating-system drag-and-drop is involved.
/// </summary>
internal sealed class EditorSplitter : Grid
{
    private readonly Grid _grid;
    private readonly Action<double> _drag;
    private double _grab;
    private bool _dragging;

    public EditorSplitter(Grid grid, int column, Action<double> drag)
    {
        _grid = grid;
        _drag = drag;
        // An invisible grip: the panels' own lightness is the
        // edge, and the cursor says it can be dragged.
        Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Stretch;
        Width = 8;
        ProtectedCursor = Microsoft.UI.Input.InputSystemCursor.Create(
            Microsoft.UI.Input.InputSystemCursorShape.SizeWestEast);
        Grid.SetColumn(this, column);

        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
                || !CapturePointer(e.Pointer))
            {
                return;
            }

            // Where in the grip it was taken, so the divider follows
            // the mouse rather than jumping to it.
            _grab = e.GetCurrentPoint(_grid).Position.X
                - TransformToVisual(_grid).TransformPoint(new Point(0, 0)).X;
            _dragging = true;
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (_dragging)
            {
                _drag(e.GetCurrentPoint(_grid).Position.X - _grab);
                e.Handled = true;
            }
        };
        PointerReleased += (_, e) => End(e);
        PointerCanceled += (_, e) => End(e);
        PointerCaptureLost += (_, _) => _dragging = false;
    }

    private void End(PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }
}
