namespace RayedDeck.Core;

/// <summary>What a drag would do, decided before anything moves.</summary>
public enum MoveKind
{
    Invalid,
    Moved,
    Swapped,
}

/// <summary>
/// One drag's outcome. <see cref="Layout"/> is the page as it would be,
/// for a move or a swap, and null for a refusal. A swap names every tile
/// the dragged one traded with in <see cref="ClusterIds"/>, in reading
/// order — one for an ordinary swap, several when a big tile swapped
/// with a cluster of small ones — and <see cref="OtherId"/> stays the
/// first of them, as it always has. <see cref="Reflowed"/> is true only
/// for the one bounded exception to "nothing else moves": a contiguous
/// row or column band whose cards between the two shifted to make the
/// trade fit.
/// </summary>
public sealed record MoveResult(
    MoveKind Kind, PageLayout? Layout, string? OtherId = null, bool Reflowed = false)
{
    public IReadOnlyList<string> ClusterIds { get; init; } = [];

    public static MoveResult Invalid { get; } = new(MoveKind.Invalid, null);
}

/// <summary>What a typed tile size would do, decided before anything
/// changes: the page as it would be, or no page and the plain reason
/// the layout was left exactly as it was.</summary>
public sealed record TileSizeResult(PageLayout? Layout, string? Message = null);

/// <summary>
/// The editor's geometry, the phone's engine mirrored rule for rule —
/// the two-card placement search and the one band reflow included — so a
/// drag means the same thing under a mouse as under a finger, refuses the
/// same swaps, and keeps every card's own size. The comments follow the
/// phone's, because the reasoning is the same reasoning.
/// </summary>
public static class PanelLayoutEngine
{
    /// <summary>
    /// Move or swap, and a card's shape is its own.
    ///
    /// Into empty cells is a move. Onto another tile is a swap in which
    /// each card keeps exactly its width and height — the shapes visibly
    /// trade places, never the contents inside fixed rectangles. The
    /// target is the tile the drag covers most, once the cover reaches
    /// half of the smaller card, so a wide card can be dropped on a narrow
    /// one at the edge (its centre could never get there) and a glancing
    /// overlap is still just a snap-back.
    ///
    /// The search is deliberately small and deterministic. A big card
    /// dropped over several smaller ones can trade with the whole cluster:
    /// the small cards take its old rectangle, in their own arrangement
    /// where that fits, and it takes their place, nobody outside the
    /// cluster touched. Otherwise the two cards alone: every placement of
    /// the dragged card that lands in the target's old area, and of the
    /// target in the dragged card's, that touches nobody else, nearest
    /// the area it is trading into. If the two alone cannot, the one clean
    /// exception is a contiguous band: cards sharing a row and height, or
    /// a column and width, with no gaps between the two, trade order and
    /// repack in the same span.
    ///
    /// One ordering point, on purpose. A drag the band already handled
    /// before cluster swaps existed still reflows: Media dragged across
    /// the shipped bottom row covers both Shortcuts and Volume whole, so a
    /// cluster tried first would quietly change a trade the editor has
    /// always made one way (Volume, then Shortcuts, then Media) into
    /// another. So the order is an empty move, then that reflow where the
    /// two cards alone could not fit and the band could, then the cluster,
    /// then the two cards, then refusal. Anything else is invalid: no push
    /// cascade, no compaction, no resizing in secret, and empty space is
    /// preserved.
    /// </summary>
    public static MoveResult MoveTile(PageLayout layout, string id, GridRect proposed)
    {
        if (layout.Tile(id) is not { } tile)
        {
            return MoveResult.Invalid;
        }

        var target = proposed with { Width = tile.Rect.Width, Height = tile.Rect.Height };
        if (!target.InsideGrid)
        {
            return MoveResult.Invalid;
        }

        if (target == tile.Rect)
        {
            return new MoveResult(MoveKind.Moved, layout);
        }

        var hit = layout.Tiles.Where(t => t.Id != id && t.Rect.Overlaps(target)).ToList();
        if (hit.Count == 0)
        {
            return new MoveResult(MoveKind.Moved, Replace(layout, tile with { Rect = target }));
        }

        // No single target is not the end of it: a glancing cover of one
        // huge neighbour can outscore the small tiles a cluster is made
        // of, so the cluster is asked either way.
        var other = SwapTarget(target, hit);
        var two = other is null ? null : TwoCardSwap(layout, tile, other);
        if (other is not null && two is null
            && BandReflow(layout, tile, other) is { } reflowed)
        {
            return new MoveResult(MoveKind.Swapped, reflowed, other.Id, Reflowed: true)
            {
                ClusterIds = [other.Id],
            };
        }

        if (ClusterSwap(layout, tile, target, hit) is { } cluster)
        {
            return new MoveResult(MoveKind.Swapped, cluster.Layout, cluster.ClusterIds[0])
            {
                ClusterIds = cluster.ClusterIds,
            };
        }

        return other is not null && two is not null
            ? new MoveResult(MoveKind.Swapped, two, other.Id) { ClusterIds = [other.Id] }
            : MoveResult.Invalid;
    }

    /// <summary>
    /// One big tile traded with several small ones, or null.
    ///
    /// The cluster is what the drag plainly means: every tile the proposed
    /// rectangle covers at least half of, each strictly smaller than the
    /// dragged tile, at least two of them. A neighbour only glancingly
    /// covered is not swallowed, and neither is a tile the dragged one's
    /// own size or bigger — that is an ordinary swap's business. So the
    /// drag has to cover at least half of each small tile it wants; a
    /// cluster spread wider than that reach is refused rather than guessed
    /// at.
    ///
    /// The small tiles must fit entirely inside the dragged tile's old
    /// rectangle, at their exact sizes: first as a rigid group, their
    /// relative arrangement and the gaps in it preserved, the group's
    /// bounding box aligned to the old rectangle's top-left, when the box
    /// fits; otherwise a deterministic backtracking pack, tiles in reading
    /// order and positions in reading order, so the same drag always lands
    /// the same way on the phone and the PC. The big tile then takes a
    /// placement of its exact size that overlaps the cluster's bounding
    /// box — the place it is trading into — touches nobody outside the
    /// cluster and does not overlap the small tiles' new rectangles,
    /// nearest that box by the same placement cost an ordinary swap uses.
    /// No fit on either side is no cluster swap: nothing is pushed, shrunk
    /// or moved in secret to make one.
    /// </summary>
    private static (PageLayout Layout, List<string> ClusterIds)? ClusterSwap(
        PageLayout layout, PanelTile tile, GridRect proposed, List<PanelTile> hit)
    {
        var cluster = hit
            .Where(t => Area(t.Rect) < Area(tile.Rect)
                && OverlapArea(proposed, t.Rect) * 2 >= Area(t.Rect))
            .OrderBy(t => t.Rect.Row)
            .ThenBy(t => t.Rect.Column)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList();
        if (cluster.Count < 2)
        {
            return null;
        }

        var left = cluster.Min(t => t.Rect.Column);
        var top = cluster.Min(t => t.Rect.Row);
        var box = new GridRect(
            left,
            top,
            cluster.Max(t => t.Rect.Right) - left,
            cluster.Max(t => t.Rect.Bottom) - top);
        var old = tile.Rect;
        Dictionary<string, GridRect>? smalls;
        if (box.Width <= old.Width && box.Height <= old.Height)
        {
            smalls = cluster.ToDictionary(
                small => small.Id,
                small => small.Rect with
                {
                    Column = old.Column + small.Rect.Column - box.Column,
                    Row = old.Row + small.Rect.Row - box.Row,
                },
                StringComparer.Ordinal);
        }
        else
        {
            smalls = PackCluster(cluster, old);
        }

        if (smalls is null)
        {
            return null;
        }

        var rest = layout.Tiles
            .Where(t => t.Id != tile.Id && !smalls.ContainsKey(t.Id)).ToList();
        var places = Placements(old, box, rest)
            .Where(place => smalls.Values.All(small => !small.Overlaps(place.Rect)))
            .ToList();
        if (places.Count == 0)
        {
            return null;
        }

        var rect = places[0].Rect;
        var next = new PageLayout(layout.Tiles.Select(t => t.Id == tile.Id
            ? t with { Rect = rect }
            : smalls.TryGetValue(t.Id, out var small) ? t with { Rect = small } : t).ToList());
        return (next, cluster.Select(t => t.Id).ToList());
    }

    /// <summary>The cluster packed inside <paramref name="old"/> by
    /// backtracking, or null: tiles in the reading order they arrived in,
    /// each tried at every cell of the old rectangle in reading order, so a
    /// greedy first fit that strands a later tile is undone and the next
    /// arrangement tried. An area the old rectangle cannot hold is refused
    /// before the search starts, which with the kinds' minimum sizes keeps
    /// a drag preview cheap.</summary>
    private static Dictionary<string, GridRect>? PackCluster(
        List<PanelTile> cluster, GridRect old)
    {
        if (cluster.Sum(t => Area(t.Rect)) > Area(old))
        {
            return null;
        }

        var placed = new List<(string Id, GridRect Rect)>();
        bool Place(int index)
        {
            if (index == cluster.Count)
            {
                return true;
            }

            var small = cluster[index];
            for (var row = old.Row; row <= old.Bottom - small.Rect.Height; row++)
            {
                for (var column = old.Column; column <= old.Right - small.Rect.Width; column++)
                {
                    var rect = new GridRect(column, row, small.Rect.Width, small.Rect.Height);
                    if (placed.All(p => !p.Rect.Overlaps(rect)))
                    {
                        placed.Add((small.Id, rect));
                        if (Place(index + 1))
                        {
                            return true;
                        }

                        placed.RemoveAt(placed.Count - 1);
                    }
                }
            }

            return false;
        }

        return Place(0)
            ? placed.ToDictionary(p => p.Id, p => p.Rect, StringComparer.Ordinal)
            : null;
    }

    private static int Area(GridRect rect) => rect.Width * rect.Height;

    /// <summary>The tile a drag is dropping on: the greatest covered area,
    /// at least half of the smaller card, ties settled in reading order so
    /// the same drag always means the same tile.</summary>
    private static PanelTile? SwapTarget(GridRect proposed, List<PanelTile> hit)
    {
        var best = hit
            .OrderByDescending(tile => OverlapArea(proposed, tile.Rect))
            .ThenBy(tile => tile.Rect.Row)
            .ThenBy(tile => tile.Rect.Column)
            .ThenBy(tile => tile.Id, StringComparer.Ordinal)
            .First();
        var smaller = Math.Min(
            proposed.Width * proposed.Height, best.Rect.Width * best.Rect.Height);
        return OverlapArea(proposed, best.Rect) * 2 >= smaller ? best : null;
    }

    private static int OverlapArea(GridRect a, GridRect b) =>
        Math.Max(0, Math.Min(a.Right, b.Right) - Math.Max(a.Column, b.Column))
        * Math.Max(0, Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Row, b.Row));

    /// <summary>The two cards traded with nobody else touched, or null.
    /// Each placement must land in the other card's old area — that is what
    /// makes it a swap rather than a shuffle into empty space somewhere
    /// else — and the pair chosen is the nearest to the two areas.</summary>
    private static PageLayout? TwoCardSwap(PageLayout layout, PanelTile tile, PanelTile other)
    {
        var rest = layout.Tiles.Where(t => t.Id != tile.Id && t.Id != other.Id).ToList();
        var dragged = Placements(tile.Rect, other.Rect, rest);
        var traded = Placements(other.Rect, tile.Rect, rest);
        if (dragged.Count == 0 || traded.Count == 0)
        {
            return null;
        }

        (GridRect Rect, GridRect OtherRect)? best = null;
        var bestCost = long.MaxValue;
        // Both lists are nearest first, so a pair that cannot beat the one
        // in hand ends its loop; a drag preview stays cheap even on an
        // almost empty page.
        foreach (var (rect, cost) in dragged)
        {
            if (cost + traded[0].Cost > bestCost)
            {
                break;
            }

            foreach (var (otherRect, otherCost) in traded)
            {
                if (cost + otherCost > bestCost)
                {
                    break;
                }

                if (!rect.Overlaps(otherRect) && cost + otherCost < bestCost)
                {
                    best = (rect, otherRect);
                    bestCost = cost + otherCost;
                }
            }
        }

        return best is not { } pair
            ? null
            : new PageLayout(layout.Tiles.Select(t => t.Id switch
            {
                _ when t.Id == tile.Id => t with { Rect = pair.Rect },
                _ when t.Id == other.Id => t with { Rect = pair.OtherRect },
                _ => t,
            }).ToList());
    }

    /// <summary>Every place a card of <paramref name="size"/>'s shape can
    /// sit in <paramref name="desired"/>'s old area without touching
    /// <paramref name="rest"/>, nearest first.</summary>
    private static List<(GridRect Rect, long Cost)> Placements(
        GridRect size, GridRect desired, List<PanelTile> rest)
    {
        var placements = new List<(GridRect, long)>();
        var firstColumn = Math.Max(0, desired.Column - size.Width + 1);
        var lastColumn = Math.Min(PanelLayoutRules.Columns - size.Width, desired.Right - 1);
        var firstRow = Math.Max(0, desired.Row - size.Height + 1);
        var lastRow = Math.Min(PanelLayoutRules.Rows - size.Height, desired.Bottom - 1);
        for (var column = firstColumn; column <= lastColumn; column++)
        {
            for (var row = firstRow; row <= lastRow; row++)
            {
                var rect = new GridRect(column, row, size.Width, size.Height);
                if (rest.All(tile => !tile.Rect.Overlaps(rect)))
                {
                    placements.Add((rect, PlacementCost(rect, desired)));
                }
            }
        }

        return placements
            .OrderBy(placement => placement.Item2)
            .ThenBy(placement => placement.Item1.Row)
            .ThenBy(placement => placement.Item1.Column)
            .ToList();
    }

    private static long PlacementCost(GridRect rect, GridRect desired)
    {
        static long Square(int value) => (long)value * value;
        var topLeft = Square(rect.Column - desired.Column) + Square(rect.Row - desired.Row);
        var alignedAcross = rect.Column == desired.Column || rect.Right == desired.Right
            || rect.Column * 2 + rect.Width == desired.Column * 2 + desired.Width;
        var alignedDown = rect.Row == desired.Row || rect.Bottom == desired.Bottom
            || rect.Row * 2 + rect.Height == desired.Row * 2 + desired.Height;
        var unaligned = (alignedAcross ? 0 : 1) + (alignedDown ? 0 : 1);
        var centre = Square(rect.Column * 2 + rect.Width - desired.Column * 2 - desired.Width)
            + Square(rect.Row * 2 + rect.Height - desired.Row * 2 - desired.Height);
        // The weights keep the order strict: no centre can outvote a nearer
        // top-left, and no alignment a nearer one either.
        return topLeft * 1_000_000 + unaligned * 100_000L + centre;
    }

    /// <summary>
    /// The one reflow: a contiguous band with no gaps. Cards sharing a row
    /// and height, or a column and width, trade the two in their order and
    /// repack in exactly the span they already owned, so the total is
    /// unchanged and nobody outside the band can be touched. A gap, a
    /// different height or a diagonal is not a band, and the swap is
    /// refused instead of pushed.
    /// </summary>
    private static PageLayout? BandReflow(PageLayout layout, PanelTile tile, PanelTile other)
    {
        var horizontal = tile.Rect.Row == other.Rect.Row && tile.Rect.Height == other.Rect.Height;
        var vertical = tile.Rect.Column == other.Rect.Column && tile.Rect.Width == other.Rect.Width;
        if (!horizontal && !vertical)
        {
            return null;
        }

        var band = layout.Tiles
            .Where(t => horizontal
                ? t.Rect.Row == tile.Rect.Row && t.Rect.Height == tile.Rect.Height
                : t.Rect.Column == tile.Rect.Column && t.Rect.Width == tile.Rect.Width)
            .OrderBy(t => horizontal ? t.Rect.Column : t.Rect.Row)
            .ToList();
        var places = new[]
        {
            band.FindIndex(t => t.Id == tile.Id),
            band.FindIndex(t => t.Id == other.Id),
        };
        var chain = band.Skip(places.Min()).Take(places.Max() - places.Min() + 1).ToList();
        var contiguous = chain.Zip(chain.Skip(1), (a, b) => horizontal
            ? a.Rect.Right == b.Rect.Column
            : a.Rect.Bottom == b.Rect.Row).All(touching => touching);
        if (!contiguous || chain.Count < 3)
        {
            return null;
        }

        var order = chain.Select(t => t.Id == tile.Id ? other : t.Id == other.Id ? tile : t);
        var next = horizontal ? chain[0].Rect.Column : chain[0].Rect.Row;
        var moved = new Dictionary<string, GridRect>(StringComparer.Ordinal);
        foreach (var card in order)
        {
            var rect = horizontal
                ? card.Rect with { Column = next }
                : card.Rect with { Row = next };
            next = horizontal ? rect.Right : rect.Bottom;
            moved[card.Id] = rect;
        }

        var result = new PageLayout(layout.Tiles
            .Select(t => moved.TryGetValue(t.Id, out var rect) ? t with { Rect = rect } : t)
            .ToList());
        // The span arithmetic already guarantees this; a layout that
        // somehow overlaps is refused rather than shown.
        var clean = result.Tiles.All(t => t.Rect.InsideGrid)
            && result.Tiles.Select((card, index) => (card, index)).All(pair =>
                result.Tiles.Skip(pair.index + 1).All(t => !t.Rect.Overlaps(pair.card.Rect)));
        return clean ? result : null;
    }

    /// <summary>
    /// A resize clamped at the grid edge, the kind's limits and the first
    /// neighbour contact. Shrinking always applies; growing walks one cell
    /// at a time, width first, so the result is the largest rectangle the
    /// mouse asked for that touches nobody.
    /// </summary>
    public static PageLayout ResizeTile(PageLayout layout, string id, int width, int height)
    {
        if (layout.Tile(id) is not { } tile)
        {
            return layout;
        }

        var limits = PanelLayoutRules.Limits(tile.Kind);
        var wantedWidth = Math.Clamp(
            width, limits.MinWidth,
            Math.Min(limits.MaxWidth, PanelLayoutRules.Columns - tile.Rect.Column));
        var wantedHeight = Math.Clamp(
            height, limits.MinHeight,
            Math.Min(limits.MaxHeight, PanelLayoutRules.Rows - tile.Rect.Row));
        bool Free(GridRect rect) => rect.InsideGrid
            && layout.Tiles.All(t => t.Id == id || !t.Rect.Overlaps(rect));
        var rect = tile.Rect with
        {
            Width = Math.Min(tile.Rect.Width, wantedWidth),
            Height = Math.Min(tile.Rect.Height, wantedHeight),
        };
        while (rect.Width < wantedWidth && Free(rect with { Width = rect.Width + 1 }))
        {
            rect = rect with { Width = rect.Width + 1 };
        }

        while (rect.Height < wantedHeight && Free(rect with { Height = rect.Height + 1 }))
        {
            rect = rect with { Height = rect.Height + 1 };
        }

        // Height may have been the blocker for width the other way round;
        // one more width pass keeps a corner drag from feeling stuck.
        while (rect.Width < wantedWidth && Free(rect with { Width = rect.Width + 1 }))
        {
            rect = rect with { Width = rect.Width + 1 };
        }

        return Replace(layout, tile with { Rect = rect });
    }

    /// <summary>
    /// A custom size typed in grid cells, applied exactly or not at all.
    ///
    /// The corner drag clamps, because a mouse asks roughly; a typed size
    /// is a precise ask, so this never does: the numbers must be whole
    /// cells, at least the kind's minimum, and the rectangle they make at
    /// the tile's current position must stay on the 48 by 24 page and touch
    /// nobody — edge contact included, so an exact fit against a neighbour
    /// or the page edge applies. Anything else is refused with the reason,
    /// and the layout is left exactly as it was rather than quietly given
    /// the nearest size that fitted.
    /// </summary>
    public static TileSizeResult ApplyTileSize(
        PageLayout layout, string id, string widthText, string heightText)
    {
        if (layout.Tile(id) is not { } tile)
        {
            return new TileSizeResult(null, "That tile is no longer on this page.");
        }

        if (TileSizeNumber(widthText) is not { } width
            || TileSizeNumber(heightText) is not { } height)
        {
            return new TileSizeResult(
                null, "Enter whole numbers for width and height, in grid cells.");
        }

        var limits = PanelLayoutRules.Limits(tile.Kind);
        if (width < limits.MinWidth || height < limits.MinHeight)
        {
            return new TileSizeResult(null,
                $"Too small — this tile needs at least {limits.MinWidth} × {limits.MinHeight} cells.");
        }

        var rect = tile.Rect with { Width = width, Height = height };
        if (width > limits.MaxWidth || height > limits.MaxHeight || !rect.InsideGrid)
        {
            return new TileSizeResult(null,
                $"That size runs past the edge of the {PanelLayoutRules.Columns} × {PanelLayoutRules.Rows} page from here.");
        }

        return layout.Tiles.Any(t => t.Id != id && t.Rect.Overlaps(rect))
            ? new TileSizeResult(null,
                "That size would overlap a neighbouring tile. "
                + "Move this tile, or move or shrink the neighbour first.")
            : new TileSizeResult(Replace(layout, tile with { Rect = rect }));
    }

    /// <summary>One typed cell count: plain digits, spaces around them
    /// forgiven, and nothing else — no sign, no decimal point, no letters.
    /// A number far past the page is held at a value still far past it, so a
    /// field full of digits is the same honest refusal rather than an
    /// overflow.</summary>
    private static int? TileSizeNumber(string text)
    {
        var digits = text.Trim();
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

    public static PageLayout RemoveTile(PageLayout layout, string id) =>
        new(layout.Tiles.Where(tile => tile.Id != id).ToList());

    /// <summary>The first free rectangle for a new tile, reading order, at
    /// its default size and then at its minimum. Null is a full page, said
    /// plainly in the editor rather than shrinking a neighbour in
    /// secret.</summary>
    public static GridRect? FirstFit(PageLayout layout, TileKind kind)
    {
        var limits = PanelLayoutRules.Limits(kind);
        var sizes = new[]
        {
            PanelLayoutRules.DefaultSize(kind),
            (limits.MinWidth, limits.MinHeight),
        }.Distinct();
        foreach (var (width, height) in sizes)
        {
            for (var row = 0; row <= PanelLayoutRules.Rows - height; row++)
            {
                for (var column = 0; column <= PanelLayoutRules.Columns - width; column++)
                {
                    var rect = new GridRect(column, row, width, height);
                    if (layout.Tiles.All(tile => !tile.Rect.Overlaps(rect)))
                    {
                        return rect;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>A configured tile placed, or null when the page has no
    /// room for it, the instance id is taken, or the config is not one
    /// the kind can wear. The same kind again is always welcome, on any
    /// page: each placement is a new instance, and only the grid says
    /// when a page is full.</summary>
    public static PageLayout? AddTile(
        PageLayout layout, string id, TileKind kind, TileConfig? config = null)
    {
        if (layout.Tiles.Count >= PanelLayoutRules.MaxTilesPerPage || layout.Tile(id) is not null)
        {
            return null;
        }

        if (FirstFit(layout, kind) is not { } rect
            || PanelLayoutRules.ValidTile(
                new PanelTile(id, kind, rect, config ?? new TileConfig())) is not { } tile)
        {
            return null;
        }

        return new PageLayout([.. layout.Tiles, tile]);
    }

    /// <summary>One tile's config exchanged, when the new one is valid for
    /// its kind.</summary>
    public static PageLayout? ConfigureTile(
        PageLayout layout, string id, TileConfig config) =>
        layout.Tile(id) is { } tile
        && PanelLayoutRules.ValidTile(tile with { Config = config }) is { } safe
            ? Replace(layout, safe)
            : null;

    private static PageLayout Replace(PageLayout layout, PanelTile tile) =>
        new(layout.Tiles.Select(t => t.Id == tile.Id ? tile : t).ToList());
}
