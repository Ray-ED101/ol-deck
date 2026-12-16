using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using RayedDeck.Core;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace RayedDeck.Agent;

// The shared surface, for every window worker. Signatures keep the
// WPF WpfUi names and parameters wherever WinUI allows it; the five
// dialogs are the one forced change, because a ContentDialog cannot
// block the thread the way ShowDialog did:
//
//   Task MessageAsync(Window? owner, string title, string message)
//   Task<bool> ConfirmAsync(Window? owner, string title, string message,
//       string confirm = "OK", bool danger = false)
//   Task<int> ChoiceAsync(Window? owner, string title, string message,
//       params string[] choices)            // index, or -1
//   Task<string?> PromptTextAsync(Window? owner, string title,
//       string explanation, string initial, int maxLength = 0)
//   Task<Color?> PickColourAsync(Window? owner, Color initial)
//   void MessageBox(string title, string message)  // native, no window
//
// A null owner, or an owner that has never been shown and so has no
// XamlRoot (the agent sitting in the tray), never crashes a dialog:
// Message and Confirm fall back to the native message box, Choice
// answers -1 and PromptText/PickColour answer null, which every
// caller already reads as "cancelled". Dialogs queue behind one
// another, because WinUI allows one ContentDialog at a time and
// throws rather than waiting.
//
// Also here: Apply(Window), FitToWorkArea(Window, width, height,
// minWidth, minHeight) in device-independent units, Handle(Window),
// Root(Window), DpiScale(Window), WorkArea(Window) in
// device-independent units, OpenWindows() (WinUI has no
// Application.Windows; Apply registers each window and Closed
// forgets it, which is what Quit closes), Text/Label/Button/TextBox/
// Combo/Check/Card/Scroll, BrushFor/ColourFromHex/HexFor,
// ImageFromBytes(byte[]?), CtrlDown()/ShiftDown(), Family, and the
// *Brush palette under its WPF names.

/// <summary>
/// The agent's whole visual language in one place, so the main window,
/// the layout editor and every dialog cannot drift apart: Fluent
/// controls in the dark theme App.xaml asks for, on solid surfaces
/// designed as solid: the PC this ships to is Windows 10, where there
/// is no Mica, and an acrylic guess under floating rounded boxes is
/// exactly the look the real-PC screenshot rejected. Windows are
/// edge-to-edge panels separated by lightness alone, like Windows
/// Settings; cards live inside a page, never as the window itself.
///
/// The windows are C# on purpose, one minimal App.xaml aside: the
/// editor is built from the panel it is editing, and a second markup
/// description of it would be a second thing to keep true. Stock
/// controls keep their stock Fluent templates — hover, pressed,
/// disabled and focus are Windows' own, not a hand-drawn copy that
/// ages — and this class only sets the measurements and colours the
/// agent's layouts rely on: body text from 14, secondary text a light
/// grey with real contrast on every surface, words that wrap instead
/// of running off an edge, controls that stretch to the column they
/// were given (Fluent's default is to hug the left edge, which would
/// quietly break every stacked form here), and nothing given a fixed
/// height its words could outgrow.
///
/// Measurements are device-independent units throughout, the way the
/// WPF windows measured. AppWindow alone speaks physical pixels, so
/// <see cref="FitToWorkArea"/> is the one place that converts.
/// </summary>
internal static partial class DeckUi
{
    public static readonly SolidColorBrush BackgroundBrush = Solid(0x1B, 0x1B, 0x1B);

    /// <summary>No paint, for a control whose panel is the ground.
    /// Window roots and panels always paint a solid surface below.</summary>
    public static readonly SolidColorBrush TransparentBrush = new(Colors.Transparent);
    public static readonly SolidColorBrush InkBrush = Solid(0x24, 0x24, 0x24);
    public static readonly SolidColorBrush RaisedBrush = Solid(0x2D, 0x2D, 0x2D);
    public static readonly SolidColorBrush HoverBrush = Solid(0x38, 0x38, 0x38);
    /// <summary>A hairline of translucent white, not a fixed grey:
    /// it reads as the same edge on every charcoal step and on the
    /// black panel, where a solid border was a different colour on
    /// each. Elevation itself is the lighter surface, never a
    /// shadow or a gradient.</summary>
    public static readonly SolidColorBrush BorderBrush =
        new(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
    /// <summary>Off-white, not pure: pure white glares on charcoal.
    /// Muted and faint step down from it, faint still light enough
    /// for the 12-unit labels it carries.</summary>
    public static readonly SolidColorBrush TextBrush = Solid(0xF2, 0xF2, 0xF5);
    public static readonly SolidColorBrush MutedBrush = Solid(0xC4, 0xC4, 0xCF);
    public static readonly SolidColorBrush FaintBrush = Solid(0xA6, 0xA6, 0xB3);
    public static readonly SolidColorBrush BlueBrush = Solid(0x29, 0x97, 0xFF);
    public static readonly SolidColorBrush BlueTintBrush = Solid(0x1B, 0x30, 0x47);
    public static readonly SolidColorBrush AmberBrush = Solid(0xFF, 0xB3, 0x40);
    public static readonly SolidColorBrush RedBrush = Solid(0xFF, 0x6B, 0x63);
    public static readonly SolidColorBrush GreenBrush = Solid(0x30, 0xD1, 0x58);

    /// <summary>The edge-to-edge window surfaces, solid on every
    /// Windows: navigation a step darker than the page, command and
    /// status bars between, the canvas the darkest room so the phone
    /// is the hero. Lightness alone separates them; no lines.</summary>
    public static readonly SolidColorBrush NavBrush = Solid(0x19, 0x19, 0x19);
    public static readonly SolidColorBrush BarBrush = Solid(0x20, 0x20, 0x20);
    public static readonly SolidColorBrush PanelBrush = Solid(0x23, 0x23, 0x23);
    public static readonly SolidColorBrush CanvasBrush = Solid(0x16, 0x16, 0x16);
    public static readonly SolidColorBrush DividerBrush = Solid(0x33, 0x33, 0x33);

    /// <summary>Segoe UI Variable where Windows has it (11 and later),
    /// Segoe UI everywhere else. A fallback list rather than a probe of
    /// the installed families: XAML walks it itself, per glyph.</summary>
    public static FontFamily Family { get; } = new("Segoe UI Variable Text, Segoe UI");

    /// <summary>The corners, Core's one scale
    /// (<see cref="EditorDesign"/>): rounded rectangles in the 8-12
    /// range. The 999-unit "pill" this wore came out of WinUI as an
    /// ellipse on the real PC — the page selector, tabs and chips
    /// curved across their whole width — so no radius here is ever
    /// larger than the shape it rounds, and a choice nested in a
    /// padded track takes the track's radius less its padding.</summary>
    public static CornerRadius ControlRadius => new(EditorDesign.ControlRadius);

    public static CornerRadius ChipRadius => new(EditorDesign.ChipRadius);

    public static CornerRadius SegmentedRadius => new(EditorDesign.SegmentedRadius);

    public static CornerRadius SegmentedItemRadius =>
        new(EditorDesign.SegmentedItemRadius);

    public static CornerRadius CardRadius => new(EditorDesign.PanelRadius);

    /// <summary>Words set only where they changed: a timer rewriting
    /// the same text every second is layout work for a picture that
    /// did not move.</summary>
    public static void SetText(TextBlock block, string text)
    {
        if (block.Text != text)
        {
            block.Text = text;
        }
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b) =>
        new(Color.FromArgb(0xFF, r, g, b));

    /// <summary>One brush for a colour chosen at run time. WinUI brushes
    /// are not frozen the way WPF's were, so this is a fresh one each
    /// time and nobody may repaint a shared brush above.</summary>
    public static SolidColorBrush BrushFor(Color c) => new(c);

    /// <summary>A #RRGGBB colour, or the fallback when the words are not
    /// one. The leading # may be left off; nothing else is forgiven, so
    /// a half-typed hex is never applied as a different colour.</summary>
    public static Color ColourFromHex(string hex, Color fallback) =>
        TryParseHex(hex, out var colour) ? colour : fallback;

    public static string HexFor(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static bool TryParseHex(string? hex, out Color colour)
    {
        colour = Colors.Black;
        var words = hex?.Trim() ?? string.Empty;
        if (words.StartsWith('#'))
        {
            words = words[1..];
        }

        if (words.Length != 6
            || !byte.TryParse(words[..2], NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var r)
            || !byte.TryParse(words[2..4], NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var g)
            || !byte.TryParse(words[4..], NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        colour = Color.FromArgb(0xFF, r, g, b);
        return true;
    }

    // ---- Windows ------------------------------------------------------

    private static readonly List<Window> _windows = [];

    /// <summary>Every window <see cref="Apply"/> has dressed and that has
    /// not closed, oldest first. WinUI keeps no such list of its own,
    /// and Quit needs one: an editor left open was a way for the old
    /// quit to hang. A copy, so closing windows while walking it is
    /// safe. UI thread only, like the windows in it.</summary>
    public static IReadOnlyList<Window> OpenWindows() => [.. _windows];

    /// <summary>
    /// Dresses a window: a dark title bar where Windows knows the
    /// attribute, and the app icon the build embedded in the
    /// executable. The dark theme and the Fluent resources are
    /// App.xaml's, and the font and colours travel on the controls
    /// this class makes, so a window that only calls this and builds
    /// its content from here cannot drift. Content that wants the
    /// backdrop seen must not paint its root opaque; a canvas or a
    /// docked bar still paints its own surface.
    /// </summary>
    public static void Apply(Window window)
    {
        if (!_windows.Contains(window))
        {
            _windows.Add(window);
            window.Closed += (_, _) => _windows.Remove(window);
        }

        // No system backdrop, on purpose: Windows 10 has no Mica,
        // and solid panels designed as solid look the same on the
        // PC this was judged on and on Windows 11.
        if (window.Content is FrameworkElement content)
        {
            content.RequestedTheme = ElementTheme.Dark;
        }

        try
        {
            var handle = Handle(window);
            if (handle != IntPtr.Zero)
            {
                var dark = 1;
                // DWMWA_USE_IMMERSIVE_DARK_MODE, and its pre-release number.
                _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
                _ = DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }

            if (AppIcon() != IntPtr.Zero)
            {
                window.AppWindow.SetIcon(Win32Interop.GetIconIdFromIcon(AppIcon()));
            }
        }
        catch (Exception ex) when (ex is COMException or DllNotFoundException
                                       or EntryPointNotFoundException)
        {
            // Cosmetic only: an older build simply keeps its own.
        }
    }

    /// <summary>
    /// Makes a window modal's owner: its content stops taking the
    /// pointer and the window itself is disabled
    /// (<c>EnableWindow</c>), so the keyboard, Alt+F4 and the X cannot
    /// reach it under the dialog either — hit-testing alone left all
    /// three open, which is not modal. The answer restores exactly
    /// what was there, once however many times it is called, and is
    /// called before the owner is activated again. Programmatic close
    /// still works on a disabled window, so Quit and <c>--quit</c>
    /// (which close newest first, each close restoring its owner) are
    /// not argued with. Runtime-unproven until a real-PC pass, like
    /// the rest of this window code.
    /// </summary>
    internal static Action BlockForModal(Window owner)
    {
        var content = owner.Content;
        var tookPointer = content?.IsHitTestVisible ?? true;
        if (content is not null)
        {
            content.IsHitTestVisible = false;
        }

        var handle = Handle(owner);
        // EnableWindow answers whether the window was already
        // disabled; a window somebody else disabled stays theirs.
        var disabledHere = handle != IntPtr.Zero && !EnableWindow(handle, false);
        var restored = false;
        return () =>
        {
            if (restored)
            {
                return;
            }

            restored = true;
            if (disabledHere)
            {
                _ = EnableWindow(handle, true);
            }

            if (content is not null)
            {
                content.IsHitTestVisible = tookPointer;
            }
        };
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnableWindow(
        IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool enable);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(
        IntPtr window, uint attribute, ref int value, uint size);

    /// <summary>The window's HWND, for the pickers and the few Win32
    /// calls WinUI has no answer for.</summary>
    public static IntPtr Handle(Window window) =>
        Win32Interop.GetWindowFromWindowId(window.AppWindow.Id);

    /// <summary>The window's XamlRoot, or null while it has never been
    /// shown — a tray start has a window and a tray icon long before it
    /// has a root a dialog could open in.</summary>
    public static XamlRoot? Root(Window window) => window.Content?.XamlRoot;

    /// <summary>Physical pixels per device-independent unit on the
    /// display the window is on. Asked of the HWND, not the XamlRoot,
    /// because a window is sized before it is ever shown.</summary>
    public static double DpiScale(Window window)
    {
        try
        {
            var dpi = GetDpiForWindow(Handle(window));
            return dpi == 0 ? 1 : dpi / 96.0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return 1;
        }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr window);

    /// <summary>The work area of the display the window is on, in
    /// device-independent units: what a window may open in without
    /// sitting under the taskbar.</summary>
    public static Rect WorkArea(Window window)
    {
        var work = DisplayWorkArea(window);
        var scale = DpiScale(window);
        return new Rect(work.X / scale, work.Y / scale,
            work.Width / scale, work.Height / scale);
    }

    private static Windows.Graphics.RectInt32 DisplayWorkArea(Window window) =>
        (DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary)
            ?? DisplayArea.Primary).WorkArea;

    /// <summary>
    /// Sizes a window to what was asked for, clamped to the work area
    /// so it can never open partly off the screen or under the taskbar,
    /// and centres it there. The minimums are clamped too: a minimum
    /// larger than a small display would be the cutoff all over again,
    /// so on such a display the content scrolls instead. Asked in
    /// device-independent units, the units the content is built in;
    /// AppWindow's physical pixels are converted here and nowhere
    /// else, so a 150% display gets the same window, larger, not a
    /// third of its layout cut off. The minimums are the presenter's,
    /// in the same physical pixels, and a window dragged to a display
    /// at another scale keeps the minimum it was given — Windows
    /// rescales the window itself, and the content scrolls in the
    /// sliver of cases that leaves.
    /// </summary>
    public static void FitToWorkArea(
        Window window, double width, double height, double minWidth, double minHeight)
    {
        var scale = DpiScale(window);
        var work = DisplayWorkArea(window);
        var (w, h, minW, minH) = WindowLayout.Fit(
            work.Width / scale, work.Height / scale, width, height, minWidth, minHeight);
        var physicalWidth = (int)Math.Round(w * scale);
        var physicalHeight = (int)Math.Round(h * scale);
        window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            work.X + Math.Max(0, (work.Width - physicalWidth) / 2),
            work.Y + Math.Max(0, (work.Height - physicalHeight) / 2),
            physicalWidth, physicalHeight));
        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(minW * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(minH * scale);
        }
    }

    // The icon generated at build time and embedded in the executable,
    // read once and held for the life of the process: every window and
    // the tray wear the same handle, and destroying it under any of
    // them would be a blank square. Zero when Windows will not give
    // it, and the default icon is fine.
    private static IntPtr _icon;
    private static bool _iconLooked;

    internal static IntPtr AppIcon()
    {
        if (!_iconLooked)
        {
            _iconLooked = true;
            try
            {
                if (Environment.ProcessPath is { } executable
                    && ExtractIconEx(executable, 0, out var large, out var small, 1) > 0)
                {
                    _icon = large != IntPtr.Zero ? large : small;
                    if (small != IntPtr.Zero && small != _icon)
                    {
                        _ = DestroyIcon(small);
                    }
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException
                                           or EntryPointNotFoundException)
            {
                // The default icon is fine; never fail to open over this.
            }
        }

        return _icon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW",
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconEx(
        string path, int index, out IntPtr large, out IntPtr small, uint icons);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr icon);

    // ---- The pieces windows are built from ---------------------------

    /// <summary>Words that wrap by default. Asked not to wrap, they
    /// trim with an ellipsis rather than running off their box; give
    /// such a line a tooltip when the whole of it matters.</summary>
    public static TextBlock Text(
        string text, double size = 14, bool bold = false, Brush? brush = null, bool wrap = true)
    {
        var block = new TextBlock
        {
            FontFamily = Family,
            FontSize = size,
            FontWeight = bold
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal,
            Foreground = brush ?? TextBrush,
            LineHeight = size * 1.35,
            Text = text,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Tabular(block);
        return block;
    }

    /// <summary>Tabular numerals where WinUI allows them, so a live
    /// figure, a coordinate or a size does not shake its line as its
    /// digits change.</summary>
    public static void Tabular(DependencyObject element) =>
        Typography.SetNumeralAlignment(element, FontNumeralAlignment.Tabular);

    /// <summary>A section label: small, bold, spaced by its capitals,
    /// and still 12 units of light grey rather than an unreadable
    /// caption grey.</summary>
    public static TextBlock Label(string text)
    {
        var label = Text(text.ToUpperInvariant(), 12, bold: true, brush: FaintBrush);
        label.Margin = new Thickness(0, 0, 0, 6);
        label.CharacterSpacing = 80;
        return label;
    }

    /// <summary>A real Fluent button, stretched to its column. The one
    /// action a card or dialog is for is the panel's blue; a
    /// destructive one carries its red in its words and border, not as
    /// a red slab. The colours are set as the button's own lightweight
    /// styling resources as well as its face, because the Fluent
    /// template paints hover and pressed from those resources — a face
    /// painted alone would flash stock grey under the pointer.</summary>
    public static Button Button(string text, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Background = RaisedBrush,
            BorderBrush = TransparentBrush,
            BorderThickness = new Thickness(1),
            Content = text,
            CornerRadius = ControlRadius,
            FontFamily = Family,
            FontSize = 14,
            Foreground = TextBrush,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 38,
            Padding = new Thickness(14, 7, 14, 7),
        };
        // Layered charcoal, not outlines: a quiet button is a surface
        // a step above its panel, a step more under the pointer, and
        // no rim at all. Said in the template's own resources too, or
        // hover would flash stock grey with a stock border.
        button.Resources["ButtonBackgroundPointerOver"] = HoverBrush;
        button.Resources["ButtonBackgroundPressed"] = InkBrush;
        button.Resources["ButtonBorderBrushPointerOver"] = TransparentBrush;
        button.Resources["ButtonBorderBrushPressed"] = TransparentBrush;
        button.Resources["ButtonForegroundPointerOver"] = TextBrush;
        button.Resources["ButtonForegroundPressed"] = TextBrush;
        AutomationProperties.SetName(button, text);
        if (primary)
        {
            PaintPrimary(button, BlueBrush.Color);
        }
        else if (danger)
        {
            button.Foreground = RedBrush;
            button.Resources["ButtonForegroundPointerOver"] = RedBrush;
            button.Resources["ButtonForegroundPressed"] = RedBrush;
        }

        return button;
    }

    /// <summary>A filled button in a given accent — the deck's own
    /// in the editor, so Save is the purple the phone wears and not
    /// a second blue arguing with it. Its words are whichever of
    /// near-black and white really contrasts with that accent
    /// (Core), and hover and pressed are the same colour a step
    /// lighter and darker, said in the template's resources too.</summary>
    public static void PaintPrimary(Button button, Color accent)
    {
        var words = BrushFor(ColourFromHex(EditorDesign.OnAccent(HexFor(accent)), Colors.White));
        var face = BrushFor(accent);
        var over = BrushFor(Shade(accent, 1.14));
        var pressed = BrushFor(Shade(accent, 0.86));
        button.Background = face;
        button.BorderBrush = face;
        button.Foreground = words;
        button.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        button.Resources["ButtonBackgroundPointerOver"] = over;
        button.Resources["ButtonBackgroundPressed"] = pressed;
        button.Resources["ButtonBorderBrushPointerOver"] = over;
        button.Resources["ButtonBorderBrushPressed"] = pressed;
        button.Resources["ButtonForegroundPointerOver"] = words;
        button.Resources["ButtonForegroundPressed"] = words;
    }

    /// <summary>One colour a step lighter or darker, channels
    /// clamped: elevation by lightness, no gradient.</summary>
    public static Color Shade(Color colour, double factor) => Color.FromArgb(
        colour.A,
        (byte)Math.Clamp(Math.Round(colour.R * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.G * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(colour.B * factor), 0, 255));

    /// <summary>A translucent wash of a colour: a chosen thing's
    /// tint over whatever surface it stands on.</summary>
    public static SolidColorBrush Tint(Color colour, byte alpha) =>
        new(Color.FromArgb(alpha, colour.R, colour.G, colour.B));

    /// <summary>Whether Windows itself animates. Daily taps, drags
    /// and selection are instant here regardless; the rare things —
    /// a save landing, a tile opening on its own — ask this first,
    /// so a PC with animations off gets the words and the check
    /// without the movement. Nothing loops, ever.</summary>
    public static bool AnimationsOn
    {
        get
        {
            try
            {
                return new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                return false;
            }
        }
    }

    /// <summary>One brief pulse, there and back in under 200ms: a
    /// save that landed, said where the hand already is.</summary>
    public static void Pulse(FrameworkElement element)
    {
        if (!AnimationsOn || element.ActualWidth <= 0)
        {
            return;
        }

        var scale = new ScaleTransform
        {
            CenterX = element.ActualWidth / 2,
            CenterY = element.ActualHeight / 2,
        };
        element.RenderTransform = scale;
        var story = new Storyboard();
        foreach (var property in new[] { "ScaleX", "ScaleY" })
        {
            var animation = new DoubleAnimation
            {
                From = 1,
                To = 1.045,
                Duration = new Duration(TimeSpan.FromMilliseconds(90)),
                AutoReverse = true,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(animation, scale);
            Storyboard.SetTargetProperty(animation, property);
            story.Children.Add(animation);
        }

        story.Begin();
    }

    /// <summary>A surface arriving by growing a little into place,
    /// once, in 180ms. The honest closest thing to the selected
    /// tile expanding into its own editor: that editor is a second
    /// WinUI window, and a connected animation cannot cross windows,
    /// so the tile stays lit and ringed on the dimmed canvas behind
    /// and its picture here grows from just under its size.</summary>
    public static void ExpandIn(FrameworkElement element)
    {
        if (!AnimationsOn || element.ActualWidth <= 0)
        {
            return;
        }

        var scale = new ScaleTransform
        {
            CenterX = element.ActualWidth / 2,
            CenterY = element.ActualHeight / 2,
            ScaleX = 0.97,
            ScaleY = 0.97,
        };
        element.RenderTransform = scale;
        var story = new Storyboard();
        void Add(DependencyObject target, string property, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = new Duration(TimeSpan.FromMilliseconds(180)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            story.Children.Add(animation);
        }

        Add(scale, "ScaleX", 0.97, 1);
        Add(scale, "ScaleY", 0.97, 1);
        Add(element, "Opacity", 0.4, 1);
        story.Completed += (_, _) => element.RenderTransform = null;
        story.Begin();
    }

    public static TextBox TextBox(string text = "", int maxLength = 0)
    {
        var box = new TextBox
        {
            // No outline (the user's word, as on the phone): a step
            // lighter than the panel it stands on is what says
            // "type here". Focus alone keeps a ring.
            Background = RaisedBrush,
            BorderBrush = TransparentBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = ControlRadius,
            FontFamily = Family,
            FontSize = 14,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 38,
            Padding = new Thickness(12, 8, 12, 8),
            Text = text,
        };
        box.Resources["TextControlBackground"] = RaisedBrush;
        box.Resources["TextControlBackgroundPointerOver"] = HoverBrush;
        box.Resources["TextControlBackgroundFocused"] = RaisedBrush;
        box.Resources["TextControlBorderBrush"] = TransparentBrush;
        box.Resources["TextControlBorderBrushPointerOver"] = TransparentBrush;
        box.Resources["TextControlBorderBrushFocused"] = BlueBrush;
        Tabular(box);
        if (maxLength > 0)
        {
            box.MaxLength = maxLength;
        }

        return box;
    }

    public static ComboBox Combo() => new()
    {
        Background = RaisedBrush,
        BorderBrush = TransparentBrush,
        CornerRadius = ControlRadius,
        FontFamily = Family,
        FontSize = 14,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        // Tall enough for the choices, bounded so a long list scrolls
        // in its popup instead of running off the display.
        MaxDropDownHeight = 360,
        MinHeight = 38,
    };

    public static CheckBox Check(string text, bool isChecked)
    {
        var check = new CheckBox
        {
            Content = text,
            CornerRadius = new CornerRadius(8),
            FontFamily = Family,
            FontSize = 14,
            IsChecked = isChecked,
            MinHeight = 32,
        };
        AutomationProperties.SetName(check, text);
        return check;
    }

    /// <summary>A settings card inside a page: solid, no outline --
    /// a lighter surface than the page, modest corners. The
    /// window's own regions are
    /// <see cref="Panel"/>s edge to edge, never cards floating on a
    /// backdrop.</summary>
    public static Border Card(UIElement child) => new()
    {
        Background = InkBrush,
        BorderThickness = new Thickness(0),
        Child = child,
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(18, 16, 18, 16),
    };

    /// <summary>One edge-to-edge window region. No divider lines
    /// anywhere (the user's word, as on the phone): neighbouring
    /// surfaces differ in lightness, and that is the whole edge.
    /// The dividers parameter stays so callers keep saying which
    /// neighbours they have, but nothing is drawn for it.</summary>
    public static Border Panel(
        UIElement child, Brush background, Thickness padding, Thickness dividers)
    {
        _ = dividers;
        return new Border
        {
            Background = background,
            BorderThickness = new Thickness(0),
            Child = child,
            Padding = padding,
        };
    }

    /// <summary>A stock Windows symbol, so Windows 10 and 11 each
    /// draw their own rather than a guessed glyph code point.</summary>
    public static SymbolIcon Icon(Symbol symbol) => new(symbol);

    /// <summary>Vertical scrolling only. No horizontal scrollbar ever:
    /// content is built to fit its width and wrap, which is the whole
    /// point.</summary>
    public static ScrollViewer Scroll(UIElement child) => new()
    {
        Content = child,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalScrollMode = ScrollMode.Disabled,
        IsTabStop = false,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        ZoomMode = ZoomMode.Disabled,
    };

    /// <summary>A picture from bytes, or null when there are no bytes or
    /// they are not a picture Windows will decode. A missing logo is a
    /// fallback drawing, never a crash. Decoded where it is asked for,
    /// on the UI thread like every caller, so its pixel size is known
    /// when it comes back and a picture with no pixels is no picture.
    /// The stream is left to the garbage collector: the image may
    /// still be reading it, and closing it under a decode is the
    /// blank tile nobody can explain.</summary>
    public static ImageSource? ImageFromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var stream = new InMemoryRandomAccessStream();
            var writer = new DataWriter(stream);
            writer.WriteBytes(bytes);
            // In memory, so this completes where it stands; it is asked
            // of a thread-pool thread all the same, so a continuation
            // can never be posted to a dispatcher that is waiting here.
            Task.Run(async () => await writer.StoreAsync()).GetAwaiter().GetResult();
            writer.DetachStream();
            stream.Seek(0);
            var image = new BitmapImage();
            image.SetSource(stream);
            return image.PixelWidth > 0 && image.PixelHeight > 0 ? image : null;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException
                                       or NotSupportedException or InvalidOperationException
                                       or COMException)
        {
            return null;
        }
    }

    /// <summary>Whether Control is held now, either side of the
    /// keyboard. Asked of the thread's own input, so a chord in another
    /// program is never this window's.</summary>
    public static bool CtrlDown() =>
        Down(VirtualKey.Control) || Down(VirtualKey.LeftControl)
        || Down(VirtualKey.RightControl);

    /// <summary>Whether Shift is held now, either side.</summary>
    public static bool ShiftDown() =>
        Down(VirtualKey.Shift) || Down(VirtualKey.LeftShift)
        || Down(VirtualKey.RightShift);

    private static bool Down(VirtualKey key) =>
        (InputKeyboardSource.GetKeyStateForCurrentThread(key) & Windows.UI.Core.CoreVirtualKeyStates.Down)
            == Windows.UI.Core.CoreVirtualKeyStates.Down;

    // ---- Dialogs ------------------------------------------------------
    // ContentDialogs, so a dialog belongs to its window, sizes to it,
    // scrolls a long message above buttons that stay on screen, and
    // cannot be left behind another window. That is by construction,
    // because the WinForms conflict dialog showed one button and
    // clipped the rest below its own edge on a real PC. One at a time,
    // queued: WinUI throws on a second dialog in a root rather than
    // waiting, and a timer's error must not crash an open question.

    private static readonly SemaphoreSlim _dialogGate = new(1, 1);

    /// <summary>The native message box, for before there is a window at
    /// all — a second launch, a port already in use — and for an owner
    /// nobody can see. Plain, because there is no Fluent to wear yet,
    /// and brought to the front, because a startup failure behind
    /// other windows is a program that looks like it never started.</summary>
    public static void MessageBox(string title, string message) =>
        _ = NativeMessageBox(IntPtr.Zero, message, title, 0x00010000); // MB_SETFOREGROUND

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW",
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial int NativeMessageBox(
        IntPtr window, string message, string title, uint flags);

    private static ContentDialog Dialog(XamlRoot root, string title, UIElement content) => new()
    {
        Background = InkBrush,
        BorderThickness = new Thickness(0),
        Content = content,
        CornerRadius = new CornerRadius(EditorDesign.DialogRadius),
        FontFamily = Family,
        RequestedTheme = ElementTheme.Dark,
        Title = title,
        XamlRoot = root,
    };

    /// <summary>A dialog's message, in a bounded scrolling box so
    /// however long it is, the buttons below stay on screen. Bounded
    /// wide too, so a sentence is a paragraph and not one long line,
    /// and never wider than the window it opens in: the dialog itself
    /// clamps to that.</summary>
    private static StackPanel DialogWords(string message)
    {
        var panel = new StackPanel { MaxWidth = 440, MinWidth = 300 };
        if (message.Length > 0)
        {
            var words = Scroll(Text(message, 14, brush: MutedBrush));
            words.MaxHeight = 340;
            panel.Children.Add(words);
        }

        return panel;
    }

    private static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        await _dialogGate.WaitAsync();
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    public static async Task MessageAsync(Window? owner, string title, string message)
    {
        if (owner is null || Root(owner) is not { } root)
        {
            MessageBox(title, message);
            return;
        }

        var dialog = Dialog(root, title, DialogWords(message));
        dialog.PrimaryButtonText = "OK";
        dialog.DefaultButton = ContentDialogButton.Primary;
        _ = await ShowAsync(dialog);
    }

    /// <summary>True only when the named action was chosen. A
    /// destructive action is never the Enter key's answer: Cancel is,
    /// the way the WinForms message boxes defaulted to No. With no
    /// window to open in, the native box asks the same question with
    /// Windows' own OK and Cancel, Cancel still the Enter key's answer
    /// where the action is destructive.</summary>
    public static async Task<bool> ConfirmAsync(
        Window? owner, string title, string message, string confirm = "OK", bool danger = false)
    {
        if (owner is null || Root(owner) is not { } root)
        {
            // MB_OKCANCEL | MB_SETFOREGROUND, and MB_DEFBUTTON2 where
            // the action is destructive. IDOK is 1.
            return NativeMessageBox(IntPtr.Zero, message, title,
                0x00010001u | (danger ? 0x00000100u : 0u)) == 1;
        }

        var dialog = Dialog(root, title, DialogWords(message));
        dialog.PrimaryButtonText = confirm;
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = danger
            ? ContentDialogButton.Close
            : ContentDialogButton.Primary;
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <summary>
    /// One answer out of several, by index, or -1 when the dialog was
    /// escaped without one. The choices are stacked full width in the
    /// dialog rather than squeezed into its button row, and the message
    /// scrolls above them — so Reload, Overwrite and Cancel are all on
    /// screen at every display scale, which is the exact thing v0.5 got
    /// wrong. No choice is dressed as the obvious one; the caller knows
    /// which answers are safe, this dialog does not.
    /// </summary>
    public static async Task<int> ChoiceAsync(
        Window? owner, string title, string message, params string[] choices)
    {
        if (owner is null || Root(owner) is not { } root)
        {
            return -1;
        }

        var answer = -1;
        var panel = DialogWords(message);
        var dialog = Dialog(root, title, panel);
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var button = Button(choices[i]);
            button.Margin = new Thickness(0, i == 0 ? 16 : 8, 0, 0);
            button.Click += (_, _) =>
            {
                answer = index;
                dialog.Hide();
            };
            panel.Children.Add(button);
        }

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                dialog.Hide();
            }
        };
        _ = await ShowAsync(dialog);
        return answer;
    }

    /// <summary>One line of text, or null when cancelled. Enter answers,
    /// Escape cancels, and the starting words arrive selected so typing
    /// replaces them. Cleaning and refusing blank words is the caller's
    /// business, with its own reason on screen.</summary>
    public static async Task<string?> PromptTextAsync(
        Window? owner, string title, string explanation, string initial, int maxLength = 0)
    {
        if (owner is null || Root(owner) is not { } root)
        {
            return null;
        }

        string? answer = null;
        var panel = DialogWords(explanation);
        var box = TextBox(initial, maxLength);
        box.Margin = new Thickness(0, 16, 0, 0);
        AutomationProperties.SetName(box, title);
        panel.Children.Add(box);
        var dialog = Dialog(root, title, panel);
        dialog.PrimaryButtonText = "OK";
        dialog.CloseButtonText = "Cancel";
        dialog.DefaultButton = ContentDialogButton.Primary;
        dialog.PrimaryButtonClick += (_, _) => answer = box.Text;
        box.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                answer = box.Text;
                dialog.Hide();
            }
        };
        dialog.Opened += (_, _) =>
        {
            _ = box.Focus(FocusState.Programmatic);
            box.SelectAll();
        };
        _ = await ShowAsync(dialog);
        return answer;
    }

    /// <summary>
    /// A colour, on the editor's own wheel: hue around, saturation
    /// out from the centre, a brightness bar under it, a preview
    /// and an exact #RRGGBB field that always agree. No alpha: a
    /// tile colour is a #RRGGBB and nothing downstream could keep a
    /// fourth channel. Null is Cancel, Escape or the X.
    ///
    /// Deliberately not Windows' ColorPicker, and not a
    /// ContentDialog either. Opening that pair crashed the whole
    /// app on the real Windows 10 19045 PC (2026-12-16) and the
    /// diagnostics after it show no exception line and no
    /// agent-stopped. That evidence points to an abrupt or
    /// unlogged failure, but it does not identify a specific
    /// template, resource, or native fault; the exact cause is
    /// unknown. Rather than trusting that path again, this is a
    /// plain Window (the
    /// mechanism the editor itself already opens with), basic
    /// shapes on a Canvas, pointer capture, and Core's tested HSV
    /// arithmetic -- no stock template beyond Button and TextBox.
    /// Opening is traced before and after (fixed words only) and
    /// wrapped: a failure says so in the native message box and
    /// answers null, never taking the app down with it.
    /// </summary>
    public static async Task<Color?> PickColourAsync(
        Window? owner, Color initial, Action<string>? trace = null)
    {
        if (owner is null)
        {
            return null;
        }

        trace?.Invoke("opening");
        Action? restore = null;
        try
        {
            var (hue, saturation, value) = EditorDesign.RgbToHsv(
                initial.R, initial.G, initial.B);
            Color Current()
            {
                var (r, g, b) = EditorDesign.HsvToRgb(hue, saturation, value);
                return Color.FromArgb(0xFF, (byte)r, (byte)g, (byte)b);
            }

            const double wheelSize = 252;
            const double centre = wheelSize / 2;
            var wheel = new Canvas
            {
                Width = wheelSize,
                Height = wheelSize,
                Background = TransparentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            AutomationProperties.SetName(wheel, "Colour wheel");
            // The wheel as wedges: 72 hues by 5 saturation rings,
            // each a plain polygon that never answers the pointer
            // itself -- the canvas under them does, by angle and
            // radius, so a press between shapes still lands.
            var wedges = new List<(Polygon Shape, double Hue, double Saturation)>();
            Point At(double angle, double radius) => new(
                centre + radius * Math.Cos(angle * Math.PI / 180),
                centre + radius * Math.Sin(angle * Math.PI / 180));
            for (var ring = 0; ring < 5; ring++)
            {
                var inner = centre * ring / 5;
                var outer = centre * (ring + 1) / 5 + 1;
                for (var step = 0; step < 72; step++)
                {
                    var shape = new Polygon { IsHitTestVisible = false };
                    // Hue zero at the top, clockwise, the way wheels read.
                    var from = step * 5 - 90;
                    shape.Points.Add(At(from, inner));
                    shape.Points.Add(At(from, outer));
                    shape.Points.Add(At(from + 6, outer));
                    shape.Points.Add(At(from + 6, inner));
                    wedges.Add((shape, step * 5 + 2.5, (ring + 0.5) / 5));
                    wheel.Children.Add(shape);
                }
            }

            var mark = new Ellipse
            {
                Width = 18,
                Height = 18,
                Fill = TransparentBrush,
                IsHitTestVisible = false,
                Stroke = TextBrush,
                StrokeThickness = 2,
            };
            wheel.Children.Add(mark);

            const double barWidth = 300;
            var bar = new Canvas
            {
                Width = barWidth,
                Height = 30,
                Background = TransparentBrush,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0),
            };
            AutomationProperties.SetName(bar, "Brightness");
            var barFill = new Rectangle
            {
                Width = barWidth,
                Height = 18,
                IsHitTestVisible = false,
                RadiusX = 9,
                RadiusY = 9,
            };
            Canvas.SetTop(barFill, 6);
            bar.Children.Add(barFill);
            var barMark = new Ellipse
            {
                Width = 22,
                Height = 22,
                Fill = TextBrush,
                IsHitTestVisible = false,
            };
            Canvas.SetTop(barMark, 4);
            bar.Children.Add(barMark);

            var preview = new Border
            {
                CornerRadius = new CornerRadius(10),
                MinHeight = 42,
            };
            AutomationProperties.SetName(preview, "Chosen colour");
            var hex = TextBox(HexFor(Current()), maxLength: 7);
            hex.Margin = new Thickness(10, 0, 0, 0);
            AutomationProperties.SetName(hex, "Hex colour");
            var problem = Text(string.Empty, 13, brush: AmberBrush);
            problem.Margin = new Thickness(0, 8, 0, 0);
            problem.Visibility = Visibility.Collapsed;
            var ok = Button("OK", true);
            var cancel = Button("Cancel");
            var updating = false;

            void Paint(bool writeHex = true)
            {
                foreach (var (shape, wedgeHue, wedgeSaturation) in wedges)
                {
                    var (r, g, b) = EditorDesign.HsvToRgb(
                        wedgeHue, wedgeSaturation, Math.Max(value, 0.12));
                    shape.Fill = BrushFor(Color.FromArgb(0xFF, (byte)r, (byte)g, (byte)b));
                }

                var angle = (hue - 90) * Math.PI / 180;
                Canvas.SetLeft(mark,
                    centre + saturation * centre * Math.Cos(angle) - 9);
                Canvas.SetTop(mark,
                    centre + saturation * centre * Math.Sin(angle) - 9);
                var (fr, fg, fb) = EditorDesign.HsvToRgb(hue, saturation, 1);
                barFill.Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 0),
                    GradientStops =
                    {
                        new GradientStop { Color = Colors.Black, Offset = 0 },
                        new GradientStop
                        {
                            Color = Color.FromArgb(0xFF, (byte)fr, (byte)fg, (byte)fb),
                            Offset = 1,
                        },
                    },
                };
                Canvas.SetLeft(barMark, Math.Clamp(value * barWidth - 11, 0, barWidth - 22));
                preview.Background = BrushFor(Current());
                if (writeHex)
                {
                    updating = true;
                    hex.Text = HexFor(Current());
                    updating = false;
                }
            }

            // One pointer dance for both canvases: press takes it,
            // capture keeps it outside the shape, release lets go.
            void Draggable(Canvas canvas, Action<Point> apply)
            {
                var held = false;
                canvas.PointerPressed += (_, e) =>
                {
                    if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse
                        && !e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    held = canvas.CapturePointer(e.Pointer);
                    apply(e.GetCurrentPoint(canvas).Position);
                    e.Handled = true;
                };
                canvas.PointerMoved += (_, e) =>
                {
                    if (held)
                    {
                        apply(e.GetCurrentPoint(canvas).Position);
                        e.Handled = true;
                    }
                };
                void LetGo(PointerRoutedEventArgs e)
                {
                    if (held)
                    {
                        held = false;
                        canvas.ReleasePointerCapture(e.Pointer);
                    }
                }

                canvas.PointerReleased += (_, e) => LetGo(e);
                canvas.PointerCanceled += (_, e) => LetGo(e);
                canvas.PointerCaptureLost += (_, _) => held = false;
            }

            Draggable(wheel, point =>
            {
                var x = point.X - centre;
                var y = point.Y - centre;
                hue = (Math.Atan2(y, x) * 180 / Math.PI + 90 + 360) % 360;
                saturation = Math.Clamp(Math.Sqrt(x * x + y * y) / centre, 0, 1);
                problem.Visibility = Visibility.Collapsed;
                ok.IsEnabled = true;
                Paint();
            });
            Draggable(bar, point =>
            {
                value = Math.Clamp(point.X / barWidth, 0, 1);
                problem.Visibility = Visibility.Collapsed;
                ok.IsEnabled = true;
                Paint();
            });
            hex.TextChanged += (_, _) =>
            {
                if (updating)
                {
                    return;
                }

                if (TryParseHex(hex.Text, out var typed))
                {
                    (hue, saturation, value) = EditorDesign.RgbToHsv(
                        typed.R, typed.G, typed.B);
                    problem.Visibility = Visibility.Collapsed;
                    ok.IsEnabled = true;
                    Paint(writeHex: false);
                }
                else
                {
                    problem.Text = "That is not a #RRGGBB colour yet.";
                    problem.Visibility = Visibility.Visible;
                    ok.IsEnabled = false;
                }
            };
            Paint();

            var words = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            words.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            words.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(hex, 1);
            words.Children.Add(preview);
            words.Children.Add(hex);
            var buttons = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            buttons.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
            buttons.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
            cancel.Margin = new Thickness(0, 0, 5, 0);
            ok.Margin = new Thickness(5, 0, 0, 0);
            Grid.SetColumn(ok, 1);
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 20) };
            panel.Children.Add(wheel);
            panel.Children.Add(bar);
            panel.Children.Add(words);
            panel.Children.Add(problem);
            panel.Children.Add(buttons);
            var root = new Grid
            {
                Background = InkBrush,
                RequestedTheme = ElementTheme.Dark,
            };
            root.Children.Add(panel);

            Color? answer = null;
            var window = new Window { Title = "Choose a colour", Content = root };
            Apply(window);
            FitToWorkArea(window, 380, 520, 360, 500);
            ok.Click += (_, _) =>
            {
                answer = Current();
                window.Close();
            };
            cancel.Click += (_, _) => window.Close();
            root.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Escape)
                {
                    e.Handled = true;
                    window.Close();
                }
            };
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            restore = BlockForModal(owner);
            window.Activate();
            trace?.Invoke("opened");
            await closed.Task;
            trace?.Invoke(answer is null ? "cancelled" : "chosen");
            return answer;
        }
        catch (Exception ex)
        {
            // The whole point: a colour wheel that cannot open is a
            // sentence, not a dead agent. Fixed words to the log,
            // the type alone; the native box, because whatever
            // failed may be XAML itself.
            trace?.Invoke($"failed-{ex.GetType().Name}");
            MessageBox("Choose a colour",
                "The colour wheel could not open. Nothing was changed; "
                + "the hex box beside it still takes an exact #RRGGBB colour.");
            return null;
        }
        finally
        {
            restore?.Invoke();
            try
            {
                owner.Activate();
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                // The owner went first; nothing to hand focus back to.
            }
        }
    }
}
