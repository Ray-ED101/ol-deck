namespace RayedDeck.Core;

/// <summary>
/// The X/Y contract both editors speak, pure so the PC and the phone
/// cannot disagree about what a typed coordinate means.
///
/// A tile's X and Y are its top-left corner in whole cells of the
/// 48 by 24 page, X across and Y down, both counted from zero — the
/// stored column and row under the names a person types. A typed
/// place is applied exactly or not at all, like a typed size: whole
/// cells, the whole tile on the page, touching nobody (edge contact
/// included). Trading places stays the drag's job, because a typed
/// coordinate that silently moved other cards would not be the exact
/// ask it looks like; an overlap is refused with that said.
///
/// An element's X and Y are its top-left corner in decimal layout
/// cells from its tile's own top-left, two decimals, negative where
/// an element hangs partly out of its tile the way a drag already
/// allows. Storage does not change: the element still carries a
/// permille offset from its default place, so these conversions need
/// that default place — the phone's measured bounds where its picture
/// landed, the approximation's own where it has not, labelled as
/// such by the editor showing them. Permille of a tile is coarser
/// than a hundredth of a cell in a wide tile (one permille of a
/// 32-cell tile is 0.032 cells), so a typed coordinate lands on the
/// nearest permille and the readout then shows where it really is,
/// never the words that were typed dressed up as the result. The
/// stored offset bound (±900 permille) is the real limit, and a
/// coordinate past it is refused rather than clamped.
/// </summary>
public static class EditorCoordinates
{
    /// <summary>A typed tile place, exact or refused with the reason.
    /// The tile keeps its size; nothing else on the page moves.</summary>
    public static TileSizeResult ApplyTilePosition(
        PageLayout layout, string id, string xText, string yText)
    {
        if (layout.Tile(id) is not { } tile)
        {
            return new TileSizeResult(null, "That tile is no longer on this page.");
        }

        if (WholeCells(xText) is not { } x || WholeCells(yText) is not { } y)
        {
            return new TileSizeResult(
                null, "Enter whole numbers for X and Y, in grid cells.");
        }

        var rect = tile.Rect with { Column = x, Row = y };
        if (!rect.InsideGrid)
        {
            return new TileSizeResult(null,
                $"That place runs past the edge of the {PanelLayoutRules.Columns} "
                + $"× {PanelLayoutRules.Rows} page: this tile is {tile.Rect.Width} "
                + $"× {tile.Rect.Height} cells, so X is 0–"
                + $"{PanelLayoutRules.Columns - tile.Rect.Width} and Y is 0–"
                + $"{PanelLayoutRules.Rows - tile.Rect.Height}.");
        }

        return layout.Tiles.Any(t => t.Id != id && t.Rect.Overlaps(rect))
            ? new TileSizeResult(null,
                "That place would overlap a neighbouring tile. "
                + "Drag the tile to trade places, or move the neighbour first.")
            : new TileSizeResult(new PageLayout(
                layout.Tiles.Select(t => t.Id == id ? tile with { Rect = rect } : t)
                    .ToList()));
    }

    /// <summary>
    /// A typed place and size together, exact or refused whole: the
    /// inspector's one Apply. Judged as the final rectangle, never
    /// as a move followed by a resize -- a tile shrunk and moved in
    /// one ask can fit where the move alone, at the old size, would
    /// have overlapped, and a refusal changes nothing at all.
    /// </summary>
    public static TileSizeResult ApplyTileRect(
        PageLayout layout, string id,
        string xText, string yText, string widthText, string heightText)
    {
        if (layout.Tile(id) is not { } tile)
        {
            return new TileSizeResult(null, "That tile is no longer on this page.");
        }

        if (WholeCells(xText) is not { } x || WholeCells(yText) is not { } y
            || WholeCells(widthText) is not { } width
            || WholeCells(heightText) is not { } height)
        {
            return new TileSizeResult(
                null, "Enter whole numbers for X, Y, width and height, in grid cells.");
        }

        var limits = PanelLayoutRules.Limits(tile.Kind);
        if (width < limits.MinWidth || height < limits.MinHeight)
        {
            return new TileSizeResult(null,
                $"Too small — this tile needs at least {limits.MinWidth} × {limits.MinHeight} cells.");
        }

        var rect = new GridRect(x, y, width, height);
        if (width > limits.MaxWidth || height > limits.MaxHeight || !rect.InsideGrid)
        {
            return new TileSizeResult(null,
                $"That runs past the edge of the {PanelLayoutRules.Columns} "
                + $"× {PanelLayoutRules.Rows} page.");
        }

        return layout.Tiles.Any(t => t.Id != id && t.Rect.Overlaps(rect))
            ? new TileSizeResult(null,
                "That would overlap a neighbouring tile. "
                + "Drag the tile to trade places, or move the neighbour first.")
            : new TileSizeResult(new PageLayout(
                layout.Tiles.Select(t => t.Id == id ? tile with { Rect = rect } : t)
                    .ToList()));
    }

    // Plain digits, spaces forgiven, a field full of digits held far
    // past the page rather than overflowing: the typed-size rule.
    private static int? WholeCells(string? text)
    {
        var digits = (text ?? string.Empty).Trim();
        if (digits.Length == 0 || digits.Any(c => c is < '0' or > '9'))
        {
            return null;
        }

        var value = 0;
        foreach (var digit in digits)
        {
            value = Math.Min(1000, value * 10 + (digit - '0'));
        }

        return value;
    }

    /// <summary>Hundredths of a cell as the editors always show a
    /// coordinate: two decimals, sign and all — "1.20", "-0.50", "0.00"
    /// — so a readout never changes shape while it is dragged.</summary>
    public static string CoordinateText(int centi) =>
        $"{(centi < 0 ? "-" : string.Empty)}{Math.Abs(centi) / 100}.{Math.Abs(centi) % 100:00}";

    /// <summary>A typed element coordinate in hundredths of a cell, or
    /// null where it is not one: an optional sign, digits, at most the
    /// two decimals shown, a decimal comma forgiven, and inside the
    /// page's own span on that axis either way. Whether the stored
    /// offset can reach it is <see cref="OffsetPermilleFor"/>'s answer,
    /// because that depends on where the element starts.</summary>
    public static int? ParseCoordinate(string? raw, int pageCells)
    {
        var text = (raw ?? string.Empty).Trim();
        var sign = 1;
        if (text.StartsWith('-') || text.StartsWith('+'))
        {
            sign = text[0] == '-' ? -1 : 1;
            text = text[1..].Trim();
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

        var centi = sign * (int.Parse(whole) * 100
            + (fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(2, '0'))));
        return Math.Abs(centi) <= pageCells * 100 ? centi : null;
    }

    /// <summary>Where an element's top-left is, in hundredths of a
    /// layout cell from the tile's top-left, from drawn lengths on one
    /// axis: its distance from the tile's edge over the tile's drawn
    /// length, in the tile's cells. Rounded to the hundredth shown;
    /// a tile drawn at no size answers zero rather than dividing by
    /// it.</summary>
    public static int CoordinateCentiFromDrawn(
        double distance, double tileLength, int tileCells) =>
        tileLength > 0 && tileCells > 0
            ? (int)Math.Round(distance / tileLength * tileCells * 100.0)
            : 0;

    /// <summary>
    /// The stored permille offset that puts an element's top-left at
    /// a typed coordinate, given where its default place is in
    /// permille of the tile on that axis, or null where the stored
    /// ±900 permille cannot reach it. Nearest permille, said plainly
    /// in the class words: the readout after applying is the truth.
    /// </summary>
    public static int? OffsetPermilleFor(
        int coordinateCenti, double defaultPermille, int tileCells)
    {
        if (tileCells <= 0)
        {
            return null;
        }

        var targetPermille = coordinateCenti * 10.0 / tileCells;
        var offset = (int)Math.Round(targetPermille - defaultPermille);
        return offset is >= -PanelLayoutRules.MaxElementOffsetPermille
            and <= PanelLayoutRules.MaxElementOffsetPermille
            ? offset
            : null;
    }

    /// <summary>Whether a library entry answers a search: every word
    /// typed must be in its title, detail or section, case aside, so
    /// "cpu graph" narrows instead of widening. No words is no
    /// search, and everything answers it.</summary>
    public static bool MatchesSearch(string? query, params string?[] fields)
    {
        var words = (query ?? string.Empty).Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var haystack = string.Join(' ', fields.Where(f => !string.IsNullOrEmpty(f)));
        return words.All(word =>
            haystack.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
