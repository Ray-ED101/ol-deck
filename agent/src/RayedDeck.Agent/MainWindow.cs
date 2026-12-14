using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using RayedDeck.Core;
using Forms = System.Windows.Forms;

namespace RayedDeck.Agent;

/// <summary>
/// The agent window, in the phone panel's visual language: absolute
/// black, ink cards, white text, blue accent. Code-only WPF (see
/// <see cref="WpfUi"/> for why there are no XAML files), so the layout
/// is measured in device-independent units and built from auto and star
/// rows, wrapping words and a scrolling middle: at any display scale
/// or window size the cards grow or scroll instead of cutting their
/// words off, and Hide and Quit stay docked below the scroll, always
/// on screen.
///
/// It shows the address and pairing code, the paired devices (which can
/// be removed here), the door to the layout editor — where PC apps and
/// command hotkeys are managed, beside the tiles they are for — the
/// auto-start toggle, and the diagnostics. A home connection Windows
/// calls Public is warned about where the address is, because that is
/// the setup failure that looks like nothing working. Closing the
/// window only hides it to the system tray — the server keeps serving
/// the phone — and Quit, here or in the tray menu, is what stops the
/// agent. The tray icon is the one WinForms piece left, because WPF has
/// none of its own.
/// </summary>
internal sealed class MainWindow : Window
{
    private readonly AgentServer _server;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TextBlock _ipAddress;
    private readonly TextBlock _adapter;
    private readonly TextBlock _otherAddresses;
    private readonly TextBlock _code;
    private readonly TextBlock _codeDetail;
    private readonly TextBlock _paired;
    private readonly StackPanel _devices = new();
    private readonly CheckBox _autoStart;
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ToolStripMenuItem _trayAutoStart =
        new("Start with Windows") { CheckOnClick = true };
    private readonly Dictionary<Guid, DeviceRow> _deviceRows = [];
    private readonly Border _publicWarning;
    private readonly Button _copyIp;
    private readonly Button _copyAddress;
    private readonly TextBlock _addressFeedback;
    private readonly TextBlock _diagnosticsFeedback;
    private string _deviceOrder = string.Empty;
    private string? _primaryAddress;
    private NetworkCategory _networkCategory = NetworkCategory.Unknown;
    private bool _quitting;
    private bool _cleaned;
    private int _ticks;

    public MainWindow(AgentServer server)
    {
        _server = server;
        Title = "ol-DeckAgent";
        WpfUi.Apply(this);
        // Roomy on a normal display, clamped to the work area on a
        // small one, and never smaller than the cards can wrap in.
        WpfUi.FitToWorkArea(this, width: 560, height: 780, minWidth: 420, minHeight: 520);

        _ipAddress = WpfUi.Text("—", 23, bold: true);
        AutomationProperties.SetName(_ipAddress, "IP address");
        _adapter = Small(string.Empty);
        _adapter.Margin = new Thickness(0, 6, 0, 0);
        _otherAddresses = Small(string.Empty);
        _otherAddresses.Margin = new Thickness(0, 14, 0, 0);
        _code = WpfUi.Text(string.Empty, 46, bold: true);
        AutomationProperties.SetName(_code, "Pairing code");
        _codeDetail = Small(string.Empty);
        _codeDetail.Margin = new Thickness(0, 4, 0, 0);
        _paired = WpfUi.Text(string.Empty, 15);
        _autoStart = WpfUi.Check("Start with Windows", isChecked: false);
        // Click, not Checked: refreshing the toggle from the registry
        // must never write to the registry.
        _autoStart.Click += (_, _) => SetAutoStart(_autoStart.IsChecked == true);
        _publicWarning = CreatePublicWarning();
        _copyIp = WpfUi.Button("Copy IP");
        _copyIp.Click += (_, _) => CopyAddress(withPort: false);
        _copyAddress = WpfUi.Button("Copy IP:port");
        _copyAddress.Click += (_, _) => CopyAddress(withPort: true);
        _addressFeedback = Feedback();
        _diagnosticsFeedback = Feedback();

        var cards = new StackPanel { Margin = new Thickness(24, 22, 24, 18) };
        cards.Children.Add(Header());
        cards.Children.Add(MachineCard());
        cards.Children.Add(PairingCard());
        cards.Children.Add(DevicesCard());
        cards.Children.Add(LayoutCard());
        cards.Children.Add(StartupCard());
        cards.Children.Add(DiagnosticsCard());
        var guidance = Small(
            "On the phone, join the same home Wi-Fi and enter the IP address, " +
            "port and pairing code above. If Windows Firewall asks, allow " +
            "Private networks only. Never port-forward this agent to the internet. " +
            "Closing this window hides it to the system tray and the agent " +
            "keeps running; Quit stops it.");
        guidance.Margin = new Thickness(2, 4, 2, 6);
        cards.Children.Add(guidance);

        // The cards scroll; Hide and Quit are docked outside the scroll,
        // so no window height can push them out of reach.
        var root = new DockPanel();
        var bottom = WindowButtons();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(WpfUi.Scroll(cards));
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control)
            {
                NewCode();
                e.Handled = true;
            }
        };
        if (Application.Current is { } app)
        {
            // Windows signing out or shutting down is never argued with:
            // the close that follows is a real one, not a hide.
            app.SessionEnding += (_, _) => _quitting = true;
        }

        _tray = CreateTray();
        RefreshAutoStart();

        // Failure rotation, a lockout and single use change the pairing
        // state from a server thread; the event (marshalled here) plus
        // the one-second timer keep the window showing the state that
        // is actually in force, countdowns included.
        _server.Pairing.CodeChanged += OnCodeChanged;
        _timer.Tick += (_, _) =>
        {
            if (IsVisible)
            {
                RefreshDisplay();
            }
        };
        RefreshAddresses();
        RefreshDisplay();
        _timer.Start();
    }

    /// <summary>Brings the window back from the tray. Called by the tray
    /// icon and, on a background thread, when a second launch asks for
    /// it — possibly before the message loop is even running, in which
    /// case the dispatcher simply holds the request until it is.</summary>
    public void ShowWindow()
    {
        if (Dispatcher.HasShutdownStarted)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            Show();
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            Focus();
            RefreshAutoStart();
            RefreshDisplay();
        });
    }

    /// <summary>Quits cleanly because a <c>--quit</c> launch asked.
    /// Called on a background thread, possibly before the window has
    /// ever been shown; the dispatcher queues it either way, so an
    /// early request is honoured rather than lost.</summary>
    public void RequestQuit()
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(() => Quit("command-line"));
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // The X button (and Alt+F4) hide to the tray; the phone keeps
        // its agent. Quit and Windows ending the session set _quitting
        // first. WPF does not say why a close was asked for, so unlike
        // the WinForms window this one cannot tell Task Manager's End
        // task from the X — both hide, and Quit is in the tray menu.
        if (!_quitting)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        Cleanup();
        base.OnClosed(e);
    }

    private void Cleanup()
    {
        if (_cleaned)
        {
            return;
        }

        _cleaned = true;
        _timer.Stop();
        _tray.Visible = false;
        _tray.ContextMenuStrip?.Dispose();
        _tray.Dispose();
        _server.Pairing.CodeChanged -= OnCodeChanged;
    }

    private void OnCodeChanged(PairingCodeInfo _)
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(RefreshDisplay);
        }
    }

    private void NewCode()
    {
        _server.Pairing.Regenerate();
        RefreshDisplay();
    }

    private void Quit(string source = "window")
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        _server.Log.Write(AgentLogLevel.Info, "quit-requested", $"source={source}");
        _tray.Visible = false;
        if (IsLoaded)
        {
            Close();
        }

        Cleanup();
        // Explicit shutdown is the program's mode (a hidden tray start
        // has no shown window to count), so Quit says so itself.
        Application.Current?.Shutdown();
    }

    private Forms.NotifyIcon CreateTray()
    {
        var open = new Forms.ToolStripMenuItem("Open ol-DeckAgent");
        open.Click += (_, _) => ShowWindow();
        var newCode = new Forms.ToolStripMenuItem("New code");
        newCode.Click += (_, _) =>
        {
            // A new code nobody can see helps nobody: show the window too.
            NewCode();
            ShowWindow();
        };
        _trayAutoStart.Click += (_, _) => SetAutoStart(_trayAutoStart.Checked);
        var quit = new Forms.ToolStripMenuItem("Quit");
        quit.Click += (_, _) => Quit("tray");

        var menu = new Forms.ContextMenuStrip
        {
            BackColor = System.Drawing.Color.FromArgb(0x14, 0x14, 0x1A),
            Font = new System.Drawing.Font(WpfUi.Family.Source, 10.5f),
            ForeColor = System.Drawing.Color.White,
            Renderer = new Forms.ToolStripProfessionalRenderer(new DarkMenuColors())
            {
                RoundedEdges = false,
            },
            ShowImageMargin = true,
        };
        foreach (var item in new[] { open, newCode, _trayAutoStart, quit })
        {
            item.ForeColor = System.Drawing.Color.White;
            item.Padding = new Forms.Padding(6, 5, 6, 5);
        }

        menu.Items.AddRange(
            [open, newCode, new Forms.ToolStripSeparator(), _trayAutoStart,
             new Forms.ToolStripSeparator(), quit]);
        menu.Opening += (_, _) => RefreshAutoStart();

        var tray = new Forms.NotifyIcon
        {
            ContextMenuStrip = menu,
            Icon = WpfUi.AppDrawingIcon() ?? System.Drawing.SystemIcons.Application,
            Text = "ol-DeckAgent",
            Visible = true,
        };
        tray.DoubleClick += (_, _) => ShowWindow();
        return tray;
    }

    /// <summary>The tray menu in the window's colours, as far as the
    /// WinForms renderer allows: ink ground, raised hover, no pale
    /// gradients or image margin.</summary>
    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        private static System.Drawing.Color Ink => System.Drawing.Color.FromArgb(0x14, 0x14, 0x1A);
        private static System.Drawing.Color Raised => System.Drawing.Color.FromArgb(0x28, 0x28, 0x34);
        private static System.Drawing.Color Edge => System.Drawing.Color.FromArgb(0x31, 0x31, 0x3D);

        public override System.Drawing.Color ToolStripDropDownBackground => Ink;
        public override System.Drawing.Color MenuBorder => Edge;
        public override System.Drawing.Color MenuItemBorder => Edge;
        public override System.Drawing.Color MenuItemSelected => Raised;
        public override System.Drawing.Color MenuItemSelectedGradientBegin => Raised;
        public override System.Drawing.Color MenuItemSelectedGradientEnd => Raised;
        public override System.Drawing.Color MenuItemPressedGradientBegin => Ink;
        public override System.Drawing.Color MenuItemPressedGradientMiddle => Ink;
        public override System.Drawing.Color MenuItemPressedGradientEnd => Ink;
        public override System.Drawing.Color ImageMarginGradientBegin => Ink;
        public override System.Drawing.Color ImageMarginGradientMiddle => Ink;
        public override System.Drawing.Color ImageMarginGradientEnd => Ink;
        public override System.Drawing.Color SeparatorDark => Edge;
        public override System.Drawing.Color SeparatorLight => Ink;
        public override System.Drawing.Color CheckBackground => Raised;
        public override System.Drawing.Color CheckSelectedBackground => Raised;
        public override System.Drawing.Color CheckPressedBackground => Raised;
        public override System.Drawing.Color ButtonSelectedHighlight => Raised;
        public override System.Drawing.Color ButtonSelectedHighlightBorder => Edge;
    }

    private void RefreshAutoStart()
    {
        var enabled = AutoStart.IsEnabled();
        _autoStart.IsChecked = enabled;
        _trayAutoStart.Checked = enabled;
    }

    private void SetAutoStart(bool enabled)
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
            WpfUi.Message(this, "ol-DeckAgent",
                $"Start with Windows could not be {(enabled ? "turned on" : "turned off")}.\n\n{ex.Message}");
        }

        // Whatever happened, both toggles show what the registry says now.
        RefreshAutoStart();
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
            _code.Text = "Locked";
            _code.Foreground = WpfUi.MutedBrush;
            _codeDetail.Text =
                $"Too many wrong codes. Pairing is locked for {Countdown(locked)}; " +
                "a new code appears when it runs out. New code here clears the lockout now.";
        }
        else if (pairing.IsExpired)
        {
            _code.Text = "Expired";
            _code.Foreground = WpfUi.MutedBrush;
            _codeDetail.Text = "This pairing code has expired. Generate a new one to pair a phone.";
        }
        else
        {
            var current = pairing.Current;
            _code.Text = current.Code;
            _code.Foreground = WpfUi.TextBrush;
            _codeDetail.Text =
                $"Expires in {Countdown(current.ExpiresAt - DateTimeOffset.UtcNow)} · single use";
        }

        var devices = _server.Tokens.Devices;
        _paired.Text = devices.Count switch
        {
            0 => "No paired devices yet",
            1 => "1 paired device",
            _ => $"{devices.Count} paired devices",
        };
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

            row.Status.Foreground = connected ? WpfUi.BlueBrush : WpfUi.MutedBrush;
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

    private void ConfirmRemove(Guid id)
    {
        var device = _server.Tokens.Devices.FirstOrDefault(d => d.Id == id);
        if (device is null)
        {
            RefreshDisplay();
            return;
        }

        if (!WpfUi.Confirm(this, "Remove paired device",
                $"Remove {device.Name}?\n\nIts token stops working immediately, " +
                "so that phone can no longer reach this PC. To use it again, " +
                "pair it again with a new code.",
                confirm: "Remove", danger: true))
        {
            return;
        }

        try
        {
            _server.Tokens.Remove(id);
            try
            {
                // The synced panel goes with the pairing.
                _server.PanelConfigs.Remove(id);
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
            WpfUi.Message(this, "ol-DeckAgent",
                "The device was removed for this run, but the paired-device " +
                $"file could not be saved, so it may come back after a restart.\n\n{ex.Message}");
        }

        RefreshDisplay();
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
    /// so.</summary>
    private static void Copy(string text, TextBlock feedback, string copied)
    {
        try
        {
            Clipboard.SetText(text);
            feedback.Text = copied;
            feedback.Foreground = WpfUi.BlueBrush;
        }
        catch (ExternalException)
        {
            feedback.Text = "The clipboard was busy; try again.";
            feedback.Foreground = WpfUi.AmberBrush;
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

    private static TextBlock Small(string text) => WpfUi.Text(text, 14, brush: WpfUi.MutedBrush);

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
        var card = WpfUi.Card(child);
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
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
        first.Margin = new Thickness(0, 0, 6, 0);
        second.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(second, 1);
        grid.Children.Add(first);
        grid.Children.Add(second);
        return grid;
    }

    private UIElement Header()
    {
        var panel = Stack(
            WpfUi.Text("ol-DeckAgent", 32, bold: true),
            Small($"Version {AgentServer.Version} · home network only"));
        panel.Margin = new Thickness(2, 0, 2, 18);
        return panel;
    }

    private Border MachineCard()
    {
        // IP address and port side by side but separately labelled, the
        // way the phone asks for them: two boxes, two values. Star
        // columns and wrapping words, so a long address can never push
        // the port off the card.
        var address = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        address.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        address.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        address.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        address.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var port = WpfUi.Text(AgentServer.Port.ToString(), 23, bold: true);
        AutomationProperties.SetName(port, "Port");
        var ipLabel = WpfUi.Label("IP address");
        var portLabel = WpfUi.Label("Port");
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
            WpfUi.Label("PC name"),
            WpfUi.Text(_server.HostName, 18, bold: true),
            address,
            _adapter,
            Pair(_copyIp, _copyAddress, top: 16),
            _addressFeedback,
            _publicWarning,
            _otherAddresses));
    }

    private Border PairingCard()
    {
        var button = WpfUi.Button("New code    (Ctrl+R)", primary: true);
        button.Margin = new Thickness(0, 16, 0, 0);
        button.Click += (_, _) => NewCode();
        return SpacedCard(Stack(WpfUi.Label("Pairing code"), _code, _codeDetail, button));
    }

    private Border DevicesCard() =>
        SpacedCard(Stack(WpfUi.Label("Paired devices"), _paired, _devices));

    private Border DeviceRowControl(PairedDeviceInfo device)
    {
        // No maximum width on the words any more: the star column is
        // what the window actually has, the name and status wrap in it,
        // and Remove keeps its own auto column.
        var name = WpfUi.Text(device.Name, 15, bold: true);
        var status = Small(string.Empty);
        status.Margin = new Thickness(0, 3, 0, 0);
        _deviceRows[device.Id] = new DeviceRow(name, status);

        var remove = WpfUi.Button("Remove", danger: true);
        remove.Margin = new Thickness(14, 0, 0, 0);
        remove.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(remove, $"Remove {device.Name}");
        var id = device.Id;
        remove.Click += (_, _) => ConfirmRemove(id);

        var row = new Grid();
        row.ColumnDefinitions.Add(
            new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(remove, 1);
        row.Children.Add(Stack(name, status));
        row.Children.Add(remove);
        return new Border
        {
            Background = WpfUi.RaisedBrush,
            BorderBrush = WpfUi.BorderBrush,
            BorderThickness = new Thickness(1),
            Child = row,
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(16, 13, 16, 13),
        };
    }

    /// <summary>The warning for the setup failure that started this:
    /// Ethernet set to Public, the firewall quite correctly blocking
    /// the phone, and nothing on screen saying why. It explains, and
    /// opens Windows Settings; it never changes the category, because
    /// deciding a network is trusted is the PC owner's call.</summary>
    private Border CreatePublicWarning()
    {
        var text = WpfUi.Text(
            "This connection is set to Public. Windows Firewall usually " +
            "blocks the phone on Public networks, even if you allowed " +
            "ol-DeckAgent on Private ones, so pairing will probably fail. " +
            "If this is your home network, change it to Private in Windows " +
            "Settings: Network & internet, then Ethernet or Wi-Fi, then " +
            "your network. ol-DeckAgent never changes this for you.",
            14, brush: WpfUi.AmberBrush);
        var settings = WpfUi.Button("Open Windows network settings");
        settings.Margin = new Thickness(0, 14, 0, 0);
        settings.Click += (_, _) => OpenNetworkSettings();
        return new Border
        {
            Background = WpfUi.RaisedBrush,
            BorderBrush = WpfUi.AmberBrush,
            BorderThickness = new Thickness(1),
            Child = Stack(text, settings),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(0, 16, 0, 0),
            Padding = new Thickness(16),
            Visibility = Visibility.Collapsed,
        };
    }

    private void OpenNetworkSettings()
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
            WpfUi.Message(this, "ol-DeckAgent",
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
            WpfUi.Label("Phone layout"),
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
                var words = WpfUi.Text(warning, 14, brush: WpfUi.AmberBrush);
                words.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(words);
            }
        }

        var edit = WpfUi.Button("Edit layout");
        edit.Margin = new Thickness(0, 16, 0, 0);
        edit.Click += (_, _) => EditLayout();
        panel.Children.Add(edit);
        return SpacedCard(panel);
    }

    private void EditLayout()
    {
        var synced = _server.Tokens.Devices
            .Where(device => _server.PanelConfigs.HasConfig(device.Id))
            .ToList();
        if (synced.Count == 0)
        {
            WpfUi.Message(this, "Edit layout",
                "No phone layout has synced yet.\n\nUpdate ol. deck on the phone, " +
                "connect it to this PC once so it can sync its panel, then try again.");
            return;
        }

        var editor = new LayoutEditorWindow(_server, synced) { Owner = this };
        editor.ShowDialog();
        RefreshDisplay();
    }

    private Border DiagnosticsCard()
    {
        var copy = WpfUi.Button("Copy diagnostics");
        copy.Margin = new Thickness(0, 16, 0, 0);
        copy.Click += (_, _) => CopyDiagnostics();
        return SpacedCard(Stack(
            WpfUi.Label("Diagnostics"),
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
        var report = new AgentDiagnostics(
            AgentServer.Version,
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            AgentServer.Port,
            Math.Max(0, (long)(DateTimeOffset.UtcNow - _server.StartedAt).TotalSeconds),
            _server.Tokens.Devices.Count,
            _server.CustomApps.Apps.Count,
            AutoStart.IsEnabled(),
            _networkCategory,
            _server.Log.RecentLines()).Format();
        Copy(report, _diagnosticsFeedback, "Diagnostics copied.");
    }

    private Border StartupCard()
    {
        var words = Small(
            "Starts hidden in the system tray when you sign in to Windows. " +
            "Your account only; no admin rights, and off until you turn it on.");
        words.Margin = new Thickness(0, 8, 0, 0);
        return SpacedCard(Stack(WpfUi.Label("Startup"), _autoStart, words));
    }

    private Border WindowButtons()
    {
        var hide = WpfUi.Button("Hide to tray");
        hide.Click += (_, _) => Hide();
        var quit = WpfUi.Button("Quit agent");
        quit.Click += (_, _) => Quit();
        return new Border
        {
            Background = WpfUi.BackgroundBrush,
            BorderBrush = WpfUi.BorderBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = Pair(hide, quit),
            Padding = new Thickness(24, 14, 24, 18),
        };
    }

    /// <summary>The two lines of one device row, kept so the one-second
    /// refresh can update them in place.</summary>
    private sealed record DeviceRow(TextBlock Name, TextBlock Status);
}
