using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.7 layout geometry: one big tile swapping with several
/// small ones, and a typed tile size. Every case here is the phone
/// tests' own geometry, rectangle for rectangle, so the two engines
/// agreeing is tested rather than assumed.</summary>
public class ClusterSwapTileSizeTests
{
    private static PanelTile Note(string id, int column, int row, int width, int height) =>
        new(id, TileKind.Note, new GridRect(column, row, width, height),
            new TileConfig { Note = id });

    /// <summary>A swap, with every card's shape and the whole page
    /// checked.</summary>
    private static MoveResult Swapped(PageLayout page, string id, GridRect proposed)
    {
        var result = PanelLayoutEngine.MoveTile(page, id, proposed);
        Assert.Equal(MoveKind.Swapped, result.Kind);
        foreach (var before in page.Tiles)
        {
            var after = result.Layout!.Tile(before.Id)!;
            Assert.Equal((before.Rect.Width, before.Rect.Height, before.Config),
                (after.Rect.Width, after.Rect.Height, after.Config));
            Assert.True(after.Rect.InsideGrid);
        }

        foreach (var (tile, index) in result.Layout!.Tiles.Select((t, i) => (t, i)))
        {
            Assert.All(result.Layout.Tiles.Skip(index + 1),
                other => Assert.False(other.Rect.Overlaps(tile.Rect)));
        }

        Assert.Equal(result.ClusterIds[0], result.OtherId);
        return result;
    }

    private static GridRect Rect(MoveResult result, string id) =>
        result.Layout!.Tile(id)!.Rect;

    [Fact]
    public void AnExactTwoTileClusterTradesWholeDuplicatesAndAll()
    {
        // Every tile is a note: the ids tell the duplicates apart, and
        // each keeps its own words. Empty room below means the two cards
        // alone could have shuffled somewhere; a drag covering both
        // small tiles whole means the cluster, plainly.
        var page = new PageLayout(
        [
            Note("big", 0, 0, 24, 12),
            Note("a", 24, 0, 12, 12),
            Note("b", 36, 0, 12, 12),
        ]);
        var result = Swapped(page, "big", new GridRect(24, 0, 24, 12));
        Assert.False(result.Reflowed);
        Assert.Equal(["a", "b"], result.ClusterIds);
        Assert.Equal(new GridRect(24, 0, 24, 12), Rect(result, "big"));
        Assert.Equal(new GridRect(0, 0, 12, 12), Rect(result, "a"));
        Assert.Equal(new GridRect(12, 0, 12, 12), Rect(result, "b"));
    }

    [Fact]
    public void ExactThreeAndFourTileClustersTheFourAtTheGridEdges()
    {
        var three = new PageLayout(
        [
            Note("big", 0, 0, 24, 16),
            Note("a", 24, 0, 12, 8),
            Note("b", 36, 0, 12, 8),
            Note("c", 24, 8, 24, 8),
        ]);
        var traded = Swapped(three, "big", new GridRect(24, 0, 24, 16));
        Assert.Equal(["a", "b", "c"], traded.ClusterIds);
        Assert.Equal(new GridRect(24, 0, 24, 16), Rect(traded, "big"));
        Assert.Equal(new GridRect(0, 0, 12, 8), Rect(traded, "a"));
        Assert.Equal(new GridRect(12, 0, 12, 8), Rect(traded, "b"));
        Assert.Equal(new GridRect(0, 8, 24, 8), Rect(traded, "c"));

        // The big tile in the bottom right corner, the four small ones
        // in the top left: each side lands flush with its new edges.
        var four = new PageLayout(
        [
            Note("big", 32, 8, 16, 16),
            Note("a", 0, 0, 8, 8),
            Note("b", 8, 0, 8, 8),
            Note("c", 0, 8, 8, 8),
            Note("d", 8, 8, 8, 8),
        ]);
        var corner = Swapped(four, "big", new GridRect(0, 0, 16, 16));
        Assert.Equal(["a", "b", "c", "d"], corner.ClusterIds);
        Assert.Equal(new GridRect(0, 0, 16, 16), Rect(corner, "big"));
        Assert.Equal(new GridRect(32, 8, 8, 8), Rect(corner, "a"));
        Assert.Equal(new GridRect(40, 8, 8, 8), Rect(corner, "b"));
        Assert.Equal(new GridRect(32, 16, 8, 8), Rect(corner, "c"));
        Assert.Equal(new GridRect(40, 16, 8, 8), Rect(corner, "d"));
    }

    [Fact]
    public void GapsInsideARigidClusterArePreservedNotCompacted()
    {
        var page = new PageLayout(
        [
            Note("big", 0, 12, 24, 12),
            Note("a", 24, 0, 8, 8),
            Note("b", 40, 4, 8, 8),
        ]);
        var result = Swapped(page, "big", new GridRect(24, 0, 24, 12));
        Assert.Equal(["a", "b"], result.ClusterIds);
        Assert.Equal(new GridRect(24, 0, 24, 12), Rect(result, "big"));
        // The same eight-cell gap across and four down as they had.
        Assert.Equal(new GridRect(0, 12, 8, 8), Rect(result, "a"));
        Assert.Equal(new GridRect(16, 16, 8, 8), Rect(result, "b"));
    }

    [Fact]
    public void AClusterTooSpreadOutToMoveRigidlyIsRepacked()
    {
        // The drag covers exactly half of each small tile, which is
        // enough; their bounding box is 24 wide against the big tile's
        // 16, so only a pack inside the old rectangle can hold them.
        var page = new PageLayout(
        [
            Note("big", 0, 0, 16, 16),
            Note("a", 24, 0, 8, 8),
            Note("b", 40, 0, 8, 8),
        ]);
        var result = Swapped(page, "big", new GridRect(28, 0, 16, 16));
        Assert.Equal(["a", "b"], result.ClusterIds);
        Assert.Equal(new GridRect(24, 0, 16, 16), Rect(result, "big"));
        Assert.Equal(new GridRect(0, 0, 8, 8), Rect(result, "a"));
        Assert.Equal(new GridRect(8, 0, 8, 8), Rect(result, "b"));
    }

    [Fact]
    public void ThePackBacktracksWhenAGreedyFirstFitStrandsATile()
    {
        // Reading order a, b, c, and the cluster's box is taller than
        // the big tile. A greedy pack puts b beside a and then c, at
        // 16 by 12, fits nowhere; backtracking stacks b under a.
        var page = new PageLayout(
        [
            Note("big", 0, 8, 24, 16),
            Note("a", 24, 0, 8, 8),
            Note("b", 40, 0, 8, 8),
            Note("c", 24, 8, 16, 12),
        ]);
        var result = Swapped(page, "big", new GridRect(24, 0, 24, 16));
        Assert.Equal(["a", "b", "c"], result.ClusterIds);
        Assert.Equal(new GridRect(24, 0, 24, 16), Rect(result, "big"));
        Assert.Equal(new GridRect(0, 8, 8, 8), Rect(result, "a"));
        Assert.Equal(new GridRect(0, 16, 8, 8), Rect(result, "b"));
        Assert.Equal(new GridRect(8, 8, 16, 12), Rect(result, "c"));
    }

    [Fact]
    public void ANeighbourOnlyGlancinglyCoveredIsNotSwallowed()
    {
        // The drag covers a third of n, all of a and most of b: the
        // cluster is a and b, and n does not move a cell.
        var page = new PageLayout(
        [
            Note("big", 0, 12, 24, 12),
            Note("n", 12, 0, 12, 12),
            Note("a", 24, 0, 12, 12),
            Note("b", 36, 0, 12, 12),
        ]);
        var result = Swapped(page, "big", new GridRect(20, 0, 24, 12));
        Assert.Equal(["a", "b"], result.ClusterIds);
        Assert.Equal(page.Tile("n"), result.Layout!.Tile("n"));
        Assert.Equal(new GridRect(24, 0, 24, 12), Rect(result, "big"));
        Assert.Equal(new GridRect(0, 12, 12, 12), Rect(result, "a"));
        Assert.Equal(new GridRect(12, 12, 12, 12), Rect(result, "b"));
    }

    [Fact]
    public void ImpossibleClusterShapesOnAFullPageAreRefusedWhole()
    {
        // A 16 by 8 and an 8 by 16 are the big tile's exact area and
        // still no shape a 16 by 16 rectangle can hold.
        var shape = new PageLayout(
        [
            Note("big", 0, 0, 16, 16),
            Note("low", 0, 16, 16, 8),
            Note("a", 16, 0, 16, 8),
            Note("d", 16, 8, 16, 16),
            Note("b", 32, 0, 8, 16),
            Note("c", 40, 0, 8, 16),
            Note("e", 32, 16, 16, 8),
        ]);
        Assert.Equal(MoveKind.Invalid,
            PanelLayoutEngine.MoveTile(shape, "big", new GridRect(24, 0, 16, 16)).Kind);
        // And three tiles of more area than the old rectangle has.
        var area = new PageLayout(
        [
            Note("big", 0, 0, 16, 16),
            Note("low", 0, 16, 16, 8),
            Note("a", 16, 0, 16, 8),
            Note("d", 16, 8, 16, 8),
            Note("b", 32, 0, 8, 16),
            Note("c", 40, 0, 8, 16),
            Note("e", 16, 16, 32, 8),
        ]);
        Assert.Equal(MoveKind.Invalid,
            PanelLayoutEngine.MoveTile(area, "big", new GridRect(24, 0, 16, 16)).Kind);
    }

    [Fact]
    public void TheShippedCpuHistoryNowTradesWithTheTwoCardsUnderIt()
    {
        // This drag was an honest snap-back before cluster swaps: no
        // two-card placement and no band on the full System page. The two
        // cards under it fit its old rectangle rigidly, and it takes the
        // bottom, with Memory and Top processes untouched.
        var system = PanelLayoutRules.Defaults().System;
        var result = Swapped(system, "system.cpu-history", new GridRect(0, 11, 32, 13));
        Assert.False(result.Reflowed);
        Assert.Equal(["system.storage", "system.network"], result.ClusterIds);
        Assert.Equal(new GridRect(0, 11, 32, 13), Rect(result, "system.cpu-history"));
        Assert.Equal(new GridRect(0, 0, 18, 11), Rect(result, "system.storage"));
        Assert.Equal(new GridRect(18, 0, 14, 11), Rect(result, "system.network"));
        Assert.Equal(system.Tile("system.memory"), result.Layout!.Tile("system.memory"));
        Assert.Equal(system.Tile("system.processes"), result.Layout.Tile("system.processes"));
    }

    [Fact]
    public void AnOrdinarySwapAndTheBandReflowAreExactlyWhatTheyWere()
    {
        var home = PanelLayoutRules.Defaults().Home;
        var two = Swapped(home, "home.clock", new GridRect(14, 0, 14, 13));
        Assert.False(two.Reflowed);
        Assert.Equal(["home.cpu"], two.ClusterIds);
        Assert.Equal(new GridRect(11, 0, 14, 13), Rect(two, "home.clock"));
        Assert.Equal(new GridRect(0, 0, 11, 13), Rect(two, "home.cpu"));

        // Media across the shipped bottom row covers Shortcuts and Volume
        // whole, and still reflows the band it always did — Volume first,
        // then Shortcuts — rather than trading as a cluster in the other
        // order.
        var band = Swapped(home, "home.media", new GridRect(23, 13, 25, 11));
        Assert.True(band.Reflowed);
        Assert.Equal(["home.volume"], band.ClusterIds);
        Assert.Equal(new GridRect(23, 13, 25, 11), Rect(band, "home.media"));
        Assert.Equal(new GridRect(0, 13, 12, 11), Rect(band, "home.volume"));
        Assert.Equal(new GridRect(12, 13, 11, 11), Rect(band, "home.shortcuts"));
    }

    private static PageLayout SizePage => new(
    [
        new PanelTile("clock", TileKind.Clock, new GridRect(0, 0, 14, 13)),
        Note("n", 20, 0, 8, 8),
    ]);

    private static string Refused(PageLayout page, string id, string width, string height)
    {
        var result = PanelLayoutEngine.ApplyTileSize(page, id, width, height);
        Assert.Null(result.Layout);
        return result.Message!;
    }

    [Fact]
    public void ATypedSizeAppliesExactlyAnExactFitIncluded()
    {
        var valid = PanelLayoutEngine.ApplyTileSize(SizePage, "clock", " 016 ", "10");
        Assert.Null(valid.Message);
        Assert.Equal(new GridRect(0, 0, 16, 10), valid.Layout!.Tile("clock")!.Rect);
        Assert.Equal(SizePage.Tile("n"), valid.Layout.Tile("n"));
        // Flush with the neighbour and the bottom of the page is a fit,
        // not an overlap; the size it already has applies too.
        var exact = PanelLayoutEngine.ApplyTileSize(SizePage, "clock", "20", "24");
        Assert.Equal(new GridRect(0, 0, 20, 24), exact.Layout!.Tile("clock")!.Rect);
        Assert.Equal(SizePage.Tiles,
            PanelLayoutEngine.ApplyTileSize(SizePage, "clock", "14", "13").Layout!.Tiles);
    }

    [Fact]
    public void ATypedSizeBelowTheMinimumOrPastThePageIsRefusedNeverClamped()
    {
        // The Clock's minimum is 10 by 8, said in the refusal.
        Assert.Contains("10 × 8", Refused(SizePage, "clock", "9", "13"));
        Assert.Contains("10 × 8", Refused(SizePage, "clock", "14", "7"));
        Assert.Contains("10 × 8", Refused(SizePage, "clock", "0", "13"));
        // Wider than the page, and a field full of digits, alike.
        Assert.Contains("48 × 24", Refused(SizePage, "clock", "49", "13"));
        Assert.Contains("48 × 24", Refused(SizePage, "clock", "999999999999", "13"));
        // A tile in the bottom right corner: one cell either way is out.
        var corner = new PageLayout([Note("a", 36, 16, 12, 8)]);
        Assert.Contains("48 × 24", Refused(corner, "a", "13", "8"));
        Assert.Contains("48 × 24", Refused(corner, "a", "12", "9"));
    }

    [Fact]
    public void ATypedSizeOverANeighbourOrNotANumberIsRefusedWhole()
    {
        Assert.Contains("neighbouring", Refused(SizePage, "clock", "21", "13"));
        foreach (var text in new[] { "", " ", "12.5", "-12", "+12", "wide", "12a", "1 2" })
        {
            Assert.Contains("whole numbers", Refused(SizePage, "clock", text, "13"));
            Assert.Contains("whole numbers", Refused(SizePage, "clock", "14", text));
        }

        Assert.Contains("no longer", Refused(SizePage, "ghost", "14", "13"));
        // Every refusal above handed back no layout at all; the page the
        // editor still holds is the one it started with.
        Assert.Equal(new GridRect(0, 0, 14, 13), SizePage.Tile("clock")!.Rect);
    }
}
