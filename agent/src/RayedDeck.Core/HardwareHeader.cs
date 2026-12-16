namespace RayedDeck.Core;

/// <summary>One CPU/GPU header in tile units: the figures' fixed
/// slots at the right edge and the name in exactly what is left.</summary>
public sealed record HardwareHeaderGeometry(
    double TitleLeft,
    double TitleWidth,
    double TemperatureLeft,
    double TemperatureWidth,
    double ValueLeft,
    double ValueWidth,
    double Gap);

/// <summary>
/// The phone's shared CPU/GPU header, mirrored for the editor
/// preview (Android util/PanelLogic.kt): name left on one
/// ellipsised line in what is left, then temperature and percent
/// in fixed right-aligned slots, the temperature slot held even
/// where no temperature is reported. The slots grow with the text
/// in them and the gaps only with the tile, so a larger text
/// setting takes its room from the name rather than clipping a
/// figure; a tile too narrow for the full slots shares its content
/// width between them in proportion and the name gets nothing,
/// instead of the row running past the card. At the same tile size
/// CPU and GPU put every figure in exactly the same place,
/// whatever the name's length or the digits.
/// </summary>
public static class HardwareHeaderRules
{
    public const double TemperatureSlot = 46;
    public const double ValueSlot = 56;
    public const double HeaderGap = 8;

    public static HardwareHeaderGeometry Geometry(
        double tileWidth, double padding, double grown, double textScale)
    {
        var content = Math.Max(0, tileWidth - padding * 2);
        var wantedGap = HeaderGap * grown;
        var wantedTemperature = TemperatureSlot * textScale;
        var wantedValue = ValueSlot * textScale;
        var wanted = wantedGap * 2 + wantedTemperature + wantedValue;
        var fit = wanted > content && wanted > 0 ? content / wanted : 1;
        var gap = wantedGap * fit;
        var temperatureWidth = wantedTemperature * fit;
        var valueWidth = wantedValue * fit;
        var right = tileWidth - padding;
        var valueLeft = right - valueWidth;
        var temperatureLeft = valueLeft - gap - temperatureWidth;
        return new HardwareHeaderGeometry(
            padding,
            Math.Max(0, temperatureLeft - gap - padding),
            temperatureLeft,
            temperatureWidth,
            valueLeft,
            valueWidth,
            gap);
    }

    /// <summary>
    /// A header element's drawn origin, held inside the tile. A
    /// stored move is honoured wherever the element still fits and
    /// its size is never rewritten, but a move saved against an
    /// older default place — the figures stood large under the name
    /// before the shared header put them in its right-hand slots —
    /// cannot lose the name or a reading behind the card's clip.
    /// An element resized larger than the tile starts at its edge,
    /// the most of it that can be shown. Coordinates are from the
    /// tile's own top-left, as the phone clamps them at draw time.
    /// </summary>
    public static (double X, double Y) ClampedOrigin(
        double wantedX, double wantedY,
        double visualWidth, double visualHeight,
        double tileWidth, double tileHeight) =>
        (Axis(wantedX, visualWidth, tileWidth),
            Axis(wantedY, visualHeight, tileHeight));

    private static double Axis(double wanted, double visual, double tile) =>
        tile <= 0 ? wanted
        : visual >= tile ? 0
        : Math.Clamp(wanted, 0, tile - visual);
}
