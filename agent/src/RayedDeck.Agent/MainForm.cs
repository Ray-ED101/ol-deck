using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The agent window, in the phone panel's visual language: absolute black,
/// ink-tinted cards, white text, blue accent. Code-only WinForms, because
/// that cross-compiles cleanly from Linux (WPF markup compilation does not)
/// and needs no designer files. It shows the address and pairing code, the
/// paired devices (which can be removed here), and the auto-start toggle.
/// Closing the window only hides it to the system tray — the server keeps
/// serving the phone — and Quit, here or in the tray menu, is what stops
/// the agent.
/// </summary>
internal sealed class MainForm : Form
{
    private static readonly Color Ink = Color.FromArgb(0x15, 0x15, 0x1B);
    private static readonly Color CardBorder = Color.FromArgb(0x26, 0x26, 0x2E);
    private static readonly Color Muted = Color.FromArgb(0x9A, 0x9A, 0xA3);
    private static readonly Color Blue = Color.FromArgb(0x29, 0x97, 0xFF);

    private readonly AgentServer _server;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private readonly Label _ipAddress;
    private readonly Label _adapter;
    private readonly Label _otherAddresses;
    private readonly Label _code;
    private readonly Label _codeDetail;
    private readonly Label _paired;
    private readonly TableLayoutPanel _devices;
    private readonly CheckBox _autoStart;
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _trayAutoStart =
        new("Start with Windows") { CheckOnClick = true };
    private readonly Dictionary<Guid, DeviceRow> _deviceRows = [];
    private string _deviceOrder = string.Empty;
    private bool _hideFirstShow;
    private bool _quitting;
    private int _ticks;

    public MainForm(AgentServer server, bool startInTray = false)
    {
        _server = server;
        _hideFirstShow = startInTray;
        Text = "ol-DeckAgent";
        BackColor = Color.Black;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 800);
        MinimumSize = new Size(400, 560);
        StartPosition = FormStartPosition.CenterScreen;
        TryUseAppIcon();

        _ipAddress = Value("—", 17f, bold: true);
        _adapter = Small(string.Empty);
        _otherAddresses = Small(string.Empty);
        _code = new Label
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 32f, FontStyle.Bold),
            ForeColor = Color.White,
            Margin = new Padding(0, 2, 0, 2),
        };
        _codeDetail = Small(string.Empty);
        _paired = Value(string.Empty, 11.5f);
        _devices = Stack();
        _autoStart = new CheckBox
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 11.5f),
            ForeColor = Color.White,
            Margin = new Padding(0, 2, 0, 4),
            Text = "Start with Windows",
            UseVisualStyleBackColor = false,
        };
        // Click, not CheckedChanged: refreshing the toggle from the
        // registry must never write to the registry.
        _autoStart.Click += (_, _) => SetAutoStart(_autoStart.Checked);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.Black,
            ColumnCount = 1,
            Padding = new Padding(20, 16, 20, 16),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(root);

        AddRow(root, Header());
        AddRow(root, MachineCard());
        AddRow(root, PairingCard());
        AddRow(root, DevicesCard());
        AddRow(root, StartupCard());
        AddRow(root, Small(
            "On the phone, join the same home Wi-Fi and enter the IP address, " +
            "port and pairing code above. If Windows Firewall asks, allow " +
            "Private networks only. Never port-forward this agent to the internet. " +
            "Closing this window hides it to the system tray and the agent " +
            "keeps running; Quit stops it.",
            margin: new Padding(2, 2, 2, 12)));
        AddRow(root, WindowButtons());

        _tray = CreateTray();
        RefreshAutoStart();

        // Failure rotation, a lockout and single use change the pairing
        // state from a server thread; the event (marshalled here) plus the
        // one-second timer keep the window showing the state that is
        // actually in force, countdowns included.
        _server.Pairing.CodeChanged += OnCodeChanged;
        _timer.Tick += (_, _) =>
        {
            if (Visible)
            {
                RefreshDisplay();
            }
        };
        RefreshAddresses();
        RefreshDisplay();
        _timer.Start();
    }

    /// <summary>Brings the window back from the tray. Called by the tray
    /// icon and, on a background thread, when a second launch asks for it.</summary>
    public void ShowWindow()
    {
        if (IsDisposed)
        {
            return;
        }

        if (!IsHandleCreated)
        {
            // Still starting up: the first show is simply no longer hidden.
            _hideFirstShow = false;
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(ShowWindow);
            return;
        }

        _hideFirstShow = false;
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
        BringToFront();
        RefreshAutoStart();
        RefreshDisplay();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (_hideFirstShow && value)
        {
            // Auto-start: Application.Run shows the main form, so the first
            // show is swallowed instead. The handle still has to exist, or
            // the tray icon and a second launch would have nothing to talk to.
            _hideFirstShow = false;
            if (!IsHandleCreated)
            {
                CreateHandle();
            }

            return;
        }

        base.SetVisibleCore(value);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // The X button (and Alt+F4) hide to the tray; the phone keeps its
        // agent. Quit sets _quitting first, and Windows shutting down or
        // Task Manager closing the app are never argued with.
        if (!_quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.R))
        {
            NewCode();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
            _server.Pairing.CodeChanged -= OnCodeChanged;
        }

        base.Dispose(disposing);
    }

    private void OnCodeChanged(PairingCodeInfo _)
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(RefreshDisplay);
        }
    }

    private void NewCode()
    {
        _server.Pairing.Regenerate();
        RefreshDisplay();
    }

    private void Quit()
    {
        _quitting = true;
        _tray.Visible = false;
        Close();
    }

    private NotifyIcon CreateTray()
    {
        var open = new ToolStripMenuItem("Open ol-DeckAgent");
        open.Click += (_, _) => ShowWindow();
        var newCode = new ToolStripMenuItem("New code");
        newCode.Click += (_, _) =>
        {
            // A new code nobody can see helps nobody: show the window too.
            NewCode();
            ShowWindow();
        };
        _trayAutoStart.Click += (_, _) => SetAutoStart(_trayAutoStart.Checked);
        var quit = new ToolStripMenuItem("Quit");
        quit.Click += (_, _) => Quit();

        var menu = new ContextMenuStrip();
        menu.Items.AddRange(
            [open, newCode, new ToolStripSeparator(), _trayAutoStart, new ToolStripSeparator(), quit]);
        menu.Opening += (_, _) => RefreshAutoStart();

        var tray = new NotifyIcon
        {
            ContextMenuStrip = menu,
            Icon = Icon,
            Text = "ol-DeckAgent",
            Visible = true,
        };
        tray.DoubleClick += (_, _) => ShowWindow();
        return tray;
    }

    private void RefreshAutoStart()
    {
        var enabled = AutoStart.IsEnabled();
        _autoStart.Checked = enabled;
        _trayAutoStart.Checked = enabled;
    }

    private void SetAutoStart(bool enabled)
    {
        try
        {
            AutoStart.SetEnabled(enabled);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException
                                       or UnauthorizedAccessException or InvalidOperationException
                                       or ArgumentException)
        {
            MessageBox.Show(
                $"Start with Windows could not be {(enabled ? "turned on" : "turned off")}.\n\n{ex.Message}",
                "ol-DeckAgent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            _code.ForeColor = Muted;
            _codeDetail.Text =
                $"Too many wrong codes. Pairing is locked for {Countdown(locked)}; " +
                "a new code appears when it runs out. New code here clears the lockout now.";
        }
        else if (pairing.IsExpired)
        {
            _code.Text = "Expired";
            _code.ForeColor = Muted;
            _codeDetail.Text = "This pairing code has expired. Generate a new one to pair a phone.";
        }
        else
        {
            var current = pairing.Current;
            _code.Text = current.Code;
            _code.ForeColor = Color.White;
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

    /// <summary>Keeps the device rows current without rebuilding them every
    /// second: controls are only recreated when the set or order of devices
    /// changes, so the list never flickers or moves under a click. Between
    /// rebuilds, only changed label text is touched.</summary>
    private void RefreshDevices(IReadOnlyList<PairedDeviceInfo> devices)
    {
        var order = string.Join(",", devices.Select(d => d.Id));
        if (order != _deviceOrder)
        {
            _deviceOrder = order;
            _devices.SuspendLayout();
            foreach (var old in _devices.Controls.Cast<Control>().ToList())
            {
                _devices.Controls.Remove(old);
                old.Dispose();
            }

            _devices.RowStyles.Clear();
            _deviceRows.Clear();
            foreach (var device in devices)
            {
                AddRow(_devices, DeviceRowControl(device));
            }

            _devices.ResumeLayout();
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var device in devices)
        {
            var row = _deviceRows[device.Id];
            var (status, connected) = DeviceStatus(device, now);
            SetText(row.Name, device.Name);
            SetText(row.Status, status);
            var color = connected ? Blue : Muted;
            if (row.Status.ForeColor != color)
            {
                row.Status.ForeColor = color;
            }
        }
    }

    private static void SetText(Label label, string text)
    {
        if (label.Text != text)
        {
            label.Text = text;
        }
    }

    /// <summary>One device's line under its name. The phone polls every
    /// second, so contact within 15 seconds is connected — generous enough
    /// for a slow poll or a brief Wi-Fi hiccup, short enough to mean it.</summary>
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

        var answer = MessageBox.Show(
            this,
            $"Remove {device.Name}?\n\nIts token stops working immediately, " +
            "so that phone can no longer reach this PC. To use it again, " +
            "pair it again with a new code.",
            "Remove paired device", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
        {
            return;
        }

        try
        {
            _server.Tokens.Remove(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Removed in memory, so the token is dead for this run; only
            // the file could not be updated, and the user should know.
            MessageBox.Show(
                this,
                "The device was removed for this run, but the paired-device " +
                $"file could not be saved, so it may come back after a restart.\n\n{ex.Message}",
                "ol-DeckAgent", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
        }
        else
        {
            _ipAddress.Text = "—";
            _adapter.Text = "No local network address found. Is this PC on Wi-Fi or Ethernet?";
        }

        _otherAddresses.Visible = selected.Others.Count > 0;
        _otherAddresses.Text = selected.Others.Count == 0
            ? string.Empty
            : "Other addresses\n" + string.Join("\n",
                selected.Others.Select(a => $"{a.Address}  ·  {a.AdapterName}"));
    }

    private Control Header()
    {
        var panel = Stack(margin: new Padding(0, 0, 0, 10));
        AddRow(panel, new Label
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            Font = new Font("Segoe UI", 24f, FontStyle.Bold),
            ForeColor = Color.White,
            Margin = new Padding(0),
            Text = "ol-DeckAgent",
        });
        AddRow(panel, Small($"Version {AgentServer.Version} · home network only"));
        return panel;
    }

    private Control MachineCard()
    {
        var card = Card();
        AddRow(card, Caption("PC NAME"));
        AddRow(card, Value(_server.HostName, 14f, bold: true, margin: new Padding(0, 0, 0, 12)));

        // IP address and port side by side but separately labelled, the way
        // the phone asks for them: two boxes, two values.
        var address = new TableLayoutPanel
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        address.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        address.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        address.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        address.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        address.Controls.Add(Caption("IP ADDRESS"), 0, 0);
        address.Controls.Add(Caption("PORT"), 1, 0);
        address.Controls.Add(_ipAddress, 0, 1);
        address.Controls.Add(Value(AgentServer.Port.ToString(), 17f, bold: true), 1, 1);
        AddRow(card, address);
        AddRow(card, _adapter);
        _otherAddresses.Margin = new Padding(0, 10, 0, 0);
        AddRow(card, _otherAddresses);
        return card;
    }

    private Control PairingCard()
    {
        var card = Card();
        AddRow(card, Caption("PAIRING CODE"));
        AddRow(card, _code);
        AddRow(card, _codeDetail);
        var button = new Button
        {
            BackColor = Blue,
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = Color.White,
            Height = 40,
            Margin = new Padding(0, 12, 0, 0),
            Text = "New code    (Ctrl+R)",
            UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderSize = 0;
        button.Click += (_, _) => NewCode();
        AddRow(card, button);
        return card;
    }

    private Control DevicesCard()
    {
        var card = Card();
        AddRow(card, Caption("PAIRED DEVICES"));
        AddRow(card, _paired);
        AddRow(card, _devices);
        return card;
    }

    private Control DeviceRowControl(PairedDeviceInfo device)
    {
        var name = Value(device.Name, 11.5f, bold: true);
        name.MaximumSize = new Size(252, 0);
        var status = Small(string.Empty);
        status.MaximumSize = new Size(252, 0);
        var texts = Stack();
        AddRow(texts, name);
        AddRow(texts, status);
        _deviceRows[device.Id] = new DeviceRow(name, status);

        var remove = new Button
        {
            Anchor = AnchorStyles.Right,
            BackColor = Ink,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 10f),
            ForeColor = Color.White,
            Height = 32,
            Margin = new Padding(10, 0, 0, 0),
            Text = "Remove",
            UseVisualStyleBackColor = false,
            Width = 84,
        };
        remove.FlatAppearance.BorderColor = CardBorder;
        var id = device.Id;
        remove.Click += (_, _) => ConfirmRemove(id);

        var row = new TableLayoutPanel
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 10, 0, 0),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        row.Controls.Add(texts, 0, 0);
        row.Controls.Add(remove, 1, 0);
        return row;
    }

    private Control StartupCard()
    {
        var card = Card();
        AddRow(card, Caption("STARTUP"));
        AddRow(card, _autoStart);
        AddRow(card, Small(
            "Starts hidden in the system tray when you sign in to Windows. " +
            "Your account only; no admin rights, and off until you turn it on."));
        return card;
    }

    private Control WindowButtons()
    {
        var panel = new TableLayoutPanel
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var hide = DarkButton("Hide to tray", new Padding(0, 0, 5, 0));
        hide.Click += (_, _) => Hide();
        var quit = DarkButton("Quit agent", new Padding(5, 0, 0, 0));
        quit.Click += (_, _) => Quit();
        panel.Controls.Add(hide, 0, 0);
        panel.Controls.Add(quit, 1, 0);
        return panel;
    }

    private static Button DarkButton(string text, Padding margin)
    {
        var button = new Button
        {
            BackColor = Ink,
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 11f),
            ForeColor = Color.White,
            Height = 38,
            Margin = margin,
            Text = text,
            UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderColor = CardBorder;
        return button;
    }

    /// <summary>The two labels of one device row, kept so the one-second
    /// refresh can update them in place.</summary>
    private sealed record DeviceRow(Label Name, Label Status);

    private void TryUseAppIcon()
    {
        try
        {
            // The icon generated at build time and embedded in the exe; the
            // tray icon uses the same one, so a null here must not replace
            // the default with nothing.
            if (Icon.ExtractAssociatedIcon(Application.ExecutablePath) is { } icon)
            {
                Icon = icon;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            // The default window icon is fine; never fail to open over this.
        }
    }

    private static TableLayoutPanel Stack(Padding? margin = null)
    {
        var panel = new TableLayoutPanel
        {
            AutoSize = true,
            BackColor = Color.Transparent,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Margin = margin ?? new Padding(0),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return panel;
    }

    private static CardPanel Card()
    {
        var card = new CardPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10),
            Padding = new Padding(18, 12, 18, 14),
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return card;
    }

    private static void AddRow(TableLayoutPanel panel, Control control)
    {
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.Controls.Add(control, 0, panel.RowStyles.Count - 1);
    }

    private static Label Caption(string text) => new()
    {
        AutoSize = true,
        BackColor = Color.Transparent,
        Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
        ForeColor = Muted,
        Margin = new Padding(0, 0, 0, 3),
        Text = text,
    };

    private static Label Value(string text, float size, bool bold = false, Padding? margin = null) => new()
    {
        AutoSize = true,
        BackColor = Color.Transparent,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = Color.White,
        Margin = margin ?? new Padding(0),
        MaximumSize = new Size(364, 0),
        Text = text,
    };

    private static Label Small(string text, Padding? margin = null) => new()
    {
        AutoSize = true,
        BackColor = Color.Transparent,
        Font = new Font("Segoe UI", 10f),
        ForeColor = Muted,
        Margin = margin ?? new Padding(0),
        MaximumSize = new Size(364, 0),
        Text = text,
    };

    /// <summary>An ink-tinted rounded card on the black window.</summary>
    private sealed class CardPanel : TableLayoutPanel
    {
        public CardPanel()
        {
            BackColor = Color.Black;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
            using var path = Rounded(bounds, 14);
            using var fill = new SolidBrush(Ink);
            using var border = new Pen(CardBorder);
            e.Graphics.FillPath(fill, path);
            e.Graphics.DrawPath(border, path);
            base.OnPaint(e);
        }

        private static GraphicsPath Rounded(Rectangle bounds, int radius)
        {
            var diameter = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
