using System.Runtime.InteropServices;

namespace RayedDeck.Agent;

// The tray, the agent's only one; MainWindow.CreateTray says what is
// in its menu. IsChecked and IsEnabled are asked as the menu opens,
// after menuOpening, so a tick is always what the registry says now
// and nothing has to keep a menu item in step. An optional
// sessionEnding action is called on WM_QUERYENDSESSION/WM_ENDSESSION
// heard by the tray's hidden window, which is how a tray start that
// never showed a window still hears Windows signing out. Actions run
// on the thread that made the icon (the UI thread) and after the menu
// is gone. Visible hides and shows the icon; Dispose removes it for
// good. No balloon: the agent never showed one.

/// <summary>One line of the tray menu: its words, what choosing it
/// does, and — asked as the menu opens, never remembered — whether it
/// is ticked and whether it may be chosen at all.</summary>
internal sealed record TrayMenuItem(
    string Text,
    Action? Click = null,
    Func<bool>? IsChecked = null,
    Func<bool>? IsEnabled = null)
{
    /// <summary>The line between groups. A line with nothing to do is
    /// the separator, so there is no second kind of item to keep.</summary>
    public static TrayMenuItem Separator { get; } = new(string.Empty);
}

/// <summary>
/// The system tray icon, by hand through <c>Shell_NotifyIcon</c>,
/// because WinUI has none of its own and the agent lives there: a tray
/// start shows no window at all, and closing the window only hides it.
/// A hidden popup window on the UI thread receives the callback
/// message and the WinUI dispatcher pumps it, so the menu and its
/// actions are UI-thread work like every other window's. The menu is
/// Windows' own popup menu, in Windows' own colours — the WinForms
/// menu could be dressed dark, a native one follows the system, and
/// that is the honest trade for no WinForms.
///
/// Explorer restarting takes every tray icon with it and then says so
/// with <c>TaskbarCreated</c>; the icon puts itself back, the way the
/// WinForms one did, because an agent whose only door vanished with
/// Explorer is a process in Task Manager and nothing else.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8001; // WM_APP + 1
    private const uint NimAdd = 0, NimDelete = 2;
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4;
    private const uint WmQueryEndSession = 0x0011, WmEndSession = 0x0016;
    private const int WmLButtonDoubleClick = 0x0203, WmRButtonUp = 0x0205;
    private const int WmContextMenu = 0x007B;
    private const uint MenuSeparator = 0x0800, MenuChecked = 0x0008;
    private const uint MenuGrayed = 0x0001, MenuDisabled = 0x0002;

    private readonly string _tooltip;
    private readonly Action _show;
    private readonly IReadOnlyList<TrayMenuItem> _menu;
    private readonly Action? _menuOpening;
    private readonly Action? _sessionEnding;
    private readonly WndProc _wndProc; // kept alive for the window's life
    private readonly uint _taskbarCreated;
    private IntPtr _window;
    private bool _visible;

    public TrayIcon(
        string tooltip, Action show, IReadOnlyList<TrayMenuItem> menu,
        Action? menuOpening = null, Action? sessionEnding = null)
    {
        _tooltip = tooltip;
        _show = show;
        _menu = menu;
        _menuOpening = menuOpening;
        _sessionEnding = sessionEnding;
        _wndProc = HandleMessage;
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        var instance = GetModuleHandle(null);
        var windowClass = new WindowClass
        {
            Size = (uint)Marshal.SizeOf<WindowClass>(),
            WndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            Instance = instance,
            // Per process, so a second agent in another session and a
            // restarted one here never argue over a class name.
            ClassName = $"olDeckAgentTrayWindow{Environment.ProcessId}",
        };
        _ = RegisterClassEx(ref windowClass);
        // WS_POPUP with WS_EX_TOOLWINDOW, and never WS_VISIBLE: no
        // taskbar button, no Alt+Tab entry, still a real top-level
        // window Windows broadcasts to (a message-only one would hear
        // neither TaskbarCreated nor the session ending).
        _window = CreateWindowEx(0x00000080, windowClass.ClassName, "ol-DeckAgent",
            0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            throw new InvalidOperationException("Tray window could not be created.");
        }

        Visible = true;
    }


    /// <summary>Whether the icon is in the tray. Quit hides it first,
    /// so the door is gone before the windows start closing; showing it
    /// again is the same add Explorer's restart needs.</summary>
    public bool Visible
    {
        get => _visible;
        set
        {
            if (_window == IntPtr.Zero || _visible == value)
            {
                return;
            }

            _visible = value;
            if (value)
            {
                Add();
            }
            else
            {
                var data = Data();
                _ = ShellNotifyIcon(NimDelete, ref data);
            }
        }
    }

    public void Dispose()
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        Visible = false;
        _ = DestroyWindow(_window);
        _window = IntPtr.Zero;
    }

    private void Add()
    {
        var data = Data();
        data.Flags = NifMessage | NifIcon | NifTip;
        data.CallbackMessage = CallbackMessage;
        // The build's own icon, or Windows' stock one: a tray icon in
        // the wrong picture is still the agent's door.
        data.Icon = DeckUi.AppIcon() is var icon && icon != IntPtr.Zero
            ? icon
            : LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
        data.Tip = _tooltip.Length <= 127 ? _tooltip : _tooltip[..127];
        _ = ShellNotifyIcon(NimAdd, ref data);
    }

    private NotifyIconData Data() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _window,
        Id = 1,
        Tip = string.Empty,
        Info = string.Empty,
        InfoTitle = string.Empty,
    };

    private IntPtr HandleMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer came back without the icons it took with it.
            if (_visible)
            {
                Add();
            }

            return IntPtr.Zero;
        }

        if (message is WmQueryEndSession or WmEndSession)
        {
            // Windows signing out or shutting down is never argued
            // with: say so to whoever owns quitting, and answer yes.
            _sessionEnding?.Invoke();
            return new IntPtr(1);
        }

        if (message == CallbackMessage)
        {
            if ((int)lParam == WmLButtonDoubleClick)
            {
                _show();
            }
            else if ((int)lParam is WmRButtonUp or WmContextMenu)
            {
                ShowMenu();
            }

            return IntPtr.Zero;
        }

        return DefWindowProc(window, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        // Whatever the menu is about to claim is read now, not kept in
        // step since the last time anybody looked.
        _menuOpening?.Invoke();
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        for (var i = 0; i < _menu.Count; i++)
        {
            var item = _menu[i];
            if (item.Click is null)
            {
                _ = AppendMenu(menu, MenuSeparator, IntPtr.Zero, string.Empty);
                continue;
            }

            var flags = 0u;
            if (item.IsChecked?.Invoke() == true)
            {
                flags |= MenuChecked;
            }

            if (item.IsEnabled?.Invoke() == false)
            {
                flags |= MenuGrayed | MenuDisabled;
            }

            // One-based, because TrackPopupMenu answers zero for a menu
            // dismissed without a choice.
            _ = AppendMenu(menu, flags, new IntPtr(i + 1), item.Text);
        }

        _ = GetCursorPos(out var point);
        // Required for the menu to dismiss when the user clicks away,
        // and the empty message after it is Microsoft's own note on
        // the same quirk.
        _ = SetForegroundWindow(_window);
        var chosen = TrackPopupMenu(
            menu, 0x0102, point.X, point.Y, 0, _window, IntPtr.Zero);
        _ = DestroyMenu(menu);
        _ = PostMessage(_window, 0, IntPtr.Zero, IntPtr.Zero); // WM_NULL
        if (chosen >= 1 && chosen <= _menu.Count)
        {
            // After the menu is gone, so Quit disposing this tray from
            // inside its own item is ordinary work, not a needless way
            // to fail at the first step of quitting.
            _menu[chosen - 1].Click?.Invoke();
        }
    }

    private delegate IntPtr WndProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public IntPtr WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        [MarshalAs(UnmanagedType.LPWStr)] public string? MenuName;
        [MarshalAs(UnmanagedType.LPWStr)] public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid GuidItem;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClass windowClass);

    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string className, string name,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
        IntPtr instance, IntPtr param);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, IntPtr id, string text);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, uint flags, int x, int y,
        int reserved, IntPtr window, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
