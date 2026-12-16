package com.rayed.deck.util

import kotlin.math.roundToInt

/**
 * Pure display decisions for the panel, kept out of the UI so the
 * boundaries can be unit tested without a phone.
 */

/** How full something on the PC is, as the panel colours it. */
enum class UsageLevel { NORMAL, HIGH, CRITICAL }

/** Used as a clamped percentage; a PC reporting no total reads 0. */
fun usedPercent(usedBytes: Long, totalBytes: Long): Double =
    if (totalBytes <= 0L) {
        0.0
    } else {
        (usedBytes.toDouble() * 100.0 / totalBytes.toDouble()).coerceIn(0.0, 100.0)
    }

/**
 * Normal below 75%, high from 75% to 89%, critical from 90%. CPU, memory and
 * storage share the thresholds, so amber and red mean the same thing
 * everywhere on the panel; only the normal colour differs (green memory,
 * the accent for CPU and storage, in ui/Components.kt).
 *
 * The thresholds apply to the rounded percentage the panel actually
 * shows (the same rounding as [Format.percent]), so a card can never
 * read "90%" in amber or "74%" in red.
 */
fun usageLevel(percent: Double): UsageLevel =
    when (percent.coerceIn(0.0, 100.0).roundToInt()) {
        in 90..100 -> UsageLevel.CRITICAL
        in 75..89 -> UsageLevel.HIGH
        else -> UsageLevel.NORMAL
    }

/**
 * Where the rounded percentage changes level: 74.5% reads "75" and
 * 89.5% reads "90", so a graph coloured at exactly these crossings
 * can never disagree with the number above it.
 */
private val USAGE_BOUNDARIES = listOf(74.5, 89.5)

/** One straight piece of a usage graph, all of it at one [level]. */
data class UsageGraphSegment(
    /** Fractional sample indexes, so a crossing sits between polls. */
    val fromIndex: Double,
    val fromPercent: Double,
    val toIndex: Double,
    val toPercent: Double,
    val level: UsageLevel,
)

/**
 * A percentage history split where it crosses the stress boundaries,
 * interpolated between polls, so only the part of the line that was
 * actually high or critical wears those colours and the rest of the
 * history never flips because the current poll is hot. Values clamp
 * to 0-100 and a non-finite poll reads as 0, as the cards draw them.
 * Fewer than two samples is no line at all.
 */
fun usageGraphSegments(values: List<Double>): List<UsageGraphSegment> {
    if (values.size < 2) return emptyList()
    val clean = values.map { if (it.isFinite()) it.coerceIn(0.0, 100.0) else 0.0 }
    val segments = mutableListOf<UsageGraphSegment>()
    for (index in 0 until clean.size - 1) {
        val from = clean[index]
        val to = clean[index + 1]
        val cuts = mutableListOf(0.0, 1.0)
        if (from != to) {
            USAGE_BOUNDARIES.forEach { boundary ->
                val at = (boundary - from) / (to - from)
                if (at > 0.0 && at < 1.0) cuts += at
            }
        }
        val sorted = cuts.sorted()
        for (piece in 0 until sorted.size - 1) {
            val start = sorted[piece]
            val end = sorted[piece + 1]
            if (end <= start) continue
            fun at(fraction: Double) = from + (to - from) * fraction
            segments += UsageGraphSegment(
                fromIndex = index + start,
                fromPercent = at(start),
                toIndex = index + end,
                toPercent = at(end),
                // The middle decides: an endpoint exactly on a
                // boundary belongs to neither side more than the other.
                level = usageLevel(at((start + end) / 2.0)),
            )
        }
    }
    return segments
}

/**
 * Where a graph value sits, from the top, with [inset] kept clear at
 * both ends. Before v0.7.2 a 0 sat exactly on the canvas's bottom
 * edge and a 100 on its top, so half the stroke was clipped away
 * and an idle CPU's line all but vanished into the card's padding —
 * one real way "CPU data is not visible" on the phone. The inset is
 * the stroke, so the whole line is inside the graph at every level.
 */
fun graphY(value: Double, top: Double, height: Float, inset: Float): Float {
    val safeTop = top.coerceAtLeast(1.0)
    val safeInset = inset.coerceIn(0f, height / 2f)
    val fraction = (value / safeTop).coerceIn(0.0, 1.0).toFloat()
    return safeInset + (1f - fraction) * (height - safeInset * 2f)
}

/**
 * The history a level graph draws: the real history, or the one real
 * current reading when no history has arrived yet, so a card whose
 * number is showing never shows an empty graph beside it. A missing
 * current reading invents nothing.
 */
fun graphHistory(history: List<Double>, current: Double?): List<Double> =
    history.ifEmpty { listOfNotNull(current) }

/**
 * Position <-> value math for the volume slider.
 *
 * The thumb centre travels between one thumb radius from each end of
 * the track, so the whole thumb stays inside the card at 0 and 100.
 * Positions outside that travel clamp to the ends, which is what makes
 * tapping anywhere in the tall hit area set the nearest level.
 * All distances are in the same unit (pixels in the UI).
 */
object SliderMath {

    const val MIN = 0f
    const val MAX = 100f

    /** The level a touch at [x] across a track [width] wide means. */
    fun valueForPosition(x: Float, width: Float, thumbRadius: Float): Float {
        val travel = width - thumbRadius * 2f
        if (travel <= 0f) return MIN
        val fraction = ((x - thumbRadius) / travel).coerceIn(0f, 1f)
        return MIN + fraction * (MAX - MIN)
    }

    /** Where the thumb centre sits for [value] on a track [width] wide. */
    fun centerForValue(value: Float, width: Float, thumbRadius: Float): Float {
        val travel = width - thumbRadius * 2f
        if (travel <= 0f) return width / 2f
        val fraction = (value.coerceIn(MIN, MAX) - MIN) / (MAX - MIN)
        return thumbRadius + fraction * travel
    }

    /**
     * The mixer's vertical fader: the same travel, read from the top,
     * so the top of the track is 100 and the bottom 0, as a fader is.
     */
    fun valueForVerticalPosition(y: Float, height: Float, thumbRadius: Float): Float =
        MAX - valueForPosition(y, height, thumbRadius)

    /** Where a vertical thumb centre sits, from the top. */
    fun centerForVerticalValue(value: Float, height: Float, thumbRadius: Float): Float =
        centerForValue(MAX - value.coerceIn(MIN, MAX), height, thumbRadius)
}

/**
 * The three pages in swipe order: System, then Home in the middle,
 * then Controls. There are no navigation buttons; swiping is the only
 * way between pages, and the dots under the grid only say where the
 * swipe landed.
 */
enum class PanelPage { SYSTEM, HOME, CONTROLS }

/** The panel opens on Home, the middle page, a swipe from either side. */
val INITIAL_PANEL_PAGE_INDEX: Int = PanelPage.entries.indexOf(PanelPage.HOME)

/**
 * One dot per page, true for the page showing. A pager position
 * outside the pages (mid-swipe bookkeeping, a page count that shrank)
 * clamps to the nearest real page rather than lighting none.
 */
fun pageDots(currentPage: Int, pageCount: Int = PanelPage.entries.size): List<Boolean> {
    if (pageCount <= 0) return emptyList()
    val current = currentPage.coerceIn(0, pageCount - 1)
    return List(pageCount) { it == current }
}

/** Which way up a screen is held; the activity maps these to Android's. */
enum class DeckOrientation { PORTRAIT, LANDSCAPE }

/**
 * Typing and settings are portrait; the panel and its layout editor
 * are landscape. Settings open over a paired panel still turns
 * portrait — the panel stays composed underneath, so its page,
 * connection and polling are exactly where they were when settings
 * close — and the editor, opened from settings, turns it back, because
 * a layout is judged at the size it will live at.
 */
fun deckOrientation(
    hasFirstName: Boolean,
    paired: Boolean,
    settingsOpen: Boolean,
    editorOpen: Boolean = false,
): DeckOrientation =
    if (hasFirstName && paired && (editorOpen || !settingsOpen)) {
        DeckOrientation.LANDSCAPE
    } else {
        DeckOrientation.PORTRAIT
    }

/**
 * Cycling pages (v0.7.8), as pure mapping over one sentinel page at
 * each end of the pager. The real pages — the visible core pages and every
 * extra, in panel order — sit at virtual 1..n; virtual 0 draws the
 * last real page and virtual n+1 the first, so a swipe right on the
 * first page or left on the last travels onto a real drawing of the
 * page it means, and once that swipe settles the pager is put back
 * on the real copy without animation. Dots, the start page and the
 * page a virtual position draws all answer from here, so they can
 * never disagree; the layout editor keeps its page chips, which name
 * the same pages in the same order.
 */

/** Virtual pages for [realCount] real ones: the real pages and two sentinels. */
fun cyclingPageCount(realCount: Int): Int =
    if (realCount <= 0) 0 else realCount + 2

/** The virtual page a real one lives at, held to the real pages. */
fun cyclingVirtualPage(realPage: Int, realCount: Int): Int =
    if (realCount <= 0) 0 else realPage.coerceIn(0, realCount - 1) + 1

/**
 * The real page a virtual position draws: the sentinels wrap, and a
 * position outside the virtual pages (a page count that shrank under
 * the pager) clamps to the nearest sentinel's page rather than none.
 */
fun cyclingRealPage(virtualPage: Int, realCount: Int): Int {
    if (realCount <= 0) return 0
    val virtual = virtualPage.coerceIn(0, realCount + 1)
    return when (virtual) {
        0 -> realCount - 1
        realCount + 1 -> 0
        else -> virtual - 1
    }
}

/**
 * Where a settled pager must be put back to, or null when it is
 * already on a real page: a sentinel corrects to the real copy of
 * the page it drew, and a position a shrunken page count left
 * outside corrects the same way, so the panel never rests on a
 * sentinel or a page that no longer exists.
 */
fun cyclingSettledCorrection(virtualPage: Int, realCount: Int): Int? {
    if (realCount <= 0) return null
    if (virtualPage in 1..realCount) return null
    return cyclingVirtualPage(cyclingRealPage(virtualPage, realCount), realCount)
}

/**
 * The pager mapping with the user's page-cycle choice applied. On is
 * the sentinel mapping above, exactly. Off has no sentinels at all:
 * virtual and real pages are one, so the pager itself gives hard
 * first and last ends, and dots, the start page, extra pages and the
 * slider holds (which disable the whole pager) answer from the same
 * numbers either way.
 */
fun panelPageCount(realCount: Int, cycleEnabled: Boolean): Int =
    // One visible page never cycles, whatever the setting says.
    if (cycleEnabled && realCount > 1) cyclingPageCount(realCount)
    else realCount.coerceAtLeast(0)

fun panelVirtualPage(realPage: Int, realCount: Int, cycleEnabled: Boolean): Int =
    if (cycleEnabled && realCount > 1) {
        cyclingVirtualPage(realPage, realCount)
    } else if (realCount <= 0) {
        0
    } else {
        realPage.coerceIn(0, realCount - 1)
    }

fun panelRealPage(virtualPage: Int, realCount: Int, cycleEnabled: Boolean): Int =
    if (cycleEnabled && realCount > 1) {
        cyclingRealPage(virtualPage, realCount)
    } else if (realCount <= 0) {
        0
    } else {
        virtualPage.coerceIn(0, realCount - 1)
    }

/**
 * Where a settled pager must be put back to, or null where it rests
 * well: a sentinel while cycling, and only a position a shrunken page
 * count left outside while not — a hard end is a real page and is
 * never corrected away.
 */
fun panelSettledCorrection(
    virtualPage: Int,
    realCount: Int,
    cycleEnabled: Boolean,
): Int? {
    if (cycleEnabled && realCount > 1) {
        return cyclingSettledCorrection(virtualPage, realCount)
    }
    if (realCount <= 0 || virtualPage in 0 until realCount) return null
    return virtualPage.coerceIn(0, realCount - 1)
}

/**
 * The pager's continuous real-page position while a finger (or the
 * settle) is moving it: current page plus its offset fraction, with
 * the cycle sentinels read as the page past either end (last+1 is the
 * first again, -1 the last), so the dots can follow a wrapping swipe
 * instead of jumping. Cycle off clamps to the hard ends. Reduced
 * animation passes a zero fraction, and the pill simply rests on the
 * current page.
 */
fun panelPagePosition(
    virtualPage: Int,
    offsetFraction: Float,
    realCount: Int,
    cycleEnabled: Boolean,
): Float {
    if (realCount <= 1) return 0f
    val fraction = offsetFraction.takeIf { it.isFinite() }?.coerceIn(-0.5f, 0.5f) ?: 0f
    return if (cycleEnabled) {
        (virtualPage - 1 + fraction).coerceIn(-1f, realCount.toFloat())
    } else {
        (virtualPage + fraction).coerceIn(0f, (realCount - 1).toFloat())
    }
}

/** One drawn piece of the page pill, in dot pitches from the first centre. */
data class PagePillSegment(val left: Float, val width: Float)

/** Half the resting pill (16dp) in dot pitches (15dp). */
const val PAGE_PILL_HALF_PITCHES = 8f / 15f

/**
 * The selected pill at a continuous [position], worm-style: the
 * leading edge stretches to the next dot over the first half of a
 * swipe and the trailing edge catches up over the second, so it
 * slides and stretches with the finger and rests exactly on a dot.
 * While cycling, a piece past either end wraps to the other, so a
 * last-to-first swipe grows in from the left as it leaves the right.
 * The wrap shifts by the whole drawn track, not by the page count:
 * the 16dp pill is a little wider than the 15dp pitch, so a copy a
 * page count away overlapped the far end by that difference and left
 * a 1dp strip there at rest on the first or last page. A settled
 * sentinel is the page it stands for, so at rest there is exactly
 * one pill. One page has no dots and no pill.
 */
fun pagePillSegments(
    position: Float,
    realCount: Int,
    cycleEnabled: Boolean,
): List<PagePillSegment> {
    if (realCount <= 1) return emptyList()
    val p = if (cycleEnabled) {
        when (val bounded = position.coerceIn(-1f, realCount.toFloat())) {
            -1f -> (realCount - 1).toFloat()
            realCount.toFloat() -> 0f
            else -> bounded
        }
    } else {
        position.coerceIn(0f, (realCount - 1).toFloat())
    }
    val base = kotlin.math.floor(p)
    val t = p - base
    val half = PAGE_PILL_HALF_PITCHES
    val left = base - half + if (t <= 0.5f) 0f else (t - 0.5f) * 2f
    val right = base + half + minOf(t * 2f, 1f)
    val trackLeft = -half
    val trackRight = (realCount - 1) + half
    val track = trackRight - trackLeft
    val shifts = if (cycleEnabled) listOf(-track, 0f, track) else listOf(0f)
    return shifts.mapNotNull { shift ->
        val from = maxOf(left + shift, trackLeft)
        val to = minOf(right + shift, trackRight)
        if (to - from > 0.001f) PagePillSegment(from, to - from) else null
    }
}

/**
 * The subtitle a tile shows: the user's own, or none. The editors'
 * static sample used to invent "Sample subtitle" on a tile the user
 * gave none, crowding Storage and Top processes with a line the live
 * panel never draws; a sample now shows the tile as it will live.
 * A stored subtitle offset is untouched either way — write a subtitle
 * and its element is back where it was put.
 */
fun shownTileSubtitle(subtitleOverride: String?): String? =
    subtitleOverride?.takeIf { it.isNotBlank() }

/** How much of Storage a tile of one height can draw without overlap. */
data class StorageFit(val visibleDrives: Int, val showTotals: Boolean)

/**
 * Storage rows that really fit [heightDp], pure so the screenshot
 * case can be tested: the editors used to force four drives plus a
 * sample subtitle and "+1 more" into any height, and the weighted
 * rows painted their bars across the next drive's text. The budget
 * is the card's own drawing — 12dp padding top and bottom, the title,
 * each row's text line, 4dp, its bar, 8dp between rows, a subtitle
 * only when the user wrote one, and the "+N more" line whenever a
 * drive is left over — at the tile's content [scale] for text and
 * bars. Fewer drives are shown and the rest counted, never squeezed;
 * one drive always shows, however small the tile was made. The
 * used-of-total line under each bar stands only where two drives or
 * fewer and the whole of it fits.
 */
fun storageFit(
    heightDp: Float,
    scale: Float,
    totalDrives: Int,
    hasSubtitle: Boolean,
): StorageFit {
    if (totalDrives <= 0) return StorageFit(0, false)
    val s = scale.coerceIn(0.5f, 3f)
    val title = 14f * s + 4f
    val line = 15f * s + 2f
    val row = 16f * s + 4f + 6f * s
    val totalLine = 4f + 14f * s
    fun needed(visible: Int, totals: Boolean): Float =
        24f + title + visible * row + (visible - 1).coerceAtLeast(0) * 8f +
            (if (totals) visible * totalLine else 0f) +
            (if (hasSubtitle) line else 0f) +
            (if (visible < totalDrives) line else 0f)
    val visible = (minOf(totalDrives, 10) downTo 1)
        .firstOrNull { needed(it, totals = false) <= heightDp } ?: 1
    return StorageFit(
        visibleDrives = visible,
        showTotals = visible <= 2 && visible == totalDrives &&
            needed(visible, totals = true) <= heightDp,
    )
}

/**
 * The CPU/GPU header's fixed slots, in dp at tile scale 1: the name
 * takes what is left, temperature and usage sit in right-aligned
 * slots of exactly these widths whatever their digits (or an absent
 * temperature) are, so the two cards line up at the same tile size.
 * One shared drawing (ui/Components.kt) reads these; a user's moved
 * or resized element still wins over the slot it starts in.
 */
const val HARDWARE_TEMPERATURE_SLOT_DP = 46f
const val HARDWARE_VALUE_SLOT_DP = 56f
const val HARDWARE_HEADER_GAP_DP = 8f
const val HARDWARE_VALUE_SP = 20f
const val HARDWARE_TEMPERATURE_SP = 13f

/** The card padding the header geometry below is measured inside. */
const val DECK_CARD_PADDING_X_DP = 16f
const val DECK_CARD_PADDING_Y_DP = 12f
const val HARDWARE_NAME_SP = 9f

/**
 * One CPU/GPU header laid out in dp: the figures' fixed slots at the
 * card's right edge and the name in exactly what is left. The slots
 * grow with [textScale] — the tile's content scale and the user's
 * text size and accessibility scale together, which is what the
 * glyphs in them grow with — so a larger text setting takes its room
 * from the name (drawn one line, ellipsised) rather than clipping a
 * figure inside a slot sized for smaller words. The gaps grow only
 * with the tile. Width-aware at the extreme: a small tile under a
 * large text and accessibility scale cannot hold the full slots, so
 * the slots and gaps share the card's content width in proportion
 * and the name gets nothing, instead of the row running past the
 * card and the last slot being measured into what is left.
 */
data class HardwareHeaderGeometry(
    val titleLeftDp: Float,
    val titleWidthDp: Float,
    val temperatureLeftDp: Float,
    val temperatureWidthDp: Float,
    val valueLeftDp: Float,
    val valueWidthDp: Float,
    val gapDp: Float,
)

fun hardwareHeaderGeometry(
    tileWidthDp: Float,
    grown: Float,
    textScale: Float,
): HardwareHeaderGeometry {
    val content = (tileWidthDp - DECK_CARD_PADDING_X_DP * 2f).coerceAtLeast(0f)
    val wantedGap = HARDWARE_HEADER_GAP_DP * grown
    val wantedTemperature = HARDWARE_TEMPERATURE_SLOT_DP * textScale
    val wantedValue = HARDWARE_VALUE_SLOT_DP * textScale
    val wanted = wantedGap * 2f + wantedTemperature + wantedValue
    val fit = if (wanted > content && wanted > 0f) content / wanted else 1f
    val gap = wantedGap * fit
    val temperatureWidth = wantedTemperature * fit
    val valueWidth = wantedValue * fit
    val right = tileWidthDp - DECK_CARD_PADDING_X_DP
    val valueLeft = right - valueWidth
    val temperatureLeft = valueLeft - gap - temperatureWidth
    return HardwareHeaderGeometry(
        titleLeftDp = DECK_CARD_PADDING_X_DP,
        titleWidthDp = (temperatureLeft - gap - DECK_CARD_PADDING_X_DP)
            .coerceAtLeast(0f),
        temperatureLeftDp = temperatureLeft,
        temperatureWidthDp = temperatureWidth,
        valueLeftDp = valueLeft,
        valueWidthDp = valueWidth,
        gapDp = gap,
    )
}

/**
 * A header element's stored transform as it is drawn: its size whole
 * and its move honoured wherever the element still fits, but the box
 * held inside the tile. Element offsets are permille away from a
 * default place, and a default can move — the CPU card's figures
 * stood large under the name before the shared CPU/GPU header put
 * them in the header's right-hand slots, so a move saved against the
 * old place can land the temperature and the percent past the card's
 * clip in the new one. (That is a mechanism, not a proven cause of
 * any one screenshot: the shared header, the sample readings and
 * the weighted name are the same for CPU and GPU, so empty slots on
 * one card beside a whole other are per-tile, and a stored transform
 * outside the tile is one such cause; a transform resized tiny is
 * another, and this clamp deliberately does not rewrite a size the
 * user chose.) The editors' drag clamp only ran while dragging,
 * against the default of its day, so the same promise is kept here
 * at draw time for the header: no stored move loses the name or a
 * reading behind the clip by its place alone. The stored entry is not rewritten — a
 * tile grown back into the room the move was made in shows it as
 * saved — and an element resized larger than the tile starts at its
 * edge, the most of it that can be shown.
 */
fun hardwareHeaderOffset(
    stored: ElementOffset?,
    tileWidthDp: Float,
    tileHeightDp: Float,
    defaultLeftDp: Float,
    defaultTopDp: Float,
    naturalWidthDp: Float,
    naturalHeightDp: Float,
    cellWidthDp: Float,
    cellHeightDp: Float,
): ElementOffset? {
    if (stored == null) return null
    // The visual outer box, absolute cells or legacy permille, in dp
    // by the one element-size rule (util/ElementSize.kt).
    val (visualWidth, visualHeight) = visualElementSizePx(
        stored, naturalWidthDp, naturalHeightDp, cellWidthDp, cellHeightDp,
    )
    fun axis(permille: Int, tile: Float, default: Float, visual: Float): Int {
        if (tile <= 0f) return permille
        val wanted = default + permille / 1000f * tile
        val kept = if (visual >= tile) {
            0f
        } else {
            wanted.coerceIn(0f, tile - visual)
        }
        return ((kept - default) / tile * 1000f).roundToInt()
    }
    return stored.copy(
        x = axis(stored.x, tileWidthDp, defaultLeftDp, visualWidth),
        y = axis(stored.y, tileHeightDp, defaultTopDp, visualHeight),
    )
}
