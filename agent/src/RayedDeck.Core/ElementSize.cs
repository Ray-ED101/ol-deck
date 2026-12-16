namespace RayedDeck.Core;

/// <summary>
/// A tile element's size in the words both tile editors show and take
/// back. Since v0.7.8 the size a person sees and types is absolute
/// grid cells — the same number means the same visual size in any
/// tile — and the percent words below survive only for the legacy
/// permille scale a layout made before then still carries; no editor
/// shows a percent as an element's size any more.
///
/// Scales are permille of the element's own default size (1000 is the
/// default, 400..3000), so a percentage of that default is the one
/// number that means the same thing on the phone and the PC, whatever
/// size the tile is drawn at — and permille is exactly one decimal of
/// percent, so 1234 is 123.4% and nothing is rounded away between
/// the size bar, the custom-size fields and the stored scale. (The
/// old status line truncated to whole percents; that is gone.)
/// Measured pixels are deliberately not shown: here the only
/// rectangle to hand is a scaled preview's — the phone's picture
/// fitted to the window, or the approximation's own geometry — and
/// on the phone dp would change with the tile's grid size and
/// adaptive cuts, so either would dress a relative size up as an
/// absolute one.
///
/// Formatting and parsing are identical on the phone
/// (util/ElementSize.kt), case for case in both test suites, so the
/// two editors never disagree about an element's size.
/// </summary>
public static class ElementSize
{
    /// <summary>1234 permille as "123.4", 1200 as "120": exact, no
    /// trailing noise.</summary>
    public static string PercentText(int permille)
    {
        var tenth = permille % 10;
        return tenth == 0 ? $"{permille / 10}" : $"{permille / 10}.{tenth}";
    }

    /// <summary>"Graph · size 120% × 80.5%": which element, then width
    /// by height.</summary>
    public static string Text(string label, int scaleX, int scaleY) =>
        $"{label} · size {PercentText(scaleX)}% × {PercentText(scaleY)}%";

    /// <summary>A custom size as typed, back to permille, or null when
    /// it is not one. "123.4", "123,4" (a decimal keyboard's own
    /// separator in some locales), "120", "120." and a trailing % are
    /// all the same ask; anything with a sign, letters, a second
    /// separator, or more than the one decimal place permille can
    /// hold is refused rather than rounded or clamped behind the
    /// user's back, and so is anything outside the contract's
    /// 40..300%. The caller says so and changes nothing.</summary>
    public static int? ParsePercent(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.EndsWith('%'))
        {
            text = text[..^1].Trim();
        }

        if (text.Length == 0)
        {
            return null;
        }

        var separator = text.IndexOfAny(['.', ',']);
        var whole = separator < 0 ? text : text[..separator];
        var fraction = separator < 0 ? string.Empty : text[(separator + 1)..];
        // Digits before the separator, at most one after it, and a
        // whole part short enough that no typed number can overflow
        // its way in.
        static bool Digits(string part) => part.All(c => c is >= '0' and <= '9');
        if (whole.Length == 0 || whole.Length > 6 || !Digits(whole)
            || fraction.Length > 1 || !Digits(fraction))
        {
            return null;
        }

        var permille = int.Parse(whole) * 10
            + (fraction.Length == 0 ? 0 : fraction[0] - '0');
        return permille is >= PanelLayoutRules.MinElementScalePermille
            and <= PanelLayoutRules.MaxElementScalePermille
            ? permille
            : null;
    }

    /// <summary>625 hundredths of a cell as "6.25", 250 as "2.5", 600
    /// as "6": up to the two decimals stored, trailing noise trimmed.</summary>
    public static string CellsText(int centi)
    {
        var fraction = centi % 100;
        return fraction == 0
            ? $"{centi / 100}"
            : fraction % 10 == 0
                ? $"{centi / 100}.{fraction / 10}"
                : $"{centi / 100}.{fraction:00}";
    }

    /// <summary>"Graph · size 6.25 × 2.5 cells": which element, then
    /// its absolute outer box on the page grid.</summary>
    public static string CellsText(string label, int widthCenti, int heightCenti) =>
        $"{label} · size {CellsText(widthCenti)} × {CellsText(heightCenti)} cells";

    /// <summary>A typed width in cells, back to hundredths, or null
    /// where it is not one inside 0.10..48.00.</summary>
    public static int? ParseWidthCells(string? raw) =>
        ParseCells(raw, PanelLayoutRules.MaxElementWidthCellsCenti);

    /// <summary>A typed height in cells, back to hundredths, or null
    /// where it is not one inside 0.10..24.00.</summary>
    public static int? ParseHeightCells(string? raw) =>
        ParseCells(raw, PanelLayoutRules.MaxElementHeightCellsCenti);

    /// <summary>"6.25", "6,25" (a decimal keyboard's own separator in
    /// some locales), "6", "6." and a trailing "cells" are the same
    /// ask; a sign, letters, a second separator or more than the two
    /// decimal places hundredths can hold is refused rather than
    /// rounded, and so is anything outside the bound — typed input is
    /// never silently clamped. The caller says so and changes
    /// nothing.</summary>
    public static int? ParseCells(string? raw, int maximumCenti)
    {
        var text = (raw ?? string.Empty).Trim();
        foreach (var word in new[] { "cells", "cell" })
        {
            if (text.EndsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^word.Length].Trim();
                break;
            }
        }

        if (text.Length == 0)
        {
            return null;
        }

        var separator = text.IndexOfAny(['.', ',']);
        var whole = separator < 0 ? text : text[..separator];
        var fraction = separator < 0 ? string.Empty : text[(separator + 1)..];
        static bool Digits(string part) => part.All(c => c is >= '0' and <= '9');
        if (whole.Length == 0 || whole.Length > 6 || !Digits(whole)
            || fraction.Length > 2 || !Digits(fraction))
        {
            return null;
        }

        var centi = int.Parse(whole) * 100
            + (fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(2, '0')));
        return centi >= PanelLayoutRules.MinElementCellsCenti && centi <= maximumCenti
            ? centi
            : null;
    }

    /// <summary>A measured element's size in cells, from bounds in
    /// permille of its tile and the tile's own cells on that axis:
    /// half of a 12-cell tile is 6.00 cells, whichever tile it is.
    /// This is how a default or legacy element's current size is
    /// shown — the phone's measured bounds where its picture landed,
    /// the approximation's own where it has not — rounded to the
    /// hundredth stored and kept inside the stored bound, so a size
    /// shown is a size the fields can take back.</summary>
    public static int CellsCentiFromTilePermille(
        double boundsPermille, int tileCells, int maximumCenti) =>
        Math.Clamp(
            (int)Math.Round(boundsPermille * tileCells / 10.0),
            PanelLayoutRules.MinElementCellsCenti, maximumCenti);

    /// <summary>The same conversion from drawn lengths: an element's
    /// length over its tile's, on one axis, in the tile's cells. A
    /// drag's corner and a preview's rectangle both arrive this way,
    /// and a tile drawn at no size at all answers the minimum rather
    /// than dividing by it.</summary>
    public static int CellsCentiFromDrawn(
        double elementLength, double tileLength, int tileCells, int maximumCenti) =>
        tileLength > 0
            ? CellsCentiFromTilePermille(
                elementLength / tileLength * 1000.0, tileCells, maximumCenti)
            : PanelLayoutRules.MinElementCellsCenti;
}
