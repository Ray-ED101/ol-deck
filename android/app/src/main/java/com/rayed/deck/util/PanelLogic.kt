package com.rayed.deck.util

import kotlin.math.roundToInt

/**
 * Pure display decisions for the panel, kept out of the UI so the
 * boundaries can be unit tested without a phone.
 */

/** How full the PC's memory is, as the panel colours it. */
enum class MemoryLevel { NORMAL, HIGH, CRITICAL }

/** Used memory as a clamped percentage; a PC reporting no total reads 0. */
fun memoryPercent(usedBytes: Long, totalBytes: Long): Double =
    if (totalBytes <= 0L) {
        0.0
    } else {
        (usedBytes.toDouble() * 100.0 / totalBytes.toDouble()).coerceIn(0.0, 100.0)
    }

/**
 * Green below 75%, amber from 75% to 89%, red from 90%.
 *
 * The thresholds apply to the rounded percentage the panel actually
 * shows (the same rounding as [Format.percent]), so a card can never
 * read "90%" in amber or "74%" in red.
 */
fun memoryLevel(percent: Double): MemoryLevel =
    when (percent.coerceIn(0.0, 100.0).roundToInt()) {
        in 90..100 -> MemoryLevel.CRITICAL
        in 75..89 -> MemoryLevel.HIGH
        else -> MemoryLevel.NORMAL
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
