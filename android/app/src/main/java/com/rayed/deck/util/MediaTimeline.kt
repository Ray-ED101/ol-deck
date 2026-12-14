package com.rayed.deck.util

/**
 * Now-playing timeline maths, pure so the boundaries can be unit tested.
 * The PC reports a position and duration about once a second; between
 * polls a playing track is interpolated from that report, and the next
 * poll always wins, so the bar can drift for at most one poll and never
 * claims precision the PC did not send.
 */

/** Longer than any track or film; past this the report is not a timeline. */
const val MAX_MEDIA_DURATION_MS = 7L * 24L * 60L * 60L * 1_000L

/** A sanitised timeline: a real duration with the position inside it. */
data class MediaTimeline(val positionMs: Long, val durationMs: Long)

/**
 * The timeline a report really carries, or null. An older agent sends
 * neither field, many apps send no duration, and a zero, negative or
 * absurd duration is no timeline at all; a position outside a real
 * duration clamps into it rather than drawing past the end.
 */
fun mediaTimeline(positionMs: Long?, durationMs: Long?): MediaTimeline? {
    val duration = durationMs?.takeIf { it in 1..MAX_MEDIA_DURATION_MS } ?: return null
    val position = positionMs ?: return null
    return MediaTimeline(position.coerceIn(0L, duration), duration)
}

/**
 * Where the track is [elapsedMs] after the poll that reported
 * [timeline]: advanced by that long while playing, held still while
 * paused, and never outside the track. A clock that appears to run
 * backwards advances nothing.
 */
fun interpolatedPositionMs(
    timeline: MediaTimeline,
    isPlaying: Boolean,
    elapsedMs: Long,
): Long = if (!isPlaying) {
    timeline.positionMs
} else {
    (timeline.positionMs + elapsedMs.coerceAtLeast(0L)).coerceIn(0L, timeline.durationMs)
}

/** How far along the bar a position sits, 0 to 1. */
fun timelineFraction(positionMs: Long, durationMs: Long): Float =
    if (durationMs <= 0L) {
        0f
    } else {
        (positionMs.toDouble() / durationMs.toDouble()).coerceIn(0.0, 1.0).toFloat()
    }

/**
 * The position a touch at [x] across a seek bar [width] wide means. The
 * thumb travel is the volume slider's ([SliderMath]), so both bars on
 * the panel answer a finger the same way, ends included.
 */
fun seekPositionMs(x: Float, width: Float, thumbRadius: Float, durationMs: Long): Long {
    if (durationMs <= 0L) return 0L
    val fraction = SliderMath.valueForPosition(x, width, thumbRadius) / SliderMath.MAX
    return (fraction.toDouble() * durationMs.toDouble()).toLong().coerceIn(0L, durationMs)
}

/** "0:00", "3:07", and "1:02:03" once a film runs past the hour. */
fun formatMediaTime(milliseconds: Long): String {
    val seconds = milliseconds.coerceAtLeast(0L) / 1_000L
    val hours = seconds / 3_600L
    val minutes = (seconds % 3_600L) / 60L
    val rest = seconds % 60L
    return if (hours > 0L) {
        "%d:%02d:%02d".format(hours, minutes, rest)
    } else {
        "%d:%02d".format(minutes, rest)
    }
}
