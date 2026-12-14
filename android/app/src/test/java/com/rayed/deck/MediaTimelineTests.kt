package com.rayed.deck

import com.rayed.deck.util.MAX_MEDIA_DURATION_MS
import com.rayed.deck.util.MediaTimeline
import com.rayed.deck.util.formatMediaTime
import com.rayed.deck.util.interpolatedPositionMs
import com.rayed.deck.util.mediaTimeline
import com.rayed.deck.util.seekPositionMs
import com.rayed.deck.util.timelineFraction
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class MediaTimelineTests {

    @Test
    fun `only a real duration with a position is a timeline`() {
        assertEquals(MediaTimeline(30_000L, 180_000L), mediaTimeline(30_000L, 180_000L))
        // An older agent, an app with no timeline, a live stream.
        assertNull(mediaTimeline(null, null))
        assertNull(mediaTimeline(30_000L, null))
        assertNull(mediaTimeline(null, 180_000L))
        assertNull(mediaTimeline(0L, 0L))
        assertNull(mediaTimeline(0L, -5L))
        assertNull(mediaTimeline(0L, MAX_MEDIA_DURATION_MS + 1))
        // A position outside the track clamps into it.
        assertEquals(MediaTimeline(0L, 180_000L), mediaTimeline(-9L, 180_000L))
        assertEquals(MediaTimeline(180_000L, 180_000L), mediaTimeline(999_000L, 180_000L))
    }

    @Test
    fun `a playing track interpolates between polls and a paused one holds`() {
        val timeline = MediaTimeline(30_000L, 180_000L)
        assertEquals(30_000L, interpolatedPositionMs(timeline, true, 0L))
        assertEquals(30_750L, interpolatedPositionMs(timeline, true, 750L))
        assertEquals(30_000L, interpolatedPositionMs(timeline, false, 60_000L))
        // Never past the end, and a clock appearing to run backwards
        // advances nothing; the next poll corrects either way.
        assertEquals(180_000L, interpolatedPositionMs(timeline, true, 999_000L))
        assertEquals(30_000L, interpolatedPositionMs(timeline, true, -500L))
    }

    @Test
    fun `seek touches use the slider travel and clamp to the track`() {
        // A 224-wide bar with a 12-radius thumb travels 12..212, as in
        // the volume slider tests, so these positions are exact.
        val duration = 200_000L
        assertEquals(0L, seekPositionMs(12f, 224f, 12f, duration))
        assertEquals(100_000L, seekPositionMs(112f, 224f, 12f, duration))
        assertEquals(50_000L, seekPositionMs(62f, 224f, 12f, duration))
        assertEquals(duration, seekPositionMs(212f, 224f, 12f, duration))
        assertEquals(0L, seekPositionMs(-80f, 224f, 12f, duration))
        assertEquals(duration, seekPositionMs(900f, 224f, 12f, duration))
        assertEquals(0L, seekPositionMs(112f, 224f, 12f, 0L))
    }

    @Test
    fun `fractions and times read plainly`() {
        assertEquals(0f, timelineFraction(0L, 180_000L), 0.001f)
        assertEquals(0.5f, timelineFraction(90_000L, 180_000L), 0.001f)
        assertEquals(1f, timelineFraction(999_000L, 180_000L), 0.001f)
        assertEquals(0f, timelineFraction(1L, 0L), 0.001f)
        assertEquals("0:00", formatMediaTime(0L))
        assertEquals("0:09", formatMediaTime(9_999L))
        assertEquals("3:07", formatMediaTime(187_000L))
        assertEquals("1:02:03", formatMediaTime(3_723_000L))
        assertEquals("0:00", formatMediaTime(-5L))
    }
}
