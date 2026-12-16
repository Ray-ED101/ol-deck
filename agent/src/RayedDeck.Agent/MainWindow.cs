using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using RayedDeck.Core;
using Windows.ApplicationModel.DataTransfer;
// Aliased, not the whole namespace: Windows.System has a DispatcherQueue
// of its own, and the queue this window lives on is Microsoft.UI's.
using VirtualKey = Windows.System.VirtualKey;

namespace RayedDeck.Agent;

/// <summary>
/// The agent window, in the phone panel's visual language made Fluent:
/// a solid edge-to-edge navigation rail (Windows 10 has no Mica),
/// settings cards inside pages, white text, one restrained blue
/// accent (see <see cref="DeckUi"/>). The
/// layout is measured in device-independent units and built from auto
/// and star rows, wrapping words and a scrolling middle: at any display
/// scale or window size the cards grow or scroll instead of cutting
/// their words off, and Hide and Quit stay in their own row below the
/// scroll, always on screen.
///
/// It shows the address and pairing code, the paired devices (which can
/// be removed here), the door to the layout editor — where PC apps and
/// command hotkeys are managed, beside the tiles they are for — the
/// auto-start toggle, and the diagnostics. A home connection Windows
/// calls Public is warned about where the address is, because that is
/// the setup failure that looks like nothing working. Closing the
/// window only hides it to the system tray — the server keeps serving
/// the phone — and Quit, here or in the tray menu, is what stops the
/// agent. WinUI has no tray icon of its own, so that one piece is the
/// shell's own Shell_NotifyIcon (TrayIcon.cs); its menu
/// is the native Windows one, which follows the system's own theme
/// rather than the window's colours.
/// </summary>
internal sealed class MainWindow : Window
{
    private readonly AgentServer _server;
    private readonly DispatcherQueue _queue;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Grid _root;
    private readonly TextBlock _ipAddress;
    private readonly TextBlock _adapter;
    private readonly TextBlock _otherAddresses;
    private readonly TextBlock _code;
    private readonly TextBlock _codeDetail;
    private readonly TextBlock _paired;
    private readonly StackPanel _devices = new();
    private readonly CheckBox _autoStart;
    private readonly TrayIcon? _tray;
    private readonly Dictionary<Guid, DeviceRow> _deviceRows = [];
    private readonly Border _publicWarning;
    private readonly Button _copyIp;
    private readonly Button _copyAddress;
    private readonly TextBlock _addressFeedback;
    private readonly TextBlock _diagnosticsFeedback;
    private readonly TextBlock _heroTitle;
    private readonly TextBlock _heroDetail;
    private LayoutEditorWindow? _editor;
    private string _deviceOrder = string.Empty;
    private string? _primaryAddress;
    private NetworkCategory _networkCategory = NetworkCategory.Unknown;
    private bool _activated;
    private bool _confirmingRemove;
    private bool _switchingMode;
    private bool _quitting;
    private bool _cleaned;
    private int _ticks;

    public MainWindow(AgentServer server)
    {
        _server = server;
        // Captured here, on the window's own thread: a show, quit or
        // pairing-code request can arrive on a background thread, even
        // before the message loop is turning, and the queue is what
        // holds it until the loop can honour it.
        _queue = DispatcherQueue;
        Title = "ol-DeckAgent";
        DeckUi.Apply(this);
        // Roomy on a normal display, clamped to the work area on a
        // small one, and never smaller than the cards can wrap in.
        DeckUi.FitToWorkArea(this, width: 980, height: 720, minWidth: 680, minHeight: 520);

        _ipAddress = DeckUi.Text("—", 22, bold: true);
        AutomationProperties.SetName(_ipAddress, "IP address");
        _adapter = Small(string.Empty);
        _adapter.Margin = new Thickness(0, 6, 0, 0);
        _otherAddresses = Small(string.Empty);
        _otherAddresses.Margin = new Thickness(0, 14, 0, 0);
        _code = DeckUi.Text(string.Empty, 42, bold: true);
        AutomationProperties.SetName(_code, "Pairing code");
        _codeDetail = Small(string.Empty);
        _codeDetail.Margin = new Thickness(0, 4, 0, 0);
        _paired = DeckUi.Text(string.Empty, 15);
        _autoStart = DeckUi.Check("Start with Windows", isChecked: false);
        // Click, not Checked: refreshing the toggle from the registry
        // must never write to the registry.
        _autoStart.Click += async (_, _) =>
            await SetAutoStartAsync(_autoStart.IsChecked == true);
        _publicWarning = CreatePublicWarning();
        _copyIp = DeckUi.Button("Copy IP");
        _copyIp.Click += (_, _) => CopyAddress(withPort: false);
        _copyAddress = DeckUi.Button("Copy IP:port");
        _copyAddress.Click += (_, _) => CopyAddress(withPort: true);
        _addressFeedback = Feedback();
        _diagnosticsFeedback = Feedback();
        _heroTitle = DeckUi.Text("ol-DeckAgent", 28, bold: true);
        _heroDetail = Small(string.Empty);

        var guidance = Small(
            "On the phone, join the same home Wi-Fi and enter the IP address, " +
            "port and pairing code on Home. If Windows Firewall asks, allow " +
            "Private networks only. Never port-forward this agent to the internet. " +
            "Closing this window hides it to the system tray and the agent " +
            "keeps running; Quit stops it.");
        guidance.Margin = new Thickness(2, 4, 2, 6);

        StackPanel Page(string title, params UIElement[] children)
        {
            var page = new StackPanel
            {
                Margin = new Thickness(32, 28, 32, 32),
                MaxWidth = 720,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            var heading = DeckUi.Text(title, 26, true);
            heading.Margin = new Thickness(0, 0, 0, 18);
            page.Children.Add(heading);
            foreach (var child in children)
            {
                page.Children.Add(child);
            }

            return page;
        }

        var home = new StackPanel
        {
            Margin = new Thickness(32, 28, 32, 32),
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        home.Children.Add(Hero());
        home.Children.Add(MachineCard());
        home.Children.Add(PairingCard());
        home.Children.Add(ModeCard());
        var pages = new Dictionary<string, UIElement>(StringComparer.Ordinal)
        {
            ["home"] = DeckUi.Scroll(home),
            ["layout"] = DeckUi.Scroll(Page("Layout", LayoutCard())),
            ["appearance"] = DeckUi.Scroll(Page("Appearance", AppearanceCard())),
            ["devices"] = DeckUi.Scroll(Page("Devices", DevicesCard())),
            ["settings"] = DeckUi.Scroll(Page(
                "Settings", ModeCard(), StartupCard(), DiagnosticsCard(), guidance)),
        };
        foreach (var page in pages.Values.OfType<ScrollViewer>())
        {
            page.Background = DeckUi.BackgroundBrush;
        }

        // A plain rail of buttons, deliberately not NavigationView:
        // the first build that constructed one at startup failed
        // silently on the real Windows 10 PC, while every build made
        // only of these basic controls started. Same edge-to-edge
        // look, no heavy control template or localized resources in
        // the startup path.
        var pageHost = new ContentControl { Content = pages["home"] };
        var rail = new StackPanel { Spacing = 4 };
        var title = DeckUi.Text("ol-DeckAgent", 17, bold: true);
        title.Margin = new Thickness(12, 8, 12, 18);
        rail.Children.Add(title);
        var navButtons = new List<Button>();
        void Item(string tag, string label, Symbol symbol)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 12,
            };
            row.Children.Add(DeckUi.Icon(symbol));
            row.Children.Add(DeckUi.Text(label, 14));
            var button = DeckUi.Button(label);
            button.Content = row;
            button.Background = DeckUi.TransparentBrush;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Padding = new Thickness(12, 8, 12, 8);
            button.Click += (_, _) =>
            {
                if (pages.TryGetValue(tag, out var page))
                {
                    pageHost.Content = page;
                    foreach (var other in navButtons)
                    {
                        other.Background = DeckUi.TransparentBrush;
                    }

                    button.Background = DeckUi.RaisedBrush;
                }
            };
            AutomationProperties.SetName(button, label);
            navButtons.Add(button);
            rail.Children.Add(button);
        }

        Item("home", "Home", Symbol.Home);
        Item("layout", "Layout", Symbol.ViewAll);
        Item("appearance", "Appearance", Symbol.FontColor);
        Item("devices", "Devices", Symbol.CellPhone);
        Item("settings", "Settings", Symbol.Setting);
        navButtons[0].Background = DeckUi.RaisedBrush;
        var nav = new Grid();
        nav.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        nav.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var railPanel = DeckUi.Panel(
            rail, DeckUi.NavBrush, new Thickness(12, 16, 12, 16),
            new Thickness(0, 0, 1, 0));
        Grid.SetColumn(pageHost, 1);
        nav.Children.Add(railPanel);
        nav.Children.Add(pageHost);

        _root = new Grid { Background = DeckUi.BackgroundBrush };
        _root.RowDefinitions.Add(
            new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var bottom = WindowButtons();
        Grid.SetRow(bottom, 1);
        _root.Children.Add(nav);
        _root.Children.Add(bottom);
        Content = _root;

        _root.PreviewKeyDown += (_, e) =>
        {
            // Ctrl+R on its own, the way the WPF window had it: a
            // shifted or Alt chord is somebody else's shortcut.
            if (e.Key == VirtualKey.R && DeckUi.CtrlDown() && !DeckUi.ShiftDown()
                && !InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
                    .HasFlag(VirtualKeyStates.Down))
            {
                NewCode();
                e.Handled = true;
            }
        };
        Activated += (_, _) => _activated = true;
        AppWindow.Closing += (_, e) =>
        {
            // The X button (and Alt+F4) hide to the tray; the phone
            // keeps its agent. Quit and Windows ending the session set
            // _quitting first — the session ending is heard by the tray
            // icon's hidden window, the one window this process always
            // has, even on a tray start that never showed this one.
            // WinUI does not say why a close was asked for, so Task
            // Manager's End task cannot be told from the X — both hide,
            // and Quit is in the tray menu.
            if (!_quitting)
            {
                e.Cancel = true;
                AppWindow.Hide();
            }
        };
        Closed += (_, _) => Cleanup();

        _tray = CreateTray();
        RefreshAutoStart();

        // Failure rotation, a lockout and single use change the pairing
        // state from a server thread; the event (marshalled here) plus
        // the one-second timer keep the window showing the state that
        // is actually in force, countdowns included.
        _server.Pairing.CodeChanged += OnCodeChanged;
        _timer.Tick += (_, _) =>
        {
            if (AppWindow.IsVisible)
            {
                RefreshDisplay();
            }
        };
        RefreshAddresses();
        RefreshDisplay();
        _timer.Start();
    }

    /// <summary>Shows the window and brings it to the front, restoring
    /// it first if it was minimised. On the window's own thread only;
    /// <see cref="ShowWindow"/> is the door for every other thread.</summary>
    public void Show()
    {
        _activated = true;
        if (AppWindow.Presenter is OverlappedPresenter
            { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        AppWindow.Show();
        Activate();
        _ = _root.Focus(FocusState.Programmatic);
    }

    /// <summary>Brings the window back from the tray. Called by the tray
    /// icon and, on a background thread, when a second launch asks for
    /// it — possibly before the message loop is even running, in which
    /// case the dispatcher queue simply holds the request until it is.
    /// A request that lands after the queue has shut down is refused by
    /// TryEnqueue itself, which is the answer a quitting agent wants.</summary>
    public void ShowWindow() => _queue.TryEnqueue(() =>
    {
        if (_cleaned)
        {
            return;
        }

        Show();
        RefreshAutoStart();
        RefreshDisplay();
    });

    /// <summary>Quits cleanly because a <c>--quit</c> launch asked.
    /// Called on a background thread, possibly before the window has
    /// ever been shown; the queue holds it either way, so an early
    /// request is honoured rather than lost.</summary>
    public void RequestQuit() => _queue.TryEnqueue(() => Quit("command-line"));

    private void Cleanup()
    {
        if (_cleaned)
        {
            return;
        }

        _cleaned = true;
        _timer.Stop();
        _tray?.Dispose();
        _server.Pairing.CodeChanged -= OnCodeChanged;
    }

    private void OnCodeChanged(PairingCodeInfo _) => _queue.TryEnqueue(() =>
    {
        if (!_cleaned)
        {
            RefreshDisplay();
        }
    });

    private void NewCode()
    {
        _server.Pairing.Regenerate();
        RefreshDisplay();
    }

    /// <summary>
    /// Quit, from the tray, this window or --quit, begun once in Core
    /// however many ask. The other windows close first — a dirty draft
    /// does not argue, because its closing sees the shutdown begun;
    /// quitting is the person at the PC saying so, and a modal editor
    /// left open was a way for the old quit to hang — then this window,
    /// the tray icon, and the application. WinUI keeps no list of open
    /// windows, so DeckUi's registry is the one closed from. The
    /// server stop itself is Program's, bounded and off this thread;
    /// see there for the v0.7.0 headless-process bug.
    /// </summary>
    private void Quit(string source = "window")
    {
        if (!_server.Shutdown.TryBegin())
        {
            return;
        }

        _quitting = true;
        _server.Log.Write(AgentLogLevel.Info, "quit-requested", $"source={source}");
        if (_tray is not null)
        {
            _tray.Visible = false;
        }

        _editor = null;
        // Every other window, newest first: a tile or hotkey dialog
        // over the editor closes before the editor it disabled, and
        // each close hands its owner back enabled.
        foreach (var window in DeckUi.OpenWindows().Reverse()
                     .Where(window => window != this))
        {
            try
            {
                window.Close();
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                // Already closing; exiting below is the backstop.
            }
        }

        if (_activated)
        {
            // A tray start that was never shown has no window to close,
            // and asking anyway is a needless way for --quit to fail.
            Close();
        }

        Cleanup();
        // The application runs until Quit says so, because a hidden
        // tray start has no shown window to count — and Program's
        // exit, never Application.Current.Exit here, so the bounded
        // server stop is not left to whatever WinUI hands back.
        Program.ExitApplication();
    }

    /// <summary>Windows signing out or shutting down is never argued
    /// with: the close that follows is a real one, not a hide. Heard by
    /// the tray icon's hidden window; see there.</summary>
    private void SessionEnding()
    {
        _quitting = true;
        _ = _server.Shutdown.TryBegin();
    }

    /// <summary>What the registry says, shown on the card and handed to
    /// the tray menu as it opens, so the two toggles cannot disagree.
    /// The tray item follows the card: an administrator program does
    /// not start from the sign-in Run key, so neither toggle offers
    /// what Windows would silently not do.</summary>
    private bool RefreshAutoStart()
    {
        var enabled = AutoStart.IsEnabled();
        _autoStart.IsChecked = enabled;
        return enabled;
    }

    private async Task SetAutoStartAsync(bool enabled)
    {
        try
        {
            AutoStart.SetEnabled(enabled);
            _server.Log.Write(AgentLogLevel.Info, "auto-start-changed",
                $"enabled={(enabled ? "true" : "false")}");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException
                                       or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException)
        {
            await MessageAsync("ol-DeckAgent",
                $"Start with Windows could not be {(enabled ? "turned on" : "turned off")}.\n\n{ex.Message}");
        }

        // Whatever happened, both toggles show what the registry says now.
        if (!_cleaned)
        {
            RefreshAutoStart();
        }
    }

    /// <summary>A message where the person can see it. A WinUI dialog
    /// belongs to a shown window, and the tray menu can ask for one
    /// while this window is hidden — an auto-start failure, above all —
    /// so a hidden window's message is the native box instead of a
    /// dialog with nowhere to stand.</summary>
    private Task MessageAsync(string title, string message)
    {
        if (!AppWindow.IsVisible)
        {
            DeckUi.MessageBox(title, message);
            return Task.CompletedTask;
        }

        return DeckUi.MessageAsync(this, title, message);
    }

    /// <summary>A remaining time as m:ss, rounded up, so a countdown
    /// never sits on 0:00 while there is still time left.</summary>
    private static string Countdown(TimeSpan remaining)
    {
        var seconds = Math.Max(0, (int)Math.Ceiling(remaining.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    private void RefreshDisplay()
    {
        if (++_ticks % 10 == 0)
        {
            RefreshAddresses(); // Adapters come and go; the router rarely does.
        }

        var pairing = _server.Pairing;
        if (pairing.LockoutRemaining is { } locked && locked > TimeSpan.Zero)
        {
            // No code at all while locked: the one that was showing is
            // invalidated and its replacement pairs with nothing yet, so
            // showing either would be a lie.
            DeckUi.SetText(_code, "Locked");
            _code.Foreground = DeckUi.MutedBrush;
            DeckUi.SetText(_codeDetail,
                $"Too many wrong codes. Pairing is locked for {Countdown(locked)}; " +
                "a new code appears when it runs out. New code here clears the lockout now.");
        }
        else if (pairing.IsExpired)
        {
            DeckUi.SetText(_code, "Expired");
            _code.Foreground = DeckUi.MutedBrush;
            DeckUi.SetText(_codeDetail, "This pairing code has expired. Generate a new one to pair a phone.");
        }
        else
        {
            var current = pairing.Current;
            DeckUi.SetText(_code, current.Code);
            _code.Foreground = DeckUi.TextBrush;
            DeckUi.SetText(_codeDetail,
                $"Expires in {Countdown(current.ExpiresAt - DateTimeOffset.UtcNow)} · single use");
        }

        var devices = _server.Tokens.Devices;
        DeckUi.SetText(_paired, devices.Count switch
        {
            0 => "No paired devices yet",
            1 => "1 paired device",
            _ => $"{devices.Count} paired devices",
        });
        var now = DateTimeOffset.UtcNow;
        var connected = devices
            .Where(d => d.LastSeenAt is { } seen && now - seen < TimeSpan.FromSeconds(15))
            .ToList();
        DeckUi.SetText(_heroTitle, connected.Count switch
        {
            1 => $"{connected[0].Name} connected",
            > 1 => $"{connected.Count} phones connected",
            _ => devices.Count == 0 ? "Pair your phone" : "No phone connected",
        });
        DeckUi.SetText(_heroDetail,
            $"Version {AgentServer.Version} \u00b7 "
            + $"{AgentModeRules.ModeName(Elevation.IsAdmin)} mode \u00b7 "
            + (_primaryAddress is null
                ? "home network only"
                : $"{_primaryAddress}:{AgentServer.Port} \u00b7 home network only"));
        RefreshDevices(devices);
    }

    /// <summary>Keeps the device rows current without rebuilding them
    /// every second: rows are only recreated when the set or order of
    /// devices changes, so the list never flickers or moves under a
    /// click. Between rebuilds, only changed words are touched.</summary>
    private void RefreshDevices(IReadOnlyList<PairedDeviceInfo> devices)
    {
        var order = string.Join(",", devices.Select(d => d.Id));
        if (order != _deviceOrder)
        {
            _deviceOrder = order;
            _devices.Children.Clear();
            _deviceRows.Clear();
            foreach (var device in devices)
            {
                _devices.Children.Add(DeviceRowControl(device));
            }
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var device in devices)
        {
            var row = _deviceRows[device.Id];
            var (status, connected) = DeviceStatus(device, now);
            if (row.Name.Text != device.Name)
            {
                row.Name.Text = device.Name;
            }

            if (row.Status.Text != status)
            {
                row.Status.Text = status;
            }

            row.Status.Foreground = connected ? DeckUi.BlueBrush : DeckUi.MutedBrush;
        }
    }

    /// <summary>One device's line under its name. The phone polls every
    /// second, so contact within 15 seconds is connected — generous
    /// enough for a slow poll or a brief Wi-Fi hiccup, short enough to
    /// mean it.</summary>
    private static (string Text, bool Connected) DeviceStatus(PairedDeviceInfo device, DateTimeOffset now)
    {
        var paired = device.PairedAt.Year < 2000
            ? "paired date unknown"
            : $"paired {Day(device.PairedAt)}";
        if (device.LastSeenAt is not { } seen)
        {
            return ($"Not seen since the update · {paired}", false);
        }

        var ago = now - seen;
        if (ago < TimeSpan.Zero)
        {
            ago = TimeSpan.Zero;
        }

        if (ago < TimeSpan.FromSeconds(15))
        {
            return ($"● Connected · {paired}", true);
        }

        var lastSeen = ago switch
        {
            { TotalSeconds: < 60 } => $"Last seen {(int)ago.TotalSeconds} seconds ago",
            { TotalMinutes: < 60 } => $"Last seen {(int)ago.TotalMinutes} min ago",
            { TotalHours: < 24 } => $"Last seen {(int)ago.TotalHours} h ago",
            _ => $"Last seen {seen.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)}",
        };
        return ($"{lastSeen} · {paired}", false);
    }

    private static string Day(DateTimeOffset when) =>
        when.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private async Task ConfirmRemoveAsync(Guid id)
    {
        // One dialog at a time: WinUI refuses a second on the same
        // window, and a double click must not be the thing that finds
        // that out.
        if (_confirmingRemove)
        {
            return;
        }

        _confirmingRemove = true;
        try
        {
            var device = _server.Tokens.Devices.FirstOrDefault(d => d.Id == id);
            if (device is null)
            {
                RefreshDisplay();
                return;
            }

            if (!await DeckUi.ConfirmAsync(this, "Remove paired device",
                    $"Remove {device.Name}?\n\nIts token stops working immediately, " +
                    "so that phone can no longer reach this PC. To use it again, " +
                    "pair it again with a new code.",
                    confirm: "Remove", danger: true)
                || _cleaned)
            {
                return;
            }

            try
            {
                _server.Tokens.Remove(id);
                _server.EditorRenders.RemoveDevice(id);
                try
                {
                    // The synced panel and its tile icons go with the pairing.
                    _server.PanelConfigs.Remove(id);
                    _server.TileIcons.RemoveDevice(id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _server.Log.Write(AgentLogLevel.Warning, "panel-config-save-failed");
                }

                _server.Log.Write(AgentLogLevel.Info, "paired-device-removed",
                    $"devices={_server.Tokens.Devices.Count}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Removed in memory, so the token is dead for this run; only
                // the file could not be updated, and the user should know.
                await MessageAsync("ol-DeckAgent",
                    "The device was removed for this run, but the paired-device " +
                    $"file could not be saved, so it may come back after a restart.\n\n{ex.Message}");
            }

            if (!_cleaned)
            {
                RefreshDisplay();
            }
        }
        finally
        {
            _confirmingRemove = false;
        }
    }

    private void RefreshAddresses()
    {
        var selected = WindowsSystem.LocalAddresses();
        if (selected.Primary is { } primary)
        {
            _ipAddress.Text = primary.Address;
            _adapter.Text = primary.AdapterName;
            _primaryAddress = primary.Address;
            // This adapter's own category, not any connection's: a VPN
            // on Public beside a Private home network is not a problem.
            SetNetworkCategory(NetworkCategories.ForAdapter(
                primary.AdapterId, WindowsNetworkCategory.Read()));
        }
        else
        {
            _ipAddress.Text = "—";
            _adapter.Text = "No local network address found. Is this PC on Wi-Fi or Ethernet?";
            _primaryAddress = null;
            SetNetworkCategory(NetworkCategory.Unknown);
        }

        _copyIp.IsEnabled = _primaryAddress is not null;
        _copyAddress.IsEnabled = _primaryAddress is not null;
        _otherAddresses.Visibility =
            selected.Others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _otherAddresses.Text = selected.Others.Count == 0
            ? string.Empty
            : "Other addresses\n" + string.Join("\n",
                selected.Others.Select(a => $"{a.Address}  ·  {a.AdapterName}"));
    }

    /// <summary>Shows the Public warning only for a connection Windows
    /// actually calls Public, and logs the change rather than every
    /// reading, so the log holds the moment it started mattering.</summary>
    private void SetNetworkCategory(NetworkCategory category)
    {
        if (category != _networkCategory)
        {
            _networkCategory = category;
            _server.Log.Write(
                category == NetworkCategory.Public ? AgentLogLevel.Warning : AgentLogLevel.Info,
                category == NetworkCategory.Public ? "public-network" : "network-category",
                $"category={category}");
        }

        _publicWarning.Visibility =
            category == NetworkCategory.Public ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyAddress(bool withPort)
    {
        if (_primaryAddress is { } address)
        {
            Copy(withPort ? $"{address}:{AgentServer.Port}" : address, _addressFeedback,
                withPort ? "IP and port copied." : "IP address copied.");
        }
    }

    /// <summary>The clipboard, with the answer on screen. Another
    /// program can hold it for a moment, which costs the copy and says
    /// so. Flushed, so what was copied is still there after the agent
    /// quits instead of being a promise only this process could keep.</summary>
    private static void Copy(string text, TextBlock feedback, string copied)
    {
        try
        {
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            feedback.Text = copied;
            feedback.Foreground = DeckUi.BlueBrush;
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            feedback.Text = "The clipboard was busy; try again.";
            feedback.Foreground = DeckUi.AmberBrush;
        }

        feedback.Visibility = Visibility.Visible;
    }

    private static TextBlock Feedback()
    {
        var words = Small(string.Empty);
        words.Margin = new Thickness(0, 10, 0, 0);
        words.Visibility = Visibility.Collapsed;
        return words;
    }

    private static TextBlock Small(string text) => DeckUi.Text(text, 14, brush: DeckUi.MutedBrush);

    private static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    private static Border SpacedCard(UIElement child)
    {
        var card = DeckUi.Card(child);
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    /// <summary>A card's one action, the card's whole width. WinUI
    /// buttons size to their words unless told otherwise, and a short
    /// button adrift in a wide card is not the clean look either.</summary>
    private static Button Wide(Button button, double top = 14)
    {
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, top, 0, 0);
        return button;
    }

    /// <summary>Two buttons at the same width with a gap, their words
    /// wrapping inside them at a narrow window instead of clipping.</summary>
    private static Grid Pair(Button first, Button second, double top = 0)
    {
        var grid = new Grid { Margin = new Thickness(0, top, 0, 0) };
        grid.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        first.HorizontalAlignment = HorizontalAlignment.Stretch;
        second.HorizontalAlignment = HorizontalAlignment.Stretch;
        first.Margin = new Thickness(0, 0, 4, 0);
        second.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(second, 1);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private UIElement Hero()
    {
        var panel = Stack(_heroTitle, _heroDetail);
        panel.Margin = new Thickness(0, 0, 0, 20);
        panel.Spacing = 5;
        return panel;
    }

    /// <summary>The mode in force, said where it matters. Task
    /// Manager is the concrete case: it runs at high integrity, so
    /// Windows refuses a medium-integrity non-admin agent's graceful
    /// close (error 5) however politely it asks, and this agent never
    /// force-kills. Switching starts the other executable itself —
    /// its manifest is what asks Windows for administrator rights,
    /// no elevation trick — and quits this copy only once that one
    /// is really running, so a declined prompt changes nothing. It
    /// used to open Explorer on the file and quit, which left the
    /// switch to a double-click and, on the real PC, a non-admin
    /// agent again with nothing saying why.</summary>
    private Border ModeCard()
    {
        var integrity = Elevation.OwnIntegrity switch
        {
            >= 0x3000 => "high integrity",
            >= 0x2000 => "medium integrity",
            { } => "low integrity",
            null => "integrity unknown",
        };
        var panel = Stack(
            DeckUi.Label("Agent mode"),
            DeckUi.Text(
                $"{AgentModeRules.ModeName(Elevation.IsAdmin)} \u00b7 {integrity}",
                17, bold: true),
            Small(Elevation.IsAdmin
                ? "This copy runs with administrator rights and serves the "
                  + "home network. It can gracefully close elevated windows "
                  + "such as Task Manager, describe protected processes, use "
                  + "the location device switch and open programs that demand "
                  + "administrator rights. Ordinary programs opened from tiles "
                  + "still open without them. The non-admin executable is the "
                  + "safer default."
                : "The safer default. Windows will not let this non-admin "
                  + "agent close Task Manager or other elevated windows: they "
                  + "run at high integrity and the graceful close is refused "
                  + "(error 5). Nothing is force-killed. To control those "
                  + "windows, switch to the Admin agent below and approve "
                  + "Windows' prompt. Both share the same pairing, layouts "
                  + "and port; run either, not both."));
        panel.Spacing = 4;
        var button = Wide(DeckUi.Button(Elevation.IsAdmin
            ? "Switch to Non-admin agent\u2026"
            : "Switch to Admin agent\u2026"));
        button.Click += async (_, _) => await SwitchModeAsync();
        panel.Children.Add(button);
        return SpacedCard(panel);
    }

    /// <summary>The switch, whole: the other executable found in the
    /// published layout, confirmed, started, and only then this copy
    /// quit. The successor waits for the single-instance claim and
    /// the port (see ModeSwitchHandoff), so the order here is what
    /// makes a declined administrator prompt or a refused start
    /// leave this agent serving instead of nothing. Every outcome is
    /// a log line without a path, and every failure a dialog that
    /// says this agent is still running.</summary>
    private async Task SwitchModeAsync()
    {
        if (_switchingMode)
        {
            return;
        }

        _switchingMode = true;
        try
        {
            var admin = Elevation.IsAdmin;
            var wanted = ModeSwitchRules.TargetExecutable(admin);
            var here = Environment.ProcessPath is { } path
                ? Path.GetDirectoryName(path)
                : null;
            var target = here is null
                ? null
                : ModeSwitchRules.Candidates(here, admin).FirstOrDefault(File.Exists);
            if (target is null)
            {
                _server.Log.Write(AgentLogLevel.Warning, "mode-switch-failed",
                    $"to={(admin ? "non-admin" : "admin")} kind=not-found");
                await MessageAsync("Switch agent mode",
                    $"{wanted} was not found beside this agent, so nothing was "
                    + "quit and this agent is still running.\n\nThe two agents "
                    + "are two whole folders side by side; keep them that way, "
                    + $"or quit this agent and start {wanted} from its own "
                    + "folder. One copy runs at a time, and both share the "
                    + "same pairing, layouts and port.");
                return;
            }

            if (!await DeckUi.ConfirmAsync(this, "Switch agent mode",
                    $"Switch from the {AgentModeRules.ModeName(admin)} agent "
                    + $"to the {AgentModeRules.ModeName(!admin)} agent?\n\n"
                    + (admin
                        ? "The non-admin agent starts without administrator "
                          + "rights and this copy quits once it is running."
                        : "Windows will ask for administrator rights for "
                          + "ol-DeckAgent-Admin.exe. Approve its prompt and "
                          + "this copy quits once the Admin agent is running; "
                          + "decline it and this agent simply keeps running.")
                    + " The phone disconnects for the moment of the switch "
                    + "and reconnects to the same pairing, layouts and port.",
                    "Switch"))
            {
                return;
            }

            var launch = ModeSwitchHandoff.StartSuccessor(target, admin);
            if (!launch.Started)
            {
                _server.Log.Write(AgentLogLevel.Warning,
                    launch.Cancelled ? "mode-switch-cancelled" : "mode-switch-failed",
                    $"to={(admin ? "non-admin" : "admin")}"
                    + (launch.Error is { } error ? $" error={error}" : string.Empty));
                await MessageAsync("Switch agent mode", launch.Cancelled
                    ? "Windows' administrator prompt was declined, so nothing "
                      + "was switched and this non-admin agent is still "
                      + "running."
                    : $"{wanted} could not be started"
                      + (launch.Error is { } code ? $" (Windows error {code})" : string.Empty)
                      + ", so nothing was quit and this agent is still "
                      + "running.\n\nCopy diagnostics carries the log line "
                      + "for this.");
                return;
            }

            _server.Log.Write(AgentLogLevel.Info, "mode-switch-started",
                $"to={(admin ? "non-admin" : "admin")}");
            Quit("mode-switch");
        }
        finally
        {
            _switchingMode = false;
        }
    }

    private Border AppearanceCard()
    {
        var panel = Stack(
            DeckUi.Label("Appearance & deck"),
            Small(
                "A paired phone's name, accent and stress colours (colour "
                + "wheel first), theme, corners, text size, start page, "
                + "header, clock, idle dimming and GitHub CI line. It is its "
                + "own page in the editor; the Layout inspector is the "
                + "selected tile only."));
        var open = Wide(DeckUi.Button("Open Appearance & deck"));
        open.Click += async (_, _) => await EditLayoutAsync(appearance: true);
        panel.Children.Add(open);
        return SpacedCard(panel);
    }

    private Border MachineCard()
    {
        // IP address and port side by side but separately labelled, the
        // way the phone asks for them: two boxes, two values. Star
        // columns and wrapping words, so a long address can never push
        // the port off the card.
        var address = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        address.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        address.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        address.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        address.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var port = DeckUi.Text(AgentServer.Port.ToString(), 22, bold: true);
        AutomationProperties.SetName(port, "Port");
        var ipLabel = DeckUi.Label("IP address");
        var portLabel = DeckUi.Label("Port");
        portLabel.Margin = new Thickness(16, 0, 0, 6);
        port.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(portLabel, 1);
        Grid.SetRow(_ipAddress, 1);
        Grid.SetColumn(port, 1);
        Grid.SetRow(port, 1);
        address.Children.Add(ipLabel);
        address.Children.Add(portLabel);
        address.Children.Add(_ipAddress);
        address.Children.Add(port);

        return SpacedCard(Stack(
            DeckUi.Label("PC name"),
            DeckUi.Text(_server.HostName, 18, bold: true),
            address,
            _adapter,
            Pair(_copyIp, _copyAddress, top: 14),
            _addressFeedback,
            _publicWarning,
            _otherAddresses));
    }

    private Border PairingCard()
    {
        var button = Wide(DeckUi.Button("New code    (Ctrl+R)", primary: true));
        button.Click += (_, _) => NewCode();
        return SpacedCard(Stack(DeckUi.Label("Pairing code"), _code, _codeDetail, button));
    }

    private Border DevicesCard() =>
        SpacedCard(Stack(DeckUi.Label("Paired devices"), _paired, _devices));

    private Border DeviceRowControl(PairedDeviceInfo device)
    {
        // No maximum width on the words: the star column is what the
        // window actually has, the name and status wrap in it, and
        // Remove keeps its own auto column.
        var name = DeckUi.Text(device.Name, 15, bold: true);
        var status = Small(string.Empty);
        status.Margin = new Thickness(0, 3, 0, 0);
        _deviceRows[device.Id] = new DeviceRow(name, status);

        var remove = DeckUi.Button("Remove", danger: true);
        remove.Margin = new Thickness(14, 0, 0, 0);
        remove.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(remove, $"Remove {device.Name}");
        var id = device.Id;
        remove.Click += async (_, _) => await ConfirmRemoveAsync(id);

        var row = new Grid();
        row.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(remove, 1);
        row.Children.Add(Stack(name, status));
        row.Children.Add(remove);
        return new Border
        {
            Background = DeckUi.RaisedBrush,
            Child = row,
            CornerRadius = new CornerRadius(EditorDesign.CardRadius),
            Margin = new Thickness(0, 10, 0, 0),
            Padding = new Thickness(14, 11, 14, 11),
        };
    }

    /// <summary>The warning for the setup failure that started this:
    /// Ethernet set to Public, the firewall quite correctly blocking
    /// the phone, and nothing on screen saying why. It explains, and
    /// opens Windows Settings; it never changes the category, because
    /// deciding a network is trusted is the PC owner's call.</summary>
    private Border CreatePublicWarning()
    {
        var text = DeckUi.Text(
            "This connection is set to Public. Windows Firewall usually " +
            "blocks the phone on Public networks, even if you allowed " +
            "ol-DeckAgent on Private ones, so pairing will probably fail. " +
            "If this is your home network, change it to Private in Windows " +
            "Settings: Network & internet, then Ethernet or Wi-Fi, then " +
            "your network. ol-DeckAgent never changes this for you.",
            14, brush: DeckUi.AmberBrush);
        var settings = Wide(DeckUi.Button("Open Windows network settings"), top: 12);
        settings.Click += async (_, _) => await OpenNetworkSettingsAsync();
        return new Border
        {
            // No outline: the raised surface and the amber words are
            // the warning, the way the phone draws one.
            Background = DeckUi.RaisedBrush,
            Child = Stack(text, settings),
            CornerRadius = new CornerRadius(EditorDesign.CardRadius),
            Margin = new Thickness(0, 14, 0, 0),
            Padding = new Thickness(14),
            Visibility = Visibility.Collapsed,
        };
    }

    private async Task OpenNetworkSettingsAsync()
    {
        try
        {
            // A fixed Windows scheme, the way the Settings shortcut is
            // opened; nothing about the network goes with it.
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:network",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception
                                       or IOException or InvalidOperationException)
        {
            await MessageAsync("ol-DeckAgent",
                "Windows Settings could not be opened. Open it yourself and " +
                "go to Network & internet, then Ethernet or Wi-Fi.");
        }
    }

    /// <summary>The PC layout editor's door. It edits a panel the phone
    /// has synced, so before any phone has, the button says what has to
    /// happen first rather than opening an invented panel.</summary>
    private Border LayoutCard()
    {
        var panel = Stack(
            DeckUi.Label("Phone layout"),
            Small(
                "Arrange a paired phone's pages, card words, colours and settings " +
                "here, with the mouse. PC apps and command hotkeys are managed in " +
                "the editor too, in their own sections of the tile library. Save " +
                "queues the edit and the phone applies it when it next syncs, " +
                "offline included; if the phone changed its panel meanwhile, the " +
                "editor asks instead of overwriting it."));
        foreach (var warning in new[]
                 {
                     _server.PanelConfigs.LoadWarning,
                     _server.CustomApps.LoadWarning,
                     _server.Commands.LoadWarning,
                 })
        {
            if (warning is not null)
            {
                var words = DeckUi.Text(warning, 14, brush: DeckUi.AmberBrush);
                words.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(words);
            }
        }

        var edit = Wide(DeckUi.Button("Edit layout"));
        edit.Click += async (_, _) => await EditLayoutAsync();
        panel.Children.Add(edit);
        return SpacedCard(panel);
    }

    private async Task EditLayoutAsync(bool appearance = false)
    {
        if (_editor is not null)
        {
            // Modal already: the editor that is open is the answer to a
            // second click, not another editor over it.
            _editor.Activate();
            return;
        }

        var synced = _server.Tokens.Devices
            .Where(device => _server.PanelConfigs.HasConfig(device.Id))
            .ToList();
        if (synced.Count == 0)
        {
            await MessageAsync("Edit layout",
                "No phone layout has synced yet.\n\nUpdate ol. deck on the phone, " +
                "connect it to this PC once so it can sync its panel, then try again.");
            return;
        }

        var editor = new LayoutEditorWindow(_server, synced, appearance);
        _editor = editor;
        try
        {
            await editor.ShowModalAsync(this);
        }
        finally
        {
            if (_editor == editor)
            {
                _editor = null;
            }
        }

        if (!_cleaned)
        {
            RefreshDisplay();
        }
    }

    private Border DiagnosticsCard()
    {
        var copy = Wide(DeckUi.Button("Copy diagnostics"));
        copy.Click += (_, _) => CopyDiagnostics();
        return SpacedCard(Stack(
            DeckUi.Label("Diagnostics"),
            Small(
                "A short rotating log of starts, stops, pairing outcomes and " +
                "failures is kept with the agent's data. Codes, tokens, track " +
                "titles, addresses and program locations are never logged. " +
                "Copy diagnostics puts the version, counts and recent log on " +
                "the clipboard, and nothing else."),
            copy,
            _diagnosticsFeedback));
    }

    private void CopyDiagnostics()
    {
        // The window may have sat in the tray while the network changed.
        RefreshAddresses();
        // The backend's one call, with the category just refreshed
        // above: it carries mode/integrity, recording signals, the
        // last app close and the slow summary a window-built report
        // would have left unknown.
        var report = _server.DiagnosticsText(_networkCategory);
        Copy(report, _diagnosticsFeedback, "Diagnostics copied.");
    }

    private Border StartupCard()
    {
        var words = Small(
            Elevation.IsAdmin
                ? "Windows does not start an administrator program from the "
                  + "sign-in Run key without a prompt it will not show there, "
                  + "so auto-start belongs to the non-admin executable. "
                  + "Start this copy yourself when you want it."
                : "Starts hidden in the system tray when you sign in to Windows. "
                  + "Your account only; no admin rights, and off until you turn it on.");
        words.Margin = new Thickness(0, 8, 0, 0);
        _autoStart.IsEnabled = !Elevation.IsAdmin;
        return SpacedCard(Stack(DeckUi.Label("Startup"), _autoStart, words));
    }

    private Border WindowButtons()
    {
        var hide = DeckUi.Button("Hide to tray");
        hide.Click += (_, _) => AppWindow.Hide();
        var quit = DeckUi.Button("Quit agent");
        quit.Click += (_, _) => Quit();
        return new Border
        {
            // The bar's own surface against the page, no divider line.
            Background = DeckUi.BarBrush,
            Child = Pair(hide, quit),
            Padding = new Thickness(20, 10, 20, 10),
        };
    }

    /// <summary>The two lines of one device row, kept so the one-second
    /// refresh can update them in place.</summary>
    private sealed record DeviceRow(TextBlock Name, TextBlock Status);

    /// <summary>
    /// The tray icon (TrayIcon.cs, the agent's only one) and its menu,
    /// the items the old menu had: Open, New code, Start with Windows
    /// with its tick read from the registry as the menu opens and
    /// disabled for the admin executable, Quit. Double-click shows
    /// the window, an Explorer restart re-adds the icon, and Windows
    /// ending the session is heard by the tray's hidden window even
    /// on a tray start that never showed this one.
    ///
    /// A tray icon that will not be made is logged and lived without:
    /// the window still opens, serves and quits, and looks are never a
    /// reason for the phone to lose its agent.
    /// </summary>
    private TrayIcon? CreateTray()
    {
        // What the registry said as the menu opened, so the tick and
        // the toggle it makes are the same answer.
        var autoStart = false;
        try
        {
            return new TrayIcon("ol-DeckAgent", ShowWindow,
                [
                    new TrayMenuItem("Open ol-DeckAgent", ShowWindow),
                    new TrayMenuItem("New code", () =>
                    {
                        // A new code nobody can see helps nobody: show
                        // the window too.
                        NewCode();
                        ShowWindow();
                    }),
                    TrayMenuItem.Separator,
                    new TrayMenuItem("Start with Windows",
                        () => _ = SetAutoStartAsync(!autoStart),
                        IsChecked: () => autoStart,
                        IsEnabled: () => !Elevation.IsAdmin),
                    TrayMenuItem.Separator,
                    // Deferred past the tray window's own message:
                    // Quit destroys the hidden window whose procedure
                    // is on the stack right now, a needless way to
                    // fail at the first step of quitting.
                    new TrayMenuItem("Quit",
                        () => _queue.TryEnqueue(() => Quit("tray"))),
                ],
                menuOpening: () => autoStart = RefreshAutoStart(),
                sessionEnding: SessionEnding);
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or DllNotFoundException
                                       or EntryPointNotFoundException)
        {
            _server.Log.Write(AgentLogLevel.Warning, "tray-icon-unavailable");
            return null;
        }
    }
}
