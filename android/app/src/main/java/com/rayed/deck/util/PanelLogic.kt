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
