namespace RayedDeck.Core;

/// <summary>
/// The editor's shared measurements, pure so the screenshot lessons
/// are tested where WinUI cannot run. A 999-unit corner radius is not
/// a pill in WinUI: on the real PC the page selector, tabs and chips
/// came out as ellipses, their ends curved across the whole control.
/// Every control here is a rounded rectangle in the 8–12 range, and a
/// shape nested in a padded one takes the outer radius less that
/// padding, so the two curves stay parallel instead of the inner one
/// bulging. Spacing is one scale: 4 and 8 inside a group, 20 and 24
/// between groups.
/// </summary>
public static class EditorDesign
{
    public const double ControlRadius = 10;
    public const double ChipRadius = 10;
    public const double SegmentedRadius = 12;
    public const double SegmentedPadding = 4;
    public const double CardRadius = 12;
    public const double PanelRadius = 16;
    public const double DialogRadius = 12;

    public const double SpaceTight = 4;
    public const double Space = 8;
    public const double SpaceGroup = 20;
    public const double SpaceSection = 24;

    /// <summary>The radius a shape nested <paramref name="padding"/>
    /// inside another wears: outer less padding, never below zero.</summary>
    public static double NestedRadius(double outer, double padding) =>
        Math.Max(0, outer - Math.Max(0, padding));

    /// <summary>A segmented choice inside its padded track.</summary>
    public static double SegmentedItemRadius =>
        NestedRadius(SegmentedRadius, SegmentedPadding);

    /// <summary>
    /// The words on a filled accent: near-black or white, whichever
    /// really contrasts more with the deck's own accent. The editor's
    /// Save and Edit buttons wear that accent now, not a fixed blue,
    /// and a deck can be purple, white or any custom colour — white
    /// words on the screenshot's purple are about 3:1, near-black
    /// about twice that, and a white accent needs black outright.
    /// An unusable colour answers white, the old blue's words.
    /// </summary>
    public static string OnAccent(string? accent)
    {
        if (PanelConfigRules.Rgb(accent) is not { } rgb)
        {
            return "#FFFFFF";
        }

        var luminance = Luminance(rgb.R, rgb.G, rgb.B);
        var onWhite = 1.05 / (luminance + 0.05);
        var onBlack = (luminance + 0.05) / 0.05;
        return onBlack >= onWhite ? "#000000" : "#FFFFFF";
    }

    /// <summary>WCAG contrast between two #RRGGBB colours, 1 where
    /// either is not a colour. For the tests that keep accent words
    /// readable, and nothing the wire carries.</summary>
    public static double Contrast(string? first, string? second)
    {
        if (PanelConfigRules.Rgb(first) is not { } a
            || PanelConfigRules.Rgb(second) is not { } b)
        {
            return 1;
        }

        var (high, low) = (Luminance(a.R, a.G, a.B), Luminance(b.R, b.G, b.B));
        if (high < low)
        {
            (high, low) = (low, high);
        }

        return (high + 0.05) / (low + 0.05);
    }

    private static double Luminance(int r, int g, int b)
    {
        static double Channel(int value)
        {
            var share = value / 255.0;
            return share <= 0.04045
                ? share / 12.92
                : Math.Pow((share + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    /// <summary>
    /// HSV to RGB, for the editor's own colour wheel. The native
    /// WinUI ColorPicker inside a ContentDialog crashed the app
    /// outright on the real Windows 10 PC (no exception line, no
    /// agent-stopped -- an abrupt native/template failure), so the
    /// wheel is basic shapes and this arithmetic instead. Hue is
    /// degrees (any turn of it), saturation and value 0-1, all
    /// clamped, so a pointer outside the wheel is still a colour.
    /// </summary>
    public static (int R, int G, int B) HsvToRgb(double hue, double saturation, double value)
    {
        var h = ((hue % 360) + 360) % 360;
        var sat = Math.Clamp(saturation, 0, 1);
        var v = Math.Clamp(value, 0, 1);
        var c = v * sat;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static int Channel(double channel) =>
            (int)Math.Clamp(Math.Round(channel * 255), 0, 255);
        return (Channel(r + m), Channel(g + m), Channel(b + m));
    }

    /// <summary>RGB (0-255) to HSV: hue degrees, saturation and
    /// value 0-1. A grey has no hue and answers zero, which puts
    /// the wheel's mark at its centre rather than nowhere.</summary>
    public static (double Hue, double Saturation, double Value) RgbToHsv(int r, int g, int b)
    {
        double red = Math.Clamp(r, 0, 255) / 255.0;
        double green = Math.Clamp(g, 0, 255) / 255.0;
        double blue = Math.Clamp(b, 0, 255) / 255.0;
        var max = Math.Max(red, Math.Max(green, blue));
        var min = Math.Min(red, Math.Min(green, blue));
        var delta = max - min;
        var hue = delta == 0
            ? 0
            : max == red
                ? 60 * (((green - blue) / delta) % 6)
                : max == green
                    ? 60 * ((blue - red) / delta + 2)
                    : 60 * ((red - green) / delta + 4);
        return (((hue % 360) + 360) % 360, max == 0 ? 0 : delta / max, max);
    }
}
