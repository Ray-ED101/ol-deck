using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The editor preview's CPU/GPU header is the phone's:
/// name ellipsised in what is left, temperature and percent in
/// fixed right slots, stored moves held inside the tile.</summary>
public class HardwareHeaderTests
{
    [Fact]
    public void FiguresSitInFixedRightSlotsAndTheNameTakesTheRest()
    {
        var slots = HardwareHeaderRules.Geometry(320, 16, 1, 1);
        Assert.Equal(16, slots.TitleLeft);
        Assert.Equal(56, slots.ValueWidth);
        Assert.Equal(46, slots.TemperatureWidth);
        Assert.Equal(320 - 16, slots.ValueLeft + slots.ValueWidth);
        Assert.Equal(
            slots.ValueLeft - slots.Gap,
            slots.TemperatureLeft + slots.TemperatureWidth);
        Assert.Equal(
            slots.TemperatureLeft - slots.Gap,
            slots.TitleLeft + slots.TitleWidth);
        Assert.True(slots.TitleWidth > 0);
    }

    [Fact]
    public void LargerTextTakesItsRoomFromTheNameNotTheFigures()
    {
        var plain = HardwareHeaderRules.Geometry(320, 16, 1, 1);
        var large = HardwareHeaderRules.Geometry(320, 16, 1, 1.1);
        Assert.True(large.ValueWidth > plain.ValueWidth);
        Assert.True(large.TemperatureWidth > plain.TemperatureWidth);
        Assert.True(large.TitleWidth < plain.TitleWidth);
        Assert.Equal(320 - 16, large.ValueLeft + large.ValueWidth);
    }

    [Fact]
    public void ANarrowTileSharesItsWidthInsteadOfRunningPastTheCard()
    {
        var slots = HardwareHeaderRules.Geometry(120, 16, 1, 1.5);
        Assert.Equal(0, slots.TitleWidth);
        Assert.True(slots.TemperatureLeft >= 16 - 0.001);
        Assert.Equal(120 - 16, slots.ValueLeft + slots.ValueWidth, 6);
    }

    [Fact]
    public void AStoredMoveIsHonouredWhereItFitsAndHeldInsideWhereItDoesNot()
    {
        Assert.Equal(
            (40.0, 20.0),
            HardwareHeaderRules.ClampedOrigin(40, 20, 56, 28, 320, 170));
        // Saved against the old stacked default, past the right
        // and bottom edges: drawn whole inside, size untouched.
        Assert.Equal(
            (320.0 - 56, 170.0 - 28),
            HardwareHeaderRules.ClampedOrigin(400, 300, 56, 28, 320, 170));
        Assert.Equal(
            (0.0, 0.0),
            HardwareHeaderRules.ClampedOrigin(-90, -40, 56, 28, 320, 170));
        // Resized larger than the tile: starts at its edge.
        Assert.Equal(
            (0.0, 0.0),
            HardwareHeaderRules.ClampedOrigin(50, 50, 500, 300, 320, 170));
    }

    [Fact]
    public void TheSampleWordingIsThePhoneEditors()
    {
        var settings = new PanelSettings();
        StaticTileSample Of(TileKind kind) =>
            StaticTilePreview.For(PanelLayoutTests.Sample(kind, "t"), settings);

        Assert.Equal("42%", Of(TileKind.Cpu).Value);
        Assert.Equal("58°C", Of(TileKind.Cpu).Texts["temperature"]);
        Assert.Equal("Last 19 seconds", Of(TileKind.Cpu).Detail);
        Assert.Equal("57%", Of(TileKind.Gpu).Value);
        Assert.Equal("62°C", Of(TileKind.Gpu).Texts["temperature"]);
        Assert.Equal("VRAM · 3D engine", Of(TileKind.Gpu).Detail);
        Assert.Equal("54%", Of(TileKind.Gpu).BarLabel);
    }
}
