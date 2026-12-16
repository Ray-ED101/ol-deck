using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The X/Y contract, library search and the redesigned
/// editor's geometry: pure, so the PC and phone editors can be held
/// to the same numbers and the cutoff arithmetic is tested where
/// WinUI cannot run. Rendering itself is the real PC's proof.</summary>
public class EditorCoordinatesTests
{
    private static PageLayout Page() => new(
    [
        new PanelTile("a", TileKind.Cpu, new GridRect(0, 0, 12, 12)),
        new PanelTile("b", TileKind.Memory, new GridRect(24, 0, 12, 12)),
    ]);

    [Fact]
    public void ATypedTilePlaceAppliesExactlyEdgeContactIncluded()
    {
        var result = EditorCoordinates.ApplyTilePosition(Page(), "a", "12", "12");
        Assert.Equal(new GridRect(12, 12, 12, 12), result.Layout!.Tile("a")!.Rect);
        // Against the page edge and a neighbour's seam is a fit.
        Assert.NotNull(
            EditorCoordinates.ApplyTilePosition(Page(), "a", "36", "12").Layout);
        Assert.NotNull(
            EditorCoordinates.ApplyTilePosition(Page(), "a", "12", "0").Layout);
    }

    [Theory]
    [InlineData("37", "0")] // past the right edge for a 12-wide tile
    [InlineData("0", "13")] // past the bottom
    [InlineData("-1", "0")]
    [InlineData("1.5", "0")]
    [InlineData("", "0")]
    [InlineData("x", "0")]
    [InlineData("20", "0")] // overlaps the neighbour at 24
    public void ATypedTilePlaceThatCannotFitIsRefusedWhole(string x, string y)
    {
        var result = EditorCoordinates.ApplyTilePosition(Page(), "a", x, y);
        Assert.Null(result.Layout);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }

    [Fact]
    public void AnOverlapRefusalPointsAtTheDrag()
    {
        Assert.Contains("trade places",
            EditorCoordinates.ApplyTilePosition(Page(), "a", "20", "0").Message);
        Assert.Null(
            EditorCoordinates.ApplyTilePosition(Page(), "gone", "0", "0").Layout);
    }

    [Fact]
    public void ATypedRectangleIsJudgedWholeNotMoveThenResize()
    {
        // Shrunk and moved in one ask into a gap the old size could
        // not enter: a move-then-resize would refuse the move.
        var page = new PageLayout(
        [
            new PanelTile("a", TileKind.Cpu, new GridRect(0, 0, 20, 13)),
            new PanelTile("b", TileKind.Memory, new GridRect(36, 0, 12, 12)),
        ]);
        var limits = PanelLayoutRules.Limits(TileKind.Cpu);
        var result = EditorCoordinates.ApplyTileRect(page, "a",
            "24", "0", "12", Math.Max(12, limits.MinHeight).ToString());
        Assert.NotNull(result.Layout);
        Assert.Equal(24, result.Layout!.Tile("a")!.Rect.Column);
        // Refused whole: overlap, too small, past the edge, not numbers.
        foreach (var (x, y, w, h) in new[]
                 {
                     ("30", "0", "12", "12"), ("0", "0", "2", "2"),
                     ("40", "0", "12", "12"), ("x", "0", "12", "12"),
                 })
        {
            var refused = EditorCoordinates.ApplyTileRect(page, "a", x, y, w, h);
            Assert.Null(refused.Layout);
            Assert.False(string.IsNullOrWhiteSpace(refused.Message));
        }
    }

    [Theory]
    [InlineData(120, "1.20")]
    [InlineData(-50, "-0.50")]
    [InlineData(0, "0.00")]
    [InlineData(625, "6.25")]
    [InlineData(-5, "-0.05")]
    public void ElementCoordinatesAlwaysShowTwoDecimals(int centi, string text) =>
        Assert.Equal(text, EditorCoordinates.CoordinateText(centi));

    [Theory]
    [InlineData("1.25", 125)]
    [InlineData("-0.5", -50)]
    [InlineData("2", 200)]
    [InlineData("1,25", 125)]
    [InlineData(" 3.00 ", 300)]
    public void TypedElementCoordinatesParse(string text, int centi) =>
        Assert.Equal(centi, EditorCoordinates.ParseCoordinate(text, 48));

    [Theory]
    [InlineData("1.234")]
    [InlineData("49")]
    [InlineData("-49")]
    [InlineData("")]
    [InlineData("1.2.3")]
    [InlineData("x")]
    public void UnusableElementCoordinatesAreRefused(string text) =>
        Assert.Null(EditorCoordinates.ParseCoordinate(text, 48));

    [Fact]
    public void ElementPlacesConvertThroughTheTilesOwnCells()
    {
        // A quarter into a 12-cell tile is X 3.00, whatever size the
        // tile is drawn at; hanging out of the left is negative.
        Assert.Equal(300, EditorCoordinates.CoordinateCentiFromDrawn(100, 400, 12));
        Assert.Equal(300, EditorCoordinates.CoordinateCentiFromDrawn(25, 100, 12));
        Assert.Equal(-150, EditorCoordinates.CoordinateCentiFromDrawn(-50, 400, 12));
        Assert.Equal(0, EditorCoordinates.CoordinateCentiFromDrawn(10, 0, 12));
    }

    [Fact]
    public void ATypedElementPlaceLandsOnTheNearestPermilleOrNotAtAll()
    {
        // Default at 100 permille of a 10-cell tile (X 1.00); X 2.00
        // is 200 permille, so the stored offset is +100.
        Assert.Equal(100, EditorCoordinates.OffsetPermilleFor(200, 100, 10));
        // A 32-cell tile: one permille is 0.032 cells, so X 1.01 from
        // a default of 0 rounds to 32 permille (X 1.024, shown 1.02),
        // never dressed up as exact.
        Assert.Equal(32, EditorCoordinates.OffsetPermilleFor(101, 0, 32));
        // Past the stored ±900: refused, not clamped.
        Assert.Null(EditorCoordinates.OffsetPermilleFor(1000, 0, 10));
        Assert.Null(EditorCoordinates.OffsetPermilleFor(-1000, 0, 10));
        Assert.Equal(900, EditorCoordinates.OffsetPermilleFor(900, 0, 10));
    }

    [Fact]
    public void SearchNarrowsByEveryWordAcrossSections()
    {
        Assert.True(EditorCoordinates.MatchesSearch(
            "cpu graph", "CPU", "Percent, history graph", "Cards"));
        Assert.True(EditorCoordinates.MatchesSearch(
            "STATS cpu", "CPU — Graph", "Processor percent", "Stats"));
        Assert.False(EditorCoordinates.MatchesSearch(
            "cpu mixer", "CPU", "Percent, history graph", "Cards"));
        Assert.True(EditorCoordinates.MatchesSearch("  ", "CPU"));
        Assert.True(EditorCoordinates.MatchesSearch(null, "CPU"));
    }

    [Fact]
    public void ThePhoneGetsMoreOfTheEditorAndNothingIsCutOff()
    {
        // The screenshot's window: narrower panels give the canvas
        // real width back, the columns still add up exactly, and the
        // library keeps several whole entries at 720 tall with the
        // search box in.
        var (library, canvas, inspector) = WindowLayout.EditorColumns(1280);
        Assert.Equal(1280 - WindowLayout.EditorSplitterWidth,
            library + canvas + inspector, 6);
        Assert.True(canvas >= 690, $"canvas {canvas}");
        var (phoneWidth, _, _) = WindowLayout.PhoneCanvas(
            canvas - 16, 560, new PhoneDimensions(2520, 1080, 420));
        Assert.True(phoneWidth >= 670, $"phone {phoneWidth}");
        Assert.True(WindowLayout.EditorLibraryHeight(720 - 152, 2) >= 360);
        // Minimum window, chips in three rows: still a list.
        var (minLibrary, minCanvas, minInspector) =
            WindowLayout.EditorColumns(WindowLayout.MinimumEditorWidth);
        Assert.True(minLibrary >= 210 && minInspector >= 240 && minCanvas >= 300);
        Assert.True(WindowLayout.EditorLibraryHeight(
            WindowLayout.MinimumEditorHeight - 152, 3) >= 240);
    }
}
