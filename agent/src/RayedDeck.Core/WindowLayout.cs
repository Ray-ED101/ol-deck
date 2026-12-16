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

    /// <summary>The two editor splitters together (eight units of
    /// grip each; the line between panels is surface contrast, not
    /// a drawn divider).</summary>
    public const double EditorSplitterWidth = 16;

    // The 2026-12-16 screenshot, measured (1408x853, one unit per
    // pixel): an 85-unit navigation rail, a 232 library, a 280
    // inspector and 16 of splitters left a 793 canvas column, 773
    // inside its padding, and a 755x324 phone for a 2520x1080
    // panel -- width-bound, with the rest of the column empty.
    // The user's correction the same evening: that ratio is
    // perfect even with the top and bottom gap, so the phone's
    // size is kept exactly -- rail, columns, splitters and canvas
    // padding all as they were. These constants only name the
    // numbers the window and the tests share.
    public const double EditorLibraryWidth = 232;
    public const double EditorInspectorWidth = 280;
    public const double EditorLibraryFloor = 210;
    public const double EditorInspectorFloor = 240;
    public const double EditorCanvasPadding = 10;

    /// <summary>What an inspector row may really use: the panel's
    /// 12+4 padding and a 14-unit scrollbar lane come off first.
    /// The screenshot's colour row (42 + an auto button + 92) never
    /// asked this, which is why its hex box ran off the window.</summary>
    public static double EditorInspectorContent(double inspector) =>
        Math.Max(0, inspector - 16 - 14);

    // One colour row, fixed pieces named: swatch, gap, the wheel
    // button taking what is left, gap, hex. At the chosen inspector
    // the content is 250 and the wheel gets 132; at the floor the
    // content is 210 and the wheel still gets 92, enough for its
    // short label. Nothing is Auto, so nothing can push the hex out.
    public const double EditorSwatchWidth = 30;
    public const double EditorHexWidth = 76;
    public const double EditorRowGap = 6;

    public static double EditorWheelWidth(double inspector) =>
        EditorInspectorContent(inspector)
        - EditorSwatchWidth - EditorHexWidth - EditorRowGap * 2;

    /// <summary>One of the four X/Y/W/H fields: the content less
    /// three gaps, in four. 58 units at the chosen inspector, 48 at
    /// the floor -- a two-digit cell count at 13 units needs ~30.</summary>
    public static double EditorRectFieldWidth(double inspector) =>
        (EditorInspectorContent(inspector) - EditorRowGap * 3) / 4;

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
        double library = EditorLibraryWidth, inspector = EditorInspectorWidth;
        var shortfall = 360 - (available - library - inspector);
        if (shortfall > 0)
        {
            var fromInspector = Math.Min(shortfall, inspector - EditorInspectorFloor);
            inspector -= fromInspector;
            shortfall -= fromInspector;
            library -= Math.Min(Math.Max(0, shortfall), library - EditorLibraryFloor);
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

    // The editor's left column, in the units its controls are built
    // at. v0.7.5's real-PC verdict is why these are numbers here and
    // not whatever the controls happened to ask for: wrapping page
    // buttons, page tools, category chips and a help paragraph were
    // all Auto rows, so the one Star row — the tile library itself —
    // was left a sliver. The pages live over the canvas now (a
    // segmented row that scrolls sideways however many there are),
    // the help is one short line in the inspector, and what is left
    // here is a search box, the category chips and the Add button,
    // so the library's share is a tested number at the minimum
    // window and at the size the screenshots were taken at.
    public const double EditorSearchHeight = 48;
    public const double EditorCategoryRowHeight = 36;
    public const double EditorAddButtonHeight = 54;

    /// <summary>What the tile library's scroll list gets of the left
    /// column's height: everything the fixed rows above and below it
    /// do not take, never below nothing. The six categories are a
    /// fixed three-by-two grid, so their rows are two at every
    /// width -- never the screenshot's three wrapping rows.</summary>
    public static double EditorLibraryHeight(double columnHeight, int categoryRows) =>
        Math.Max(0, columnHeight
            - EditorSearchHeight
            - EditorCategoryRowHeight * Math.Clamp(categoryRows, 1, 6)
            - EditorAddButtonHeight);

    /// <summary>The generic landscape aspect when the phone has not
    /// reported its size: a modern phone's, labelled as unknown in the
    /// editor rather than passed off as this phone's.</summary>
    public const double FallbackPhoneAspect = 2.1;

    /// <summary>
    /// The phone on the editor canvas: the synced phone's own aspect
    /// (its landscape viewport pixels), scaled to fit the room there
    /// is, with the header a share of its height. The 48 by 24 grid
    /// fills what the header and padding leave, so cells are the shape
    /// they are on that phone — not forced square, which was a generic
    /// phone however the real one was proportioned. An unknown or
    /// invalid phone is the fallback aspect. The aspect is clamped to
    /// what a landscape panel can be, so a strange report cannot make
    /// a sliver of a canvas.
    /// </summary>
    public static (double Width, double Height, double Header) PhoneCanvas(
        double availableWidth, double availableHeight, PhoneDimensions? phone)
    {
        var valid = PanelConfigRules.ValidPhone(phone);
        var aspect = valid is null
            ? FallbackPhoneAspect
            : Math.Clamp((double)valid.WidthPx / valid.HeightPx, 1.2, 3.0);
        var width = Math.Max(80, Math.Min(availableWidth, availableHeight * aspect));
        var height = width / aspect;
        if (height > availableHeight)
        {
            height = Math.Max(60, availableHeight);
            width = height * aspect;
        }

        return (width, height, Math.Clamp(height * 0.10, 30, 58));
    }
    /// <summary>The room the phone's bezel needs past its screen, and
    /// the size label under it.</summary>
    public const double PhoneBezel = 5;
    public const double PhoneLabelHeight = 24;
    public const double PhoneCanvasMargin = 4;

    /// <summary>
    /// The phone placed on a canvas of a real size: as large as the
    /// canvas holds at the phone's own aspect, bezel and size label
    /// included, centred in what is left. Width is the binding side
    /// at ordinary sizes — a 2.33:1 phone in a tall column — so the
    /// margins are the bezel and four units, not a frame of empty
    /// dots; the label is reserved under it, so neither phone nor
    /// label can be cut off at the screenshot size or the minimum.
    /// A canvas too small for even that shrinks the phone rather
    /// than overflowing it.
    /// </summary>
    public static (double X, double Y, double Width, double Height, double Header)
        PhonePlacement(double canvasWidth, double canvasHeight, PhoneDimensions? phone)
    {
        var availableWidth = Math.Max(40,
            canvasWidth - (PhoneCanvasMargin + PhoneBezel) * 2);
        var availableHeight = Math.Max(30,
            canvasHeight - PhoneLabelHeight - (PhoneCanvasMargin + PhoneBezel) * 2);
        var (width, height, header) = PhoneCanvas(availableWidth, availableHeight, phone);
        // PhoneCanvas floors a tiny phone; a canvas smaller than the
        // floor still gets a phone that fits it, aspect kept.
        if (width > availableWidth || height > availableHeight)
        {
            var scale = Math.Min(availableWidth / width, availableHeight / height);
            width *= scale;
            height *= scale;
            header = Math.Clamp(height * 0.10, 12, 58);
        }

        return (
            Math.Max(PhoneCanvasMargin + PhoneBezel, (canvasWidth - width) / 2),
            Math.Max(PhoneCanvasMargin + PhoneBezel,
                (canvasHeight - PhoneLabelHeight - height) / 2),
            width, height, header);
    }

    /// <summary>
    /// A library tile's preview box: the inspector's whole content
    /// width, its height from the tile's real aspect, capped only
    /// for a tile taller than the column can show (which then
    /// narrows, aspect kept). Cells are not square: on the
    /// screenshot's 2520x1080 phone the canvas grid (phone less
    /// 16-unit padding, a tenth of its height of header, 48 by 24)
    /// makes a cell about 1.29 times wider than tall. The old
    /// preview multiplied the cell aspect by 1.55 and capped the
    /// box in a fixed 176-unit canvas, which is why Now playing
    /// (25x11) came out 248x70 and Storage (18x11) 248x98 --
    /// squished thin, fonts at the renderer's floor. At the
    /// inspector's 250 content they are 250x85 and 250x118, the
    /// shape they will have on the phone; a wide tile is still a
    /// wide tile, but nothing is distorted or cut off.
    /// </summary>
    public static (double Width, double Height) TilePreviewSize(
        double contentWidth, int cellsWide, int cellsTall, PhoneDimensions? phone)
    {
        // The cell's own aspect, from a reference phone 900 wide at
        // this phone's aspect, through the same padding and header
        // the canvas draws (16 a side, header a tenth of the height,
        // 0.7 of the padding under the grid).
        var valid = PanelConfigRules.ValidPhone(phone);
        var aspect = valid is null
            ? FallbackPhoneAspect
            : Math.Clamp((double)valid.WidthPx / valid.HeightPx, 1.2, 3.0);
        var phoneHeight = 900 / aspect;
        var gridWidth = 900 - 32;
        var gridHeight = phoneHeight
            - Math.Clamp(phoneHeight * 0.10, 30, 58) - 16 * 0.7;
        var cellAspect = gridWidth / PanelLayoutRules.Columns
            / (gridHeight / PanelLayoutRules.Rows);
        var tileAspect = Math.Max(1, cellsWide) * cellAspect / Math.Max(1, cellsTall);
        var width = Math.Max(40, contentWidth);
        var height = width / tileAspect;
        const double tallest = 260;
        if (height > tallest)
        {
            height = tallest;
            width = height * tileAspect;
        }

        return (width, height);
    }
}
