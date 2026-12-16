package com.rayed.deck.util

/**
 * A tile element's size in the words both tile editors show and take
 * back (v0.7.7 sections 4 and 6).
 *
 * Scales are permille of the element's own default size (1000 is the
 * default, 400..3000), so a percentage of that default is the one
 * number that means the same thing on the phone and the PC, whatever
 * size the tile is drawn at — and permille is exactly one decimal of
 * percent, so 1234 is 123.4% and nothing is rounded away between
 * the size bar, the custom-size fields and the stored scale.
 * Measured dp or pixels are deliberately not shown: on the phone
 * they would change with the tile's grid size and adaptive cuts, and
 * on the PC the only rectangle to hand is a scaled preview's, so
 * either would dress a relative size up as an absolute one.
 *
 * Formatting and parsing are identical in the agent's Core
 * (ElementSize.cs), case for case in both test suites, so the two
 * editors never disagree about an element's size.
 */

/** 1234 permille as "123.4", 1200 as "120": exact, no trailing noise. */
fun elementScalePercentText(permille: Int): String {
    val tenth = permille % 10
    return if (tenth == 0) "${permille / 10}" else "${permille / 10}.$tenth"
}

/** "Graph · size 120% × 80.5%": which element, then width by height. */
fun elementSizeText(label: String, scaleX: Int, scaleY: Int): String =
    "$label · size ${elementScalePercentText(scaleX)}% × " +
        "${elementScalePercentText(scaleY)}%"

/**
 * A custom size as typed, back to permille, or null when it is not
 * one. "123.4", "123,4" (a decimal keyboard's own separator in some
 * locales), "120", "120." and a trailing % are all the same ask;
 * anything with a sign, letters, a second separator, or more than
 * the one decimal place permille can hold is refused rather than
 * rounded or clamped behind the user's back, and so is anything
 * outside the contract's 40..300%. The caller says so and changes
 * nothing.
 */
fun parseElementScalePercent(raw: String): Int? {
    var text = raw.trim()
    if (text.endsWith("%")) text = text.dropLast(1).trim()
    if (text.isEmpty()) return null
    val separator = text.indexOfFirst { it == '.' || it == ',' }
    val whole = if (separator < 0) text else text.substring(0, separator)
    val fraction = if (separator < 0) "" else text.substring(separator + 1)
    // Digits before the separator, at most one after it, and a whole
    // part short enough that no typed number can overflow its way in.
    if (whole.isEmpty() || whole.length > 6 || !whole.all { it in '0'..'9' } ||
        fraction.length > 1 || !fraction.all { it in '0'..'9' }
    ) {
        return null
    }
    val permille = whole.toInt() * 10 + (fraction.toIntOrNull() ?: 0)
    return permille.takeIf { it in MIN_ELEMENT_SCALE..MAX_ELEMENT_SCALE }
}

/**
 * v0.7.8 absolute element sizes: decimal cells of the same 48 by 24
 * page grid, stored in hundredths. A cell here is the grid's real
 * pitch on the phone (ui/PanelGrid.kt), so the same typed size is
 * the same visual outer size in any tile, whatever that tile's own
 * rectangle or content scale is. Rendering measures the element's
 * natural (unscaled) size and scales its graphics layer by
 * target / natural per axis; neighbours never reflow, as before,
 * and live content whose natural size changes (a long track title,
 * say) is scaled to keep the chosen box, so its glyphs may distort.
 * The percent helpers above stay for the legacy permille an older
 * layout may still carry; no editor shows percent as the size now.
 */

/** One absolute outer size, hundredths of a cell per axis. */
data class ElementCells(val widthCenti: Int, val heightCenti: Int)

/** 625 as "6.25", 250 as "2.5", 600 as "6", 10 as "0.1": trimmed. */
fun elementCellsText(centi: Int): String {
    val sign = if (centi < 0) "-" else ""
    val absolute = kotlin.math.abs(centi)
    val fraction = absolute % 100
    return when {
        fraction == 0 -> "$sign${absolute / 100}"
        fraction % 10 == 0 -> "$sign${absolute / 100}.${fraction / 10}"
        else -> "$sign${absolute / 100}.${fraction.toString().padStart(2, '0')}"
    }
}

/** "Graph · size 6.25 × 2.5 cells": which element, then width by height. */
fun elementCellSizeText(label: String, cells: ElementCells): String =
    "$label · size ${elementCellsText(cells.widthCenti)} × " +
        "${elementCellsText(cells.heightCenti)} cells"

/**
 * A typed cell size back to hundredths, or null when it is not one.
 * "6.25", "6,25" (a decimal keyboard's own separator in some
 * locales), "6", "6." and a trailing "cells" are all the same ask;
 * a sign, letters, a second separator, more than the two decimals
 * hundredths can hold, or anything outside 0.10..[maxCenti] is
 * refused rather than rounded or clamped behind the user's back.
 */
fun parseElementCells(raw: String, maxCenti: Int): Int? {
    var text = raw.trim()
    for (suffix in listOf("cells", "cell")) {
        if (text.endsWith(suffix, ignoreCase = true)) {
            text = text.dropLast(suffix.length).trim()
            break
        }
    }
    if (text.isEmpty()) return null
    val separator = text.indexOfFirst { it == '.' || it == ',' }
    val whole = if (separator < 0) text else text.substring(0, separator)
    val fraction = if (separator < 0) "" else text.substring(separator + 1)
    if (whole.isEmpty() || whole.length > 6 || !whole.all { it in '0'..'9' } ||
        fraction.length > 2 || !fraction.all { it in '0'..'9' }
    ) {
        return null
    }
    val centi = whole.toInt() * 100 + fraction.padEnd(2, '0').toIntOrNull().let {
        if (fraction.isEmpty()) 0 else it ?: 0
    }
    return centi.takeIf { it in MIN_ELEMENT_CELLS_CENTI..maxCenti }
}

/**
 * The visual outer size in pixels of an element whose natural
 * (unscaled) size was measured: the absolute cells at the grid's
 * real cell size when they are set, the legacy permille of the
 * natural size when they are not, and the natural size itself for
 * an element nobody moved. This is the one rule the panel, both
 * phone editors and the phone-rendered bounds all draw by.
 */
fun visualElementSizePx(
    offset: ElementOffset?,
    naturalWidthPx: Float,
    naturalHeightPx: Float,
    cellWidthPx: Float,
    cellHeightPx: Float,
): Pair<Float, Float> {
    val widthCenti = offset?.widthCellsCenti
    val heightCenti = offset?.heightCellsCenti
    return if (widthCenti != null && heightCenti != null &&
        cellWidthPx > 0f && cellHeightPx > 0f
    ) {
        widthCenti / 100f * cellWidthPx to heightCenti / 100f * cellHeightPx
    } else {
        naturalWidthPx * (offset?.scaleX ?: DEFAULT_ELEMENT_SCALE) / 1000f to
            naturalHeightPx * (offset?.scaleY ?: DEFAULT_ELEMENT_SCALE) / 1000f
    }
}

/**
 * The graphics-layer scale that enforces [visualElementSizePx] on a
 * measured natural size. A natural size of nothing cannot be scaled
 * to a box, so it keeps 1 rather than an infinite layer.
 */
fun visualElementScale(
    offset: ElementOffset?,
    naturalWidthPx: Float,
    naturalHeightPx: Float,
    cellWidthPx: Float,
    cellHeightPx: Float,
): Pair<Float, Float> {
    val (visualWidth, visualHeight) = visualElementSizePx(
        offset, naturalWidthPx, naturalHeightPx, cellWidthPx, cellHeightPx,
    )
    return (if (naturalWidthPx > 0f) visualWidth / naturalWidthPx else 1f) to
        (if (naturalHeightPx > 0f) visualHeight / naturalHeightPx else 1f)
}

/**
 * The size an editor shows for a measured element, in cells: the
 * stored absolute size exactly when there is one, otherwise the
 * measured visual size (default or legacy permille) converted at
 * the real cell size. Deliberately unclamped — a legacy element
 * scaled past the stored bounds reads as what it is, and typing
 * that number back is refused in words, never silently clamped.
 */
fun measuredElementCells(
    offset: ElementOffset?,
    naturalWidthPx: Float,
    naturalHeightPx: Float,
    cellWidthPx: Float,
    cellHeightPx: Float,
): ElementCells {
    val widthCenti = offset?.widthCellsCenti
    val heightCenti = offset?.heightCellsCenti
    if (widthCenti != null && heightCenti != null) {
        return ElementCells(widthCenti, heightCenti)
    }
    val (visualWidth, visualHeight) = visualElementSizePx(
        offset, naturalWidthPx, naturalHeightPx, cellWidthPx, cellHeightPx,
    )
    fun centi(visualPx: Float, cellPx: Float): Int =
        if (cellPx <= 0f) 0 else kotlin.math.round(visualPx / cellPx * 100f).toInt()
    return ElementCells(centi(visualWidth, cellWidthPx), centi(visualHeight, cellHeightPx))
}

/**
 * A corner-handle drag in v0.7.8's terms: the corner moved
 * [dxPx]/[dyPx] tile pixels from where the drag began, so the new
 * absolute size is the visual size the drag started from plus that
 * movement, in cells, held to the stored bounds (a drag clamps,
 * where typed input is refused). Any resize writes absolute cells
 * and resets the legacy scales, so one entry never carries two
 * sizes; the offset itself never moves while resizing.
 */
fun resizedElementCells(
    start: ElementOffset,
    dxPx: Float,
    dyPx: Float,
    startVisualWidthPx: Float,
    startVisualHeightPx: Float,
    cellWidthPx: Float,
    cellHeightPx: Float,
): ElementOffset {
    if (cellWidthPx <= 0f || cellHeightPx <= 0f) return start
    fun centi(visualPx: Float, cellPx: Float, max: Int): Int =
        kotlin.math.round(visualPx / cellPx * 100f).toInt()
            .coerceIn(MIN_ELEMENT_CELLS_CENTI, max)
    return start.copy(
        scaleX = DEFAULT_ELEMENT_SCALE,
        scaleY = DEFAULT_ELEMENT_SCALE,
        widthCellsCenti = centi(
            startVisualWidthPx + dxPx, cellWidthPx, MAX_ELEMENT_WIDTH_CELLS_CENTI,
        ),
        heightCellsCenti = centi(
            startVisualHeightPx + dyPx, cellHeightPx, MAX_ELEMENT_HEIGHT_CELLS_CENTI,
        ),
    )
}
