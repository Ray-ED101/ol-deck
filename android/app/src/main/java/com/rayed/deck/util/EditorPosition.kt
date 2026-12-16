package com.rayed.deck.util

import kotlin.math.abs
import kotlin.math.round

/**
 * Editor coordinates, one contract for the phone and WinUI editors.
 *
 * A tile's X/Y is its integer top-left on the 48 by 24 page grid
 * (X = column, Y = row, both from 0). A typed tile position is exact
 * or refused: it never swaps, pushes or clamps in secret, matching
 * the typed-size rule. Dragging keeps the existing move/swap engine.
 *
 * An element's X/Y is its visual top-left in decimal layout cells
 * from its tile's top-left, shown to two decimals. Storage remains
 * the shipped permille-of-tile offset from the element's measured
 * default place, so layouts and the protocol do not change. That
 * storage is coarser than a hundredth of a cell in a large tile
 * (one permille of a 48-cell tile is 0.048 cells), so a typed value
 * is rounded to the nearest stored permille and the readout then
 * shows where it really landed, which may differ by a few
 * hundredths. The default place is measured, never guessed.
 */

/** A typed tile position applied exactly, or refused with the reason. */
fun applyTilePosition(
    layout: PageLayout,
    id: String,
    xText: String,
    yText: String,
): TileSizeResult {
    val tile = layout.tile(id)
        ?: return TileSizeResult.Refused("That tile is no longer on this page.")
    val x = parseGridCoordinate(xText)
    val y = parseGridCoordinate(yText)
    if (x == null || y == null) {
        return TileSizeResult.Refused(
            "Enter whole numbers for X and Y, in grid cells from the top-left.",
        )
    }
    val rect = tile.rect.copy(column = x, row = y)
    if (!rect.insideGrid()) {
        return TileSizeResult.Refused(
            "That position runs past the edge of the " +
                "$LAYOUT_COLUMNS × $LAYOUT_ROWS page for a " +
                "${tile.rect.width} × ${tile.rect.height} tile " +
                "(X 0–${LAYOUT_COLUMNS - tile.rect.width}, " +
                "Y 0–${LAYOUT_ROWS - tile.rect.height}). Nothing changed.",
        )
    }
    if (layout.tiles.any { it.id != id && it.rect.overlaps(rect) }) {
        return TileSizeResult.Refused(
            "That position would overlap a neighbouring tile. " +
                "Move or shrink the neighbour first, or drag this tile " +
                "to swap. Nothing changed.",
        )
    }
    return TileSizeResult.Applied(
        PageLayout(layout.tiles.map { if (it.id == id) tile.copy(rect = rect) else it }),
    )
}

/** Plain optionally-signed digits; a huge field stays a refusal, not an overflow. */
fun parseGridCoordinate(raw: String): Int? {
    val text = raw.trim()
    val sign = if (text.startsWith("-")) -1 else 1
    val digits = if (text.startsWith("-") || text.startsWith("+")) text.drop(1) else text
    if (digits.isEmpty() || digits.any { it !in '0'..'9' }) return null
    return sign * digits.fold(0) { value, digit -> minOf(1000, value * 10 + (digit - '0')) }
}

/**
 * What an editor measured for one element: its visual size, and its
 * default (unoffset) top-left in cells from the tile's top-left when
 * the tile root was placed in time to measure it.
 */
data class MeasuredElement(
    val cells: ElementCells,
    val defaultXCells: Float? = null,
    val defaultYCells: Float? = null,
)

/** An element top-left in hundredths of a layout cell. */
data class ElementPositionCells(val xCenti: Int, val yCenti: Int)

/** Always two decimals, so a live readout does not change width: "1.20". */
fun elementPositionText(centi: Int): String {
    val sign = if (centi < 0) "-" else ""
    val absolute = abs(centi)
    return "$sign${absolute / 100}.${(absolute % 100).toString().padStart(2, '0')}"
}

/**
 * The element's current top-left from its measured default place and
 * stored permille offset, rounded to the nearest hundredth of a
 * cell for display. [tileWidthCells]/[tileHeightCells] are the real
 * tile box in cells (its grid span less the seam, at the real pitch).
 */
fun elementPositionCells(
    measured: MeasuredElement,
    offset: ElementOffset?,
    tileWidthCells: Float,
    tileHeightCells: Float,
): ElementPositionCells? {
    val defaultX = measured.defaultXCells ?: return null
    val defaultY = measured.defaultYCells ?: return null
    if (tileWidthCells <= 0f || tileHeightCells <= 0f) return null
    return ElementPositionCells(
        round((defaultX + (offset?.x ?: 0) / 1000f * tileWidthCells) * 100f).toInt(),
        round((defaultY + (offset?.y ?: 0) / 1000f * tileHeightCells) * 100f).toInt(),
    )
}

/**
 * A typed element coordinate in hundredths of a cell: an optional
 * sign, at most two decimals, a comma separator forgiven, and a
 * bound generous enough for a partly-off-tile element. Anything
 * else is refused rather than rounded behind the user's back.
 */
fun parseElementPosition(raw: String): Int? {
    var text = raw.trim()
    for (suffix in listOf("cells", "cell")) {
        if (text.endsWith(suffix, ignoreCase = true)) {
            text = text.dropLast(suffix.length).trim()
            break
        }
    }
    val sign = if (text.startsWith("-")) -1 else 1
    if (text.startsWith("-") || text.startsWith("+")) text = text.drop(1)
    if (text.isEmpty()) return null
    val separator = text.indexOfFirst { it == '.' || it == ',' }
    val whole = if (separator < 0) text else text.substring(0, separator)
    val fraction = if (separator < 0) "" else text.substring(separator + 1)
    if (whole.isEmpty() || whole.length > 6 || !whole.all { it in '0'..'9' } ||
        fraction.length > 2 || !fraction.all { it in '0'..'9' }
    ) {
        return null
    }
    val centi = sign * (whole.toInt() * 100 +
        if (fraction.isEmpty()) 0 else fraction.padEnd(2, '0').toInt())
    return centi.takeIf { it in -LAYOUT_COLUMNS * 100..LAYOUT_COLUMNS * 100 }
}

/**
 * A typed element top-left back to the stored permille offset,
 * keeping its size fields whole, or null when it cannot be stored
 * honestly: past the contract's permille bounds, or with no part of
 * the element left inside the tile to find again. Rounding is to
 * the nearest permille (see the file note); nothing is clamped.
 */
fun elementOffsetForPosition(
    start: ElementOffset,
    position: ElementPositionCells,
    measured: MeasuredElement,
    tileWidthCells: Float,
    tileHeightCells: Float,
): ElementOffset? {
    val defaultX = measured.defaultXCells ?: return null
    val defaultY = measured.defaultYCells ?: return null
    if (tileWidthCells <= 0f || tileHeightCells <= 0f) return null
    val xCells = position.xCenti / 100f
    val yCells = position.yCenti / 100f
    // Some of the element must stay in the tile, as a drag guarantees.
    if (xCells + measured.cells.widthCenti / 100f <= 0f || xCells >= tileWidthCells ||
        yCells + measured.cells.heightCenti / 100f <= 0f || yCells >= tileHeightCells
    ) {
        return null
    }
    val x = round((xCells - defaultX) / tileWidthCells * 1000f).toInt()
    val y = round((yCells - defaultY) / tileHeightCells * 1000f).toInt()
    if (x !in -MAX_ELEMENT_OFFSET_PERMILLE..MAX_ELEMENT_OFFSET_PERMILLE ||
        y !in -MAX_ELEMENT_OFFSET_PERMILLE..MAX_ELEMENT_OFFSET_PERMILLE
    ) {
        return null
    }
    return start.copy(x = x, y = y)
}
