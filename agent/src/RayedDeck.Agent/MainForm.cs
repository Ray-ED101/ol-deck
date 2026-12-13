using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RayedDeck.Agent;

/// <summary>
/// The agent window, in the phone panel's visual language: absolute black,
/// ink-tinted cards, white text, blue accent. Code-only WinForms, because
/// that cross-compiles cleanly from Linux (WPF markup compilation does not)
/// and needs no designer files. It only displays the server and asks it for
/// a new pairing code; closing the window stops the agent (see Program).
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
    private readonly Label _phone;
    private int _ticks;

    public MainForm(AgentServer server)
    {
        _server = server;
        Text = "ol-DeckAgent";
        BackColor = Color.Black;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(440, 744);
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
        _phone = Small(string.Empty);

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
        AddRow(root, StatusCard());
        AddRow(root, Small(
            "On the phone, join the same home Wi-Fi and enter the IP address, " +
            "port and pairing code above. If Windows Firewall asks, allow " +
            "Private networks only. Never port-forward this agent to the internet.",
            margin: new Padding(2, 2, 2, 12)));
        AddRow(root, StopButton());

        // Failure rotation and single use change the code from a server
        // thread; the event (marshalled here) plus the one-second timer keep
        // the window showing the code that is actually in force.
        _server.Pairing.CodeChanged += OnCodeChanged;
        _timer.Tick += (_, _) => RefreshDisplay();
        RefreshAddresses();
        RefreshDisplay();
        _timer.Start();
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
            _server.Pairing.CodeChanged -= OnCodeChanged;
        }

        base.Dispose(disposing);
    }

    private void OnCodeChanged(RayedDeck.Core.PairingCodeInfo _)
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

    private void RefreshDisplay()
    {
        if (++_ticks % 10 == 0)
        {
            RefreshAddresses(); // Adapters come and go; the router rarely does.
        }

        var pairing = _server.Pairing;
        if (pairing.IsExpired)
        {
            _code.Text = "Expired";
            _code.ForeColor = Muted;
            _codeDetail.Text = "This pairing code has expired. Generate a new one to pair a phone.";
        }
        else
        {
            var current = pairing.Current;
            var remaining = current.ExpiresAt - DateTimeOffset.UtcNow;
            _code.Text = current.Code;
            _code.ForeColor = Color.White;
            _codeDetail.Text =
                $"Expires in {(int)remaining.TotalMinutes}:{remaining.Seconds:00} · single use";
        }

        var count = _server.Tokens.Count;
        _paired.Text = count switch
        {
            0 => "No paired devices yet",
            1 => "1 paired device",
            _ => $"{count} paired devices",
        };
        var sinceContact = _server.LastContact is { } contact
            ? DateTimeOffset.UtcNow - contact
            : (TimeSpan?)null;
        _phone.Text = sinceContact is { } ago
            ? PhoneStatus(ago)
            : "No phone contact yet this session";
        _phone.ForeColor = sinceContact is { TotalSeconds: < 10 } ? Blue : Muted;
    }

    private static string PhoneStatus(TimeSpan ago) => ago switch
    {
        { TotalSeconds: < 10 } => "● Phone connected",
        { TotalSeconds: < 60 } => $"Phone last seen {(int)ago.TotalSeconds} seconds ago",
        { TotalMinutes: < 60 } => $"Phone last seen {(int)ago.TotalMinutes} min ago",
        _ => $"Phone last seen {(int)ago.TotalHours} h ago",
    };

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

    private Control StatusCard()
    {
        var card = Card();
        AddRow(card, Caption("STATUS"));
        AddRow(card, _paired);
        AddRow(card, _phone);
        return card;
    }

    private Button StopButton()
    {
        var button = new Button
        {
            BackColor = Ink,
            Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 11f),
            ForeColor = Color.White,
            Height = 38,
            Margin = new Padding(0),
            Text = "Stop agent",
            UseVisualStyleBackColor = false,
        };
        button.FlatAppearance.BorderColor = CardBorder;
        button.Click += (_, _) => Close();
        return button;
    }

    private void TryUseAppIcon()
    {
        try
        {
            // The icon generated at build time and embedded in the exe.
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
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
