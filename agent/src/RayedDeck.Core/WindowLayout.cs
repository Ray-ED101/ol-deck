namespace RayedDeck.Core;

/// <summary>
/// Window sizing in device-independent units, pure so the cutoff rules
/// are tested where WPF itself cannot run. WPF units already absorb
/// display scaling — a 1920-pixel screen is 1920 units at 100%, 1536 at
/// 125%, 1280 at 150% and 960 at 200% — so these rules only have to
/// answer for the work area they are handed, at any scaling.
/// </summary>
public static class WindowLayout
{
    public const double MinimumEditorWidth = 1024;
    public const double MinimumEditorHeight = 640;

    /// <summary>The two editor splitters together.</summary>
    public const double EditorSplitterWidth = 16;

    /// <summary>
    /// A window's opening size and minimums, clamped to the work area.
    /// The minimums give way too: a minimum larger than a small or
    /// heavily scaled display would be the cutoff all over again, so on
    /// such a display the content scrolls instead.
    /// </summary>
    public static (double Width, double Height, double MinWidth, double MinHeight) Fit(
        double workWidth, double workHeight,
        double width, double height, double minWidth, double minHeight)
    {
        var minW = Math.Max(1, Math.Min(minWidth, workWidth));
        var minH = Math.Max(1, Math.Min(minHeight, workHeight));
        return (
            Math.Clamp(width, minW, Math.Max(minW, workWidth)),
            Math.Clamp(height, minH, Math.Max(minH, workHeight)),
            minW, minH);
    }

    /// <summary>
    /// The editor's three columns for a real window width, always adding
    /// up to that width less the splitters, so no column can be pushed
    /// off the edge. Roomy windows keep the comfortable library and
    /// inspector and give the rest to the phone; narrow ones take from
    /// the inspector first, then the library, each to a floor its fields
    /// still fit in; a window narrower than every floor together scales
    /// all three down in proportion rather than clipping the last one.
    /// </summary>
    public static (double Library, double Canvas, double Inspector) EditorColumns(
        double width)
    {
        var available = Math.Max(3, width - EditorSplitterWidth);
        double library = 284, inspector = 344;
        var shortfall = 360 - (available - library - inspector);
        if (shortfall > 0)
        {
            var fromInspector = Math.Min(shortfall, inspector - 240);
            inspector -= fromInspector;
            shortfall -= fromInspector;
            library -= Math.Min(Math.Max(0, shortfall), library - 210);
        }

        var canvas = available - library - inspector;
        if (canvas < 160)
        {
            // Below every floor together: proportion, never overflow.
            var total = library + 160 + inspector;
            library = available * library / total;
            inspector = available * inspector / total;
            canvas = available - library - inspector;
        }

        return (library, canvas, inspector);
    }
}
