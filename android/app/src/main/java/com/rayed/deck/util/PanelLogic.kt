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
 * Normal below 75%, high from 75% to 89%, critical from 90%. Memory and
 * storage share the thresholds, so amber and red mean the same thing
 * everywhere on the panel; only the normal colour differs (green memory,
 * blue storage, in ui/Components.kt).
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
 * Typing and settings are portrait, the panel alone is landscape.
 * Settings open over a paired panel still turns portrait — the panel
 * stays composed underneath, so its page, connection and polling are
 * exactly where they were when settings close.
 */
fun deckOrientation(
    hasFirstName: Boolean,
    paired: Boolean,
    settingsOpen: Boolean,
): DeckOrientation =
    if (hasFirstName && paired && !settingsOpen) {
        DeckOrientation.LANDSCAPE
    } else {
        DeckOrientation.PORTRAIT
    }
