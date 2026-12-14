using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The agent's whole visual language in one place, so the main window,
/// the layout editor and every dialog cannot drift apart: absolute
/// black, ink cards a step above it, a raised step for controls, white
/// text and the phone panel's blue.
///
/// This is code-only WPF on purpose. There are no XAML files, because
/// WPF markup compilation does not cross-compile from Linux; the
/// control templates below are a string parsed at run time with
/// <see cref="XamlReader"/>, which needs no build step at all. If that
/// parse ever failed the agent would still open, on plainer styles
/// built in code: looks are never a reason for the phone to lose its
/// agent.
///
/// Measurements are WPF device-independent units, so Windows scales
/// them with the display instead of the fixed-pixel arithmetic that
/// clipped buttons and blanked tabs in the WinForms versions. Body
/// text starts at 14, secondary text is a light grey with real
/// contrast on every surface, text wraps instead of running off an
/// edge, and nothing here is given a fixed height its words could
/// outgrow.
/// </summary>
internal static partial class WpfUi
{
    public static readonly SolidColorBrush BackgroundBrush = Frozen(0x00, 0x00, 0x00);
    public static readonly SolidColorBrush InkBrush = Frozen(0x14, 0x14, 0x1A);
    public static readonly SolidColorBrush RaisedBrush = Frozen(0x1F, 0x1F, 0x28);
    public static readonly SolidColorBrush HoverBrush = Frozen(0x28, 0x28, 0x34);
    public static readonly SolidColorBrush BorderBrush = Frozen(0x31, 0x31, 0x3D);
    public static readonly SolidColorBrush TextBrush = Frozen(0xFF, 0xFF, 0xFF);
    public static readonly SolidColorBrush MutedBrush = Frozen(0xC4, 0xC4, 0xCF);
    public static readonly SolidColorBrush FaintBrush = Frozen(0xA6, 0xA6, 0xB3);
    public static readonly SolidColorBrush BlueBrush = Frozen(0x29, 0x97, 0xFF);
    public static readonly SolidColorBrush BlueTintBrush = Frozen(0x12, 0x2F, 0x4D);
    public static readonly SolidColorBrush AmberBrush = Frozen(0xFF, 0xB3, 0x40);
    public static readonly SolidColorBrush RedBrush = Frozen(0xFF, 0x6B, 0x63);
    public static readonly SolidColorBrush GreenBrush = Frozen(0x30, 0xD1, 0x58);

    /// <summary>Segoe UI Variable where Windows has it (11 and later),
    /// Segoe UI everywhere else. Asked of the installed families rather
    /// than assumed from a version number, so a PC without it gets the
    /// fallback instead of a substitution nobody chose.</summary>
    public static FontFamily Family { get; } = PickFamily();

    private static FontFamily PickFamily()
    {
        try
        {
            var installed = Fonts.SystemFontFamilies.Select(f => f.Source)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in new[]
                     { "Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI" })
            {
                if (installed.Contains(name))
                {
                    return new FontFamily(name);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // A font list that will not read is not a reason to not open.
        }

        return new FontFamily("Segoe UI");
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>One frozen brush for a colour chosen at run time.</summary>
    public static SolidColorBrush BrushFor(Color c)
    {
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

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

        colour = Color.FromRgb(r, g, b);
        return true;
    }

    /// <summary>
    /// Dresses a window: black ground, the shared font at a readable
    /// size, white text, a dark title bar where Windows knows the
    /// attribute, the app icon, and the rounded dark styles for every
    /// stock control the agent uses — buttons, text boxes, dropdowns,
    /// checkboxes, radio buttons, tabs, lists, sliders, scrollbars and
    /// tooltips — each with hover, pressed, disabled and a keyboard
    /// focus ring that can actually be seen.
    /// </summary>
    public static void Apply(Window window)
    {
        window.Background = BackgroundBrush;
        window.Foreground = TextBrush;
        window.FontFamily = Family;
        window.FontSize = 14;
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
        if (!window.Resources.MergedDictionaries.Contains(Styles))
        {
            window.Resources.MergedDictionaries.Add(Styles);
        }

        if (window.Icon is null && AppIcon() is { } icon)
        {
            window.Icon = icon;
        }

        void DarkTitleBar()
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero)
                {
                    return;
                }

                var dark = 1;
                // DWMWA_USE_IMMERSIVE_DARK_MODE, and its pre-release number.
                _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
                _ = DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                // Cosmetic only: an older build simply keeps its own.
            }
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            DarkTitleBar();
        }
        else
        {
            window.SourceInitialized += (_, _) => DarkTitleBar();
        }
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(
        IntPtr window, uint attribute, ref int value, uint size);

    /// <summary>
    /// Sizes a window to what was asked for, clamped to the work area
    /// so it can never open partly off the screen or under the taskbar,
    /// and centres it there. The minimums are clamped too: a minimum
    /// larger than a small display would be the cutoff all over again,
    /// so on such a display the content scrolls instead.
    /// </summary>
    public static void FitToWorkArea(
        Window window, double width, double height, double minWidth, double minHeight)
    {
        var work = SystemParameters.WorkArea;
        (window.Width, window.Height, window.MinWidth, window.MinHeight) =
            WindowLayout.Fit(work.Width, work.Height, width, height, minWidth, minHeight);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = work.Left + Math.Max(0, (work.Width - window.Width) / 2);
        window.Top = work.Top + Math.Max(0, (work.Height - window.Height) / 2);
    }

    // ---- The pieces windows are built from ---------------------------

    /// <summary>Words that wrap by default. Asked not to wrap, they
    /// trim with an ellipsis rather than running off their box; give
    /// such a line a tooltip when the whole of it matters.</summary>
    public static TextBlock Text(
        string text, double size = 14, bool bold = false, Brush? brush = null, bool wrap = true) =>
        new()
        {
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = brush ?? TextBrush,
            LineHeight = size * 1.35,
            Text = text,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

    /// <summary>A section label: small, bold, spaced by its capitals,
    /// and still 12 units of light grey rather than the unreadable
    /// caption grey of the WinForms versions.</summary>
    public static TextBlock Label(string text)
    {
        var label = Text(text.ToUpperInvariant(), 12, bold: true, brush: FaintBrush);
        label.Margin = new Thickness(0, 0, 0, 6);
        return label;
    }

    /// <summary>A real button, rounded by the shared style. The one
    /// action a card or dialog is for is solid blue; a destructive one
    /// carries its red in its words and border, not as a red slab. Its
    /// words wrap inside it, so a long label grows the button instead
    /// of being cut off.</summary>
    public static Button Button(string text, bool primary = false, bool danger = false)
    {
        var button = new Button { Content = text };
        AutomationProperties.SetName(button, text);
        if (primary)
        {
            button.Background = BlueBrush;
            button.BorderBrush = BlueBrush;
            button.Foreground = TextBrush;
            button.FontWeight = FontWeights.SemiBold;
        }
        else if (danger)
        {
            button.BorderBrush = RedBrush;
            button.Foreground = RedBrush;
        }

        return button;
    }

    public static TextBox TextBox(string text = "", int maxLength = 0)
    {
        var box = new TextBox { Text = text };
        if (maxLength > 0)
        {
            box.MaxLength = maxLength;
        }

        return box;
    }

    public static ComboBox Combo() => new()
    {
        // Tall enough for the choices, bounded so a long list scrolls
        // in its popup instead of running off the display.
        MaxDropDownHeight = 360,
    };

    public static CheckBox Check(string text, bool isChecked)
    {
        var check = new CheckBox { Content = text, IsChecked = isChecked };
        AutomationProperties.SetName(check, text);
        return check;
    }

    /// <summary>An ink card a step above the black, generously padded,
    /// in the phone panel's corners.</summary>
    public static Border Card(UIElement child) => new()
    {
        Background = InkBrush,
        BorderBrush = BorderBrush,
        BorderThickness = new Thickness(1),
        Child = child,
        CornerRadius = new CornerRadius(16),
        Padding = new Thickness(20, 18, 20, 18),
    };

    /// <summary>Vertical scrolling only, by the pixel rather than the
    /// item, so a tall card is never snapped half out of sight. No
    /// horizontal scrollbar ever: content is built to fit its width
    /// and wrap, which is the whole point.</summary>
    public static ScrollViewer Scroll(UIElement child) => new()
    {
        CanContentScroll = false,
        Content = child,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        IsTabStop = false,
        PanningMode = PanningMode.VerticalOnly,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    /// <summary>A picture from bytes, frozen so any thread may hand it
    /// over, or null when there are no bytes or they are not a picture
    /// Windows will decode. A missing logo is a fallback drawing, never
    /// a crash.</summary>
    public static ImageSource? ImageFromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException
                                       or NotSupportedException or InvalidOperationException
                                       or COMException)
        {
            return null;
        }
    }

    // The icon generated at build time and embedded in the executable,
    // read once. System.Drawing stays fully qualified here and in the
    // main window: it survives only for this and the tray icon, and its
    // Color and Brush must never be mistaken for WPF's.
    private static System.Drawing.Icon? _drawingIcon;
    private static bool _iconLooked;

    public static System.Drawing.Icon? AppDrawingIcon()
    {
        if (!_iconLooked)
        {
            _iconLooked = true;
            try
            {
                if (Environment.ProcessPath is { } executable)
                {
                    _drawingIcon = System.Drawing.Icon.ExtractAssociatedIcon(executable);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
            {
                // The default icon is fine; never fail to open over this.
            }
        }

        return _drawingIcon;
    }

    private static ImageSource? AppIcon()
    {
        if (AppDrawingIcon() is not { } icon)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch (Exception ex) when (ex is ArgumentException or COMException)
        {
            return null;
        }
    }

    // ---- Dialogs ------------------------------------------------------
    // Every dialog sizes its height to its content, clamps its width to
    // the work area, scrolls a long message in its own box and keeps
    // its buttons outside that box. That is by construction, because
    // the WinForms conflict dialog showed one button and clipped the
    // rest below its own edge on a real PC.

    private static Window CreateDialog(Window? owner, string title, double width = 480)
    {
        var work = SystemParameters.WorkArea;
        var dialog = new Window
        {
            MaxHeight = Math.Max(280, work.Height - 24),
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height,
            Title = title,
            Width = Math.Min(width, Math.Max(260, work.Width - 24)),
        };
        Apply(dialog);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // A hidden owner (the agent in the tray) would centre the
            // dialog on a window nobody can see.
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog;
    }

    /// <summary>A dialog's heading and its message, the message in a
    /// bounded scrolling box so however long it is, the buttons below
    /// stay on screen.</summary>
    private static StackPanel DialogWords(string title, string message)
    {
        var panel = new StackPanel();
        var heading = Text(title, 19, bold: true);
        heading.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(heading);
        if (message.Length > 0)
        {
            var words = Scroll(Text(message, 14, brush: MutedBrush));
            words.MaxHeight = Math.Max(110, SystemParameters.WorkArea.Height * 0.38);
            panel.Children.Add(words);
        }

        return panel;
    }

    private static StackPanel DialogRoot(params UIElement[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(24, 22, 24, 22) };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    /// <summary>Buttons side by side at the same width, their words
    /// wrapping inside them.</summary>
    private static Grid EqualButtons(params Button[] buttons)
    {
        var grid = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        for (var i = 0; i < buttons.Length; i++)
        {
            grid.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            buttons[i].Margin = new Thickness(i == 0 ? 0 : 6, 0,
                i == buttons.Length - 1 ? 0 : 6, 0);
            Grid.SetColumn(buttons[i], i);
            grid.Children.Add(buttons[i]);
        }

        return grid;
    }

    public static void Message(Window? owner, string title, string message)
    {
        var dialog = CreateDialog(owner, title);
        var ok = Button("OK", primary: true);
        ok.IsDefault = true;
        ok.IsCancel = true;
        ok.Click += (_, _) => dialog.Close();
        var buttons = EqualButtons(ok);
        dialog.Content = DialogRoot(DialogWords(title, message), buttons);
        dialog.ShowDialog();
    }

    /// <summary>True only when the named action was chosen. A
    /// destructive action is never the Enter key's answer: Cancel is,
    /// the way the WinForms message boxes defaulted to No.</summary>
    public static bool Confirm(
        Window? owner, string title, string message, string confirm = "OK", bool danger = false)
    {
        var dialog = CreateDialog(owner, title);
        var answer = false;
        var cancel = Button("Cancel");
        cancel.IsCancel = true;
        cancel.IsDefault = danger;
        cancel.Click += (_, _) => dialog.Close();
        var action = Button(confirm, primary: !danger, danger: danger);
        action.IsDefault = !danger;
        action.Click += (_, _) =>
        {
            answer = true;
            dialog.Close();
        };
        dialog.Content = DialogRoot(
            DialogWords(title, message), EqualButtons(cancel, action));
        dialog.ShowDialog();
        return answer;
    }

    /// <summary>
    /// One answer out of several, by index, or -1 when the dialog was
    /// closed or escaped without one. The choices are stacked full
    /// width, each free to grow with its words, and the message scrolls
    /// above them — so Reload, Overwrite and Cancel are all on screen
    /// at every display scale, which is the exact thing v0.5 got wrong.
    /// No choice is dressed as the obvious one; the caller knows which
    /// answers are safe, this dialog does not.
    /// </summary>
    public static int Choice(Window? owner, string title, string message, params string[] choices)
    {
        var dialog = CreateDialog(owner, title);
        var answer = -1;
        var buttons = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var button = Button(choices[i]);
            button.Margin = new Thickness(0, 6, 0, 0);
            button.Click += (_, _) =>
            {
                answer = index;
                dialog.Close();
            };
            buttons.Children.Add(button);
        }

        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                dialog.Close();
            }
        };
        dialog.Content = DialogRoot(DialogWords(title, message), buttons);
        dialog.ShowDialog();
        return answer;
    }

    /// <summary>One line of text, or null when cancelled. Enter answers,
    /// Escape cancels, and the starting words arrive selected so typing
    /// replaces them. Cleaning and refusing blank words is the caller's
    /// business, with its own reason on screen.</summary>
    public static string? PromptText(
        Window? owner, string title, string explanation, string initial, int maxLength = 0)
    {
        var dialog = CreateDialog(owner, title, width: 460);
        string? answer = null;
        var box = TextBox(initial, maxLength);
        box.Margin = new Thickness(0, 16, 0, 0);
        AutomationProperties.SetName(box, title);
        var cancel = Button("Cancel");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => dialog.Close();
        var ok = Button("OK", primary: true);
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            answer = box.Text;
            dialog.Close();
        };
        dialog.Content = DialogRoot(
            DialogWords(title, explanation), box, EqualButtons(cancel, ok));
        dialog.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        dialog.ShowDialog();
        return answer;
    }

    /// <summary>
    /// A colour, chosen three ways that always agree: a preview, red,
    /// green and blue sliders, and a #RRGGBB field. Words in the field
    /// that are not a colour say so and hold OK shut rather than being
    /// quietly applied as something else; moving a slider writes the
    /// field again. Null is Cancel, Escape or the X.
    /// </summary>
    public static Color? PickColour(Window? owner, Color initial)
    {
        var dialog = CreateDialog(owner, "Choose a colour", width: 440);
        Color? answer = null;
        var colour = initial;
        var updating = false;

        var previewWords = Text(HexFor(colour), 15, bold: true);
        previewWords.HorizontalAlignment = HorizontalAlignment.Center;
        var preview = new Border
        {
            BorderBrush = BorderBrush,
            BorderThickness = new Thickness(1),
            Child = previewWords,
            CornerRadius = new CornerRadius(14),
            Height = 76,
            Margin = new Thickness(0, 16, 0, 18),
        };
        var hex = TextBox(HexFor(colour), maxLength: 7);
        AutomationProperties.SetName(hex, "Hex colour");
        var problem = Text(string.Empty, 13, brush: AmberBrush);
        problem.Margin = new Thickness(0, 8, 0, 0);
        problem.Visibility = Visibility.Collapsed;

        var sliders = new Dictionary<string, Slider>();
        var values = new Dictionary<string, TextBlock>();
        var rows = new StackPanel();
        foreach (var channel in new[] { "Red", "Green", "Blue" })
        {
            var slider = new Slider
            {
                IsSnapToTickEnabled = true,
                LargeChange = 16,
                Maximum = 255,
                Minimum = 0,
                SmallChange = 1,
                TickFrequency = 1,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(slider, channel);
            var value = Text(string.Empty, 14, brush: MutedBrush, wrap: false);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            sliders[channel] = slider;
            values[channel] = value;
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            var name = Text(channel, 14, brush: MutedBrush, wrap: false);
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(value, 2);
            row.Children.Add(name);
            row.Children.Add(slider);
            row.Children.Add(value);
            rows.Children.Add(row);
        }

        var cancel = Button("Cancel");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => dialog.Close();
        var ok = Button("OK", primary: true);
        ok.IsDefault = true;
        ok.Click += (_, _) =>
        {
            answer = colour;
            dialog.Close();
        };

        void Show(bool writeHex)
        {
            updating = true;
            sliders["Red"].Value = colour.R;
            sliders["Green"].Value = colour.G;
            sliders["Blue"].Value = colour.B;
            values["Red"].Text = colour.R.ToString(CultureInfo.InvariantCulture);
            values["Green"].Text = colour.G.ToString(CultureInfo.InvariantCulture);
            values["Blue"].Text = colour.B.ToString(CultureInfo.InvariantCulture);
            preview.Background = BrushFor(colour);
            previewWords.Text = HexFor(colour);
            // The hex on the preview stays readable on a pale colour.
            var light = 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B > 160;
            previewWords.Foreground = light ? BackgroundBrush : TextBrush;
            if (writeHex)
            {
                hex.Text = HexFor(colour);
            }

            updating = false;
        }

        foreach (var slider in sliders.Values)
        {
            slider.ValueChanged += (_, _) =>
            {
                if (updating)
                {
                    return;
                }

                colour = Color.FromRgb(
                    (byte)Math.Round(sliders["Red"].Value),
                    (byte)Math.Round(sliders["Green"].Value),
                    (byte)Math.Round(sliders["Blue"].Value));
                problem.Visibility = Visibility.Collapsed;
                ok.IsEnabled = true;
                Show(writeHex: true);
            };
        }

        hex.TextChanged += (_, _) =>
        {
            if (updating)
            {
                return;
            }

            if (TryParseHex(hex.Text, out var typed))
            {
                colour = typed;
                problem.Visibility = Visibility.Collapsed;
                ok.IsEnabled = true;
                Show(writeHex: false);
            }
            else
            {
                problem.Text = "That is not a #RRGGBB colour yet.";
                problem.Visibility = Visibility.Visible;
                ok.IsEnabled = false;
            }
        };

        var hexLabel = Label("Hex");
        hexLabel.Margin = new Thickness(0, 16, 0, 6);
        Show(writeHex: true);
        dialog.Content = DialogRoot(
            DialogWords("Choose a colour", string.Empty),
            preview, rows, hexLabel, hex, problem, EqualButtons(cancel, ok));
        dialog.ShowDialog();
        return answer;
    }

    // ---- The styles ---------------------------------------------------

    private static ResourceDictionary Styles { get; } = LoadStyles();

    private static ResourceDictionary LoadStyles()
    {
        try
        {
            return (ResourceDictionary)XamlReader.Parse(StyleXaml);
        }
        catch (Exception ex) when (ex is XamlParseException or InvalidOperationException
                                       or ArgumentException)
        {
            // The templates are a string, and a string can be wrong in a
            // way the compiler never saw. Plain dark controls built in
            // code keep every window readable and working rather than
            // the agent failing to open over its looks.
            return PlainStyles();
        }
    }

    private static ResourceDictionary PlainStyles()
    {
        var styles = new ResourceDictionary();
        void Add(Type type, params (DependencyProperty Property, object Value)[] setters)
        {
            var style = new Style(type);
            foreach (var (property, value) in setters)
            {
                style.Setters.Add(new Setter(property, value));
            }

            styles[type] = style;
        }

        Add(typeof(Button),
            (Control.BackgroundProperty, RaisedBrush),
            (Control.ForegroundProperty, TextBrush),
            (Control.BorderBrushProperty, BorderBrush),
            (Control.PaddingProperty, new Thickness(16, 10, 16, 10)),
            (FrameworkElement.MinHeightProperty, 42.0),
            (Control.FontSizeProperty, 14.0));
        Add(typeof(TextBox),
            (Control.BackgroundProperty, RaisedBrush),
            (Control.ForegroundProperty, TextBrush),
            (Control.BorderBrushProperty, BorderBrush),
            (Control.PaddingProperty, new Thickness(12, 8, 12, 8)),
            (FrameworkElement.MinHeightProperty, 42.0),
            (Control.FontSizeProperty, 14.0),
            (System.Windows.Controls.TextBox.CaretBrushProperty, TextBrush));
        Add(typeof(ComboBox),
            (Control.BackgroundProperty, RaisedBrush),
            (Control.ForegroundProperty, TextBrush),
            (FrameworkElement.MinHeightProperty, 42.0),
            (Control.FontSizeProperty, 14.0));
        Add(typeof(CheckBox),
            (Control.ForegroundProperty, TextBrush),
            (Control.FontSizeProperty, 14.0));
        Add(typeof(ListBox),
            (Control.BackgroundProperty, InkBrush),
            (Control.ForegroundProperty, TextBrush),
            (Control.BorderBrushProperty, BorderBrush));
        Add(typeof(TabControl),
            (Control.BackgroundProperty, BackgroundBrush),
            (Control.ForegroundProperty, TextBrush));
        return styles;
    }

    /// <summary>
    /// The templates, parsed once at run time. Colours repeat the
    /// brushes above as hex, because a parsed string cannot see this
    /// class; keep the two in step. Every template lets its words wrap
    /// and sizes to them — no fixed text heights anywhere — and the
    /// slider is dressed for the horizontal use the agent makes of it.
    /// </summary>
    private const string StyleXaml = """
        <ResourceDictionary
            xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">

          <Style TargetType="Button">
            <Setter Property="Background" Value="#1F1F28"/>
            <Setter Property="BorderBrush" Value="#31313D"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="MinHeight" Value="42"/>
            <Setter Property="Padding" Value="16,10"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="HorizontalContentAlignment" Value="Center"/>
            <Setter Property="VerticalContentAlignment" Value="Center"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Button">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                      <Setter Property="TextAlignment" Value="Center"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Grid x:Name="Root">
                    <Border Background="{TemplateBinding Background}"
                            BorderBrush="{TemplateBinding BorderBrush}"
                            BorderThickness="{TemplateBinding BorderThickness}"
                            CornerRadius="12"/>
                    <Border x:Name="Overlay" CornerRadius="12" IsHitTestVisible="False"/>
                    <ContentPresenter Margin="{TemplateBinding Padding}"
                                      HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"
                                      VerticalAlignment="{TemplateBinding VerticalContentAlignment}"
                                      RecognizesAccessKey="True"/>
                    <Border x:Name="Focus" CornerRadius="12" BorderThickness="2"
                            BorderBrush="Transparent" IsHitTestVisible="False"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Overlay" Property="Background" Value="#1AFFFFFF"/>
                    </Trigger>
                    <Trigger Property="IsPressed" Value="True">
                      <Setter TargetName="Overlay" Property="Background" Value="#33000000"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Focus" Property="BorderBrush" Value="#2997FF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Root" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="TextBox">
            <Setter Property="Background" Value="#1F1F28"/>
            <Setter Property="BorderBrush" Value="#31313D"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="CaretBrush" Value="#FFFFFF"/>
            <Setter Property="SelectionBrush" Value="#2997FF"/>
            <Setter Property="SelectionOpacity" Value="0.45"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="MinHeight" Value="42"/>
            <Setter Property="Padding" Value="14,9"/>
            <Setter Property="VerticalContentAlignment" Value="Center"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="TextBox">
                  <Border x:Name="Bd" Background="{TemplateBinding Background}"
                          BorderBrush="{TemplateBinding BorderBrush}"
                          BorderThickness="{TemplateBinding BorderThickness}"
                          CornerRadius="10" Padding="{TemplateBinding Padding}">
                    <ScrollViewer x:Name="PART_ContentHost" Focusable="False"
                                  HorizontalScrollBarVisibility="{TemplateBinding HorizontalScrollBarVisibility}"
                                  VerticalScrollBarVisibility="{TemplateBinding VerticalScrollBarVisibility}"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#2997FF"/>
                      <Setter TargetName="Bd" Property="BorderThickness" Value="2"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="CheckBox">
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="MinHeight" Value="32"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="VerticalContentAlignment" Value="Center"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="CheckBox">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Grid x:Name="Root" Background="Transparent">
                    <Grid.ColumnDefinitions>
                      <ColumnDefinition Width="Auto"/>
                      <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <Border x:Name="Box" Width="22" Height="22" CornerRadius="7"
                            Background="#1F1F28" BorderBrush="#4A4A58" BorderThickness="1"
                            VerticalAlignment="Center">
                      <Path x:Name="Tick" Data="M 5 11.5 L 9.5 16 L 17 6"
                            Stroke="#FFFFFF" StrokeThickness="2.4"
                            StrokeStartLineCap="Round" StrokeEndLineCap="Round"
                            StrokeLineJoin="Round" Visibility="Hidden"/>
                    </Border>
                    <ContentPresenter Grid.Column="1" Margin="11,2,0,2"
                                      VerticalAlignment="Center" RecognizesAccessKey="True"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True">
                      <Setter TargetName="Box" Property="Background" Value="#2997FF"/>
                      <Setter TargetName="Box" Property="BorderBrush" Value="#2997FF"/>
                      <Setter TargetName="Tick" Property="Visibility" Value="Visible"/>
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Box" Property="BorderBrush" Value="#C4C4CF"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Box" Property="BorderBrush" Value="#2997FF"/>
                      <Setter TargetName="Box" Property="BorderThickness" Value="2"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Root" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="RadioButton">
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="MinHeight" Value="32"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="RadioButton">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Grid x:Name="Root" Background="Transparent">
                    <Grid.ColumnDefinitions>
                      <ColumnDefinition Width="Auto"/>
                      <ColumnDefinition Width="*"/>
                    </Grid.ColumnDefinitions>
                    <Border x:Name="Ring" Width="22" Height="22" CornerRadius="11"
                            Background="#1F1F28" BorderBrush="#4A4A58" BorderThickness="1"
                            VerticalAlignment="Center">
                      <Ellipse x:Name="Dot" Width="10" Height="10" Fill="#2997FF"
                               HorizontalAlignment="Center" VerticalAlignment="Center"
                               Visibility="Hidden"/>
                    </Border>
                    <ContentPresenter Grid.Column="1" Margin="11,2,0,2"
                                      VerticalAlignment="Center" RecognizesAccessKey="True"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsChecked" Value="True">
                      <Setter TargetName="Ring" Property="BorderBrush" Value="#2997FF"/>
                      <Setter TargetName="Dot" Property="Visibility" Value="Visible"/>
                    </Trigger>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Ring" Property="BorderBrush" Value="#C4C4CF"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Ring" Property="BorderBrush" Value="#2997FF"/>
                      <Setter TargetName="Ring" Property="BorderThickness" Value="2"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Root" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ComboBoxItem">
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="12,9"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ComboBoxItem">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Border x:Name="Bd" CornerRadius="8" Padding="{TemplateBinding Padding}"
                          Background="Transparent">
                    <ContentPresenter VerticalAlignment="Center"/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsHighlighted" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#282834"/>
                    </Trigger>
                    <Trigger Property="IsSelected" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#122F4D"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ComboBox">
            <Setter Property="Background" Value="#1F1F28"/>
            <Setter Property="BorderBrush" Value="#31313D"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="MinHeight" Value="42"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ComboBox">
                  <Grid x:Name="Root">
                    <ToggleButton x:Name="ToggleButton" ClickMode="Press" Focusable="False"
                                  IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}">
                      <ToggleButton.Template>
                        <ControlTemplate TargetType="ToggleButton">
                          <Border x:Name="Bd" Background="#1F1F28" BorderBrush="#31313D"
                                  BorderThickness="1" CornerRadius="10">
                            <Path Data="M 0 0 L 5.5 5.5 L 11 0" Stroke="#C4C4CF"
                                  StrokeThickness="1.8" StrokeStartLineCap="Round"
                                  StrokeEndLineCap="Round" Fill="Transparent"
                                  HorizontalAlignment="Right" VerticalAlignment="Center"
                                  Margin="0,0,15,0"/>
                          </Border>
                          <ControlTemplate.Triggers>
                            <Trigger Property="IsMouseOver" Value="True">
                              <Setter TargetName="Bd" Property="Background" Value="#282834"/>
                            </Trigger>
                            <Trigger Property="IsChecked" Value="True">
                              <Setter TargetName="Bd" Property="BorderBrush" Value="#2997FF"/>
                            </Trigger>
                          </ControlTemplate.Triggers>
                        </ControlTemplate>
                      </ToggleButton.Template>
                    </ToggleButton>
                    <ContentPresenter x:Name="ContentSite" IsHitTestVisible="False"
                                      Content="{TemplateBinding SelectionBoxItem}"
                                      ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}"
                                      ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}"
                                      Margin="14,6,38,6" VerticalAlignment="Center"
                                      HorizontalAlignment="Left">
                      <ContentPresenter.Resources>
                        <Style TargetType="TextBlock">
                          <Setter Property="TextWrapping" Value="Wrap"/>
                        </Style>
                      </ContentPresenter.Resources>
                    </ContentPresenter>
                    <TextBox x:Name="PART_EditableTextBox" Visibility="Hidden"
                             Background="Transparent" BorderThickness="0"
                             Margin="3,0,34,0" VerticalAlignment="Stretch"
                             IsReadOnly="{TemplateBinding IsReadOnly}"/>
                    <Popup x:Name="PART_Popup" Placement="Bottom"
                           IsOpen="{TemplateBinding IsDropDownOpen}"
                           AllowsTransparency="True" Focusable="False"
                           PopupAnimation="Fade">
                      <Border Background="#1F1F28" BorderBrush="#31313D" BorderThickness="1"
                              CornerRadius="12" Margin="0,5,0,0" Padding="6"
                              MinWidth="{TemplateBinding ActualWidth}" MaxWidth="560"
                              MaxHeight="{TemplateBinding MaxDropDownHeight}">
                        <ScrollViewer CanContentScroll="True"
                                      HorizontalScrollBarVisibility="Disabled"
                                      VerticalScrollBarVisibility="Auto">
                          <ItemsPresenter/>
                        </ScrollViewer>
                      </Border>
                    </Popup>
                    <Border x:Name="Focus" CornerRadius="10" BorderThickness="2"
                            BorderBrush="Transparent" IsHitTestVisible="False"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsEditable" Value="True">
                      <Setter TargetName="PART_EditableTextBox" Property="Visibility" Value="Visible"/>
                      <Setter TargetName="ContentSite" Property="Visibility" Value="Hidden"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocusWithin" Value="True">
                      <Setter TargetName="Focus" Property="BorderBrush" Value="#2997FF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Root" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="TabControl">
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="BorderThickness" Value="0"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="0"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="TabControl">
                  <Grid>
                    <Grid.RowDefinitions>
                      <RowDefinition Height="Auto"/>
                      <RowDefinition Height="*"/>
                    </Grid.RowDefinitions>
                    <TabPanel x:Name="HeaderPanel" IsItemsHost="True" Margin="0,0,0,10"/>
                    <ContentPresenter Grid.Row="1" ContentSource="SelectedContent"
                                      Margin="{TemplateBinding Padding}"/>
                  </Grid>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="TabItem">
            <Setter Property="Foreground" Value="#C4C4CF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Margin" Value="0,0,8,8"/>
            <Setter Property="Padding" Value="18,10"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="TabItem">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                      <Setter Property="TextAlignment" Value="Center"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Grid>
                    <Border x:Name="Bd" Background="#1F1F28" BorderBrush="#31313D"
                            BorderThickness="1" CornerRadius="12"
                            Padding="{TemplateBinding Padding}">
                      <ContentPresenter ContentSource="Header" RecognizesAccessKey="True"
                                        VerticalAlignment="Center"/>
                    </Border>
                    <Border x:Name="Focus" CornerRadius="12" BorderThickness="2"
                            BorderBrush="Transparent" IsHitTestVisible="False"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#282834"/>
                    </Trigger>
                    <Trigger Property="IsSelected" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#2997FF"/>
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#2997FF"/>
                      <Setter Property="Foreground" Value="#FFFFFF"/>
                      <Setter Property="FontWeight" Value="SemiBold"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Focus" Property="BorderBrush" Value="#FFFFFF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ListBox">
            <Setter Property="Background" Value="#14141A"/>
            <Setter Property="BorderBrush" Value="#31313D"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="6"/>
            <Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ListBox">
                  <Border x:Name="Bd" Background="{TemplateBinding Background}"
                          BorderBrush="{TemplateBinding BorderBrush}"
                          BorderThickness="{TemplateBinding BorderThickness}"
                          CornerRadius="12" Padding="{TemplateBinding Padding}">
                    <ScrollViewer Focusable="False" CanContentScroll="False"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Auto">
                      <ItemsPresenter/>
                    </ScrollViewer>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsKeyboardFocusWithin" Value="True">
                      <Setter TargetName="Bd" Property="BorderBrush" Value="#2997FF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ListBoxItem">
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="14"/>
            <Setter Property="Padding" Value="12,9"/>
            <Setter Property="HorizontalContentAlignment" Value="Stretch"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ListBoxItem">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Grid>
                    <Border x:Name="Bd" CornerRadius="9" Background="Transparent"
                            Padding="{TemplateBinding Padding}">
                      <ContentPresenter VerticalAlignment="Center"
                                        HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}"/>
                    </Border>
                    <Border x:Name="Focus" CornerRadius="9" BorderThickness="2"
                            BorderBrush="Transparent" IsHitTestVisible="False"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsMouseOver" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#282834"/>
                    </Trigger>
                    <Trigger Property="IsSelected" Value="True">
                      <Setter TargetName="Bd" Property="Background" Value="#122F4D"/>
                    </Trigger>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Focus" Property="BorderBrush" Value="#2997FF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Bd" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ScrollViewer">
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
          </Style>

          <Style TargetType="ScrollBar">
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="Width" Value="13"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ScrollBar">
                  <Grid Background="Transparent">
                    <Track x:Name="PART_Track" IsDirectionReversed="True">
                      <Track.DecreaseRepeatButton>
                        <RepeatButton x:Name="Decrease" Command="ScrollBar.PageUpCommand"
                                      Focusable="False">
                          <RepeatButton.Template>
                            <ControlTemplate TargetType="RepeatButton">
                              <Border Background="Transparent"/>
                            </ControlTemplate>
                          </RepeatButton.Template>
                        </RepeatButton>
                      </Track.DecreaseRepeatButton>
                      <Track.IncreaseRepeatButton>
                        <RepeatButton x:Name="Increase" Command="ScrollBar.PageDownCommand"
                                      Focusable="False">
                          <RepeatButton.Template>
                            <ControlTemplate TargetType="RepeatButton">
                              <Border Background="Transparent"/>
                            </ControlTemplate>
                          </RepeatButton.Template>
                        </RepeatButton>
                      </Track.IncreaseRepeatButton>
                      <Track.Thumb>
                        <Thumb>
                          <Thumb.Template>
                            <ControlTemplate TargetType="Thumb">
                              <Border x:Name="Bd" Background="#4A4A58" CornerRadius="5"
                                      Margin="2"/>
                              <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                  <Setter TargetName="Bd" Property="Background" Value="#6A6A7A"/>
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                  <Setter TargetName="Bd" Property="Background" Value="#C4C4CF"/>
                                </Trigger>
                              </ControlTemplate.Triggers>
                            </ControlTemplate>
                          </Thumb.Template>
                        </Thumb>
                      </Track.Thumb>
                    </Track>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="Orientation" Value="Horizontal">
                      <Setter TargetName="PART_Track" Property="IsDirectionReversed" Value="False"/>
                      <Setter TargetName="Decrease" Property="Command"
                              Value="{x:Static ScrollBar.PageLeftCommand}"/>
                      <Setter TargetName="Increase" Property="Command"
                              Value="{x:Static ScrollBar.PageRightCommand}"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
            <Style.Triggers>
              <Trigger Property="Orientation" Value="Horizontal">
                <Setter Property="Width" Value="Auto"/>
                <Setter Property="Height" Value="13"/>
              </Trigger>
            </Style.Triggers>
          </Style>

          <Style TargetType="Slider">
            <Setter Property="Background" Value="Transparent"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="MinHeight" Value="34"/>
            <Setter Property="Cursor" Value="Hand"/>
            <Setter Property="IsMoveToPointEnabled" Value="True"/>
            <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Slider">
                  <Grid x:Name="Root" Background="Transparent">
                    <Border Height="6" CornerRadius="3" Background="#2A2A35"
                            VerticalAlignment="Center" Margin="10,0"/>
                    <Track x:Name="PART_Track">
                      <Track.DecreaseRepeatButton>
                        <RepeatButton Command="Slider.DecreaseLarge" Focusable="False">
                          <RepeatButton.Template>
                            <ControlTemplate TargetType="RepeatButton">
                              <Border Height="6" CornerRadius="3" Background="#2997FF"
                                      VerticalAlignment="Center" Margin="10,0,0,0"/>
                            </ControlTemplate>
                          </RepeatButton.Template>
                        </RepeatButton>
                      </Track.DecreaseRepeatButton>
                      <Track.IncreaseRepeatButton>
                        <RepeatButton Command="Slider.IncreaseLarge" Focusable="False">
                          <RepeatButton.Template>
                            <ControlTemplate TargetType="RepeatButton">
                              <Border Background="Transparent"/>
                            </ControlTemplate>
                          </RepeatButton.Template>
                        </RepeatButton>
                      </Track.IncreaseRepeatButton>
                      <Track.Thumb>
                        <Thumb Width="22" Height="22" Focusable="False">
                          <Thumb.Template>
                            <ControlTemplate TargetType="Thumb">
                              <Ellipse x:Name="Knob" Fill="#FFFFFF" Stroke="#31313D"
                                       StrokeThickness="1"/>
                              <ControlTemplate.Triggers>
                                <Trigger Property="IsMouseOver" Value="True">
                                  <Setter TargetName="Knob" Property="Stroke" Value="#2997FF"/>
                                  <Setter TargetName="Knob" Property="StrokeThickness" Value="2"/>
                                </Trigger>
                                <Trigger Property="IsDragging" Value="True">
                                  <Setter TargetName="Knob" Property="Fill" Value="#C4C4CF"/>
                                </Trigger>
                              </ControlTemplate.Triggers>
                            </ControlTemplate>
                          </Thumb.Template>
                        </Thumb>
                      </Track.Thumb>
                    </Track>
                    <Border x:Name="Focus" CornerRadius="10" BorderThickness="2"
                            BorderBrush="Transparent" IsHitTestVisible="False"/>
                  </Grid>
                  <ControlTemplate.Triggers>
                    <Trigger Property="IsKeyboardFocused" Value="True">
                      <Setter TargetName="Focus" Property="BorderBrush" Value="#2997FF"/>
                    </Trigger>
                    <Trigger Property="IsEnabled" Value="False">
                      <Setter TargetName="Root" Property="Opacity" Value="0.45"/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="ToolTip">
            <Setter Property="Background" Value="#1F1F28"/>
            <Setter Property="BorderBrush" Value="#31313D"/>
            <Setter Property="BorderThickness" Value="1"/>
            <Setter Property="Foreground" Value="#FFFFFF"/>
            <Setter Property="FontSize" Value="13"/>
            <Setter Property="MaxWidth" Value="440"/>
            <Setter Property="Padding" Value="12,8"/>
            <Setter Property="HasDropShadow" Value="False"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="ToolTip">
                  <ControlTemplate.Resources>
                    <Style TargetType="TextBlock">
                      <Setter Property="TextWrapping" Value="Wrap"/>
                    </Style>
                  </ControlTemplate.Resources>
                  <Border Background="{TemplateBinding Background}"
                          BorderBrush="{TemplateBinding BorderBrush}"
                          BorderThickness="{TemplateBinding BorderThickness}"
                          CornerRadius="10" Padding="{TemplateBinding Padding}">
                    <ContentPresenter/>
                  </Border>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

          <Style TargetType="Separator">
            <Setter Property="Background" Value="#31313D"/>
            <Setter Property="Height" Value="1"/>
            <Setter Property="Margin" Value="0,10"/>
            <Setter Property="Template">
              <Setter.Value>
                <ControlTemplate TargetType="Separator">
                  <Border Background="{TemplateBinding Background}"/>
                </ControlTemplate>
              </Setter.Value>
            </Setter>
          </Style>

        </ResourceDictionary>
        """;
}
