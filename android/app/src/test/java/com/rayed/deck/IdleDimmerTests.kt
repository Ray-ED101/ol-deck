package com.rayed.deck

import com.rayed.deck.util.IDLE_DIM_TIMEOUT_MS
import com.rayed.deck.util.IdleDimmer
import com.rayed.deck.util.IdleTouch
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class IdleDimmerTests {

    private val minute = 60_000L

    @Test
    fun `dims after five untouched minutes and not before`() {
        assertEquals(5 * minute, IDLE_DIM_TIMEOUT_MS)
        val dimmer = IdleDimmer(startedAtMs = 1_000L)
        assertFalse(dimmer.update(1_000L, dialogOpen = false))
        assertFalse(dimmer.update(1_000L + 5 * minute - 1, dialogOpen = false))
        assertTrue(dimmer.update(1_000L + 5 * minute, dialogOpen = false))
        // And it stays dimmed until touched.
        assertTrue(dimmer.update(1_000L + 60 * minute, dialogOpen = false))
    }

    @Test
    fun `any panel touch resets the timer`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        // A tap, then a swipe, then a slider drag: each reaches the
        // panel (nothing consumed) and starts the five minutes again.
        listOf(IdleTouch.DOWN, IdleTouch.UP).forEach {
            assertFalse(dimmer.onTouch(it, 4 * minute))
        }
        assertFalse(dimmer.update(8 * minute, dialogOpen = false))
        listOf(
            IdleTouch.DOWN,
            IdleTouch.MOVE,
            IdleTouch.MOVE,
            IdleTouch.UP,
        ).forEach { assertFalse(dimmer.onTouch(it, 8 * minute)) }
        assertFalse(dimmer.update(12 * minute, dialogOpen = false))
        assertTrue(dimmer.update(13 * minute, dialogOpen = false))
    }

    @Test
    fun `the waking gesture is swallowed whole`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        assertTrue(dimmer.update(5 * minute, dialogOpen = false))
        // A drag on the dimmed panel only wakes it: the down, every move,
        // a second finger and the lift are all consumed, so no control,
        // slider or pager underneath can act on any of it.
        assertTrue(dimmer.onTouch(IdleTouch.DOWN, 6 * minute))
        assertFalse(dimmer.isDimmed)
        assertTrue(dimmer.onTouch(IdleTouch.MOVE, 6 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.POINTER_DOWN, 6 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.MOVE, 6 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.POINTER_UP, 6 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.UP, 6 * minute))
        // The next touch is a real one again.
        assertFalse(dimmer.onTouch(IdleTouch.DOWN, 6 * minute))
        assertFalse(dimmer.onTouch(IdleTouch.UP, 6 * minute))
    }

    @Test
    fun `a cancelled waking gesture does not swallow the next touch`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        assertTrue(dimmer.update(5 * minute, dialogOpen = false))
        assertTrue(dimmer.onTouch(IdleTouch.DOWN, 5 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.CANCEL, 5 * minute))
        assertFalse(dimmer.onTouch(IdleTouch.DOWN, 5 * minute))
        assertFalse(dimmer.onTouch(IdleTouch.UP, 5 * minute))
    }

    @Test
    fun `waking starts a full five minutes again`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        assertTrue(dimmer.update(30 * minute, dialogOpen = false))
        assertTrue(dimmer.onTouch(IdleTouch.DOWN, 30 * minute))
        assertTrue(dimmer.onTouch(IdleTouch.UP, 30 * minute))
        assertFalse(dimmer.update(34 * minute, dialogOpen = false))
        assertTrue(dimmer.update(35 * minute, dialogOpen = false))
    }

    @Test
    fun `an open dialog never dims and holds the timer`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        // Lock or unpair confirmation left open far past the timeout.
        assertFalse(dimmer.update(4 * minute, dialogOpen = true))
        assertFalse(dimmer.update(30 * minute, dialogOpen = true))
        assertFalse(dimmer.isDimmed)
        // The full timeout runs from when it closes, not from the touch
        // that opened it.
        assertFalse(dimmer.update(34 * minute, dialogOpen = false))
        assertTrue(dimmer.update(35 * minute, dialogOpen = false))
    }

    @Test
    fun `a finger held down does not dim under itself`() {
        val dimmer = IdleDimmer(startedAtMs = 0L)
        assertFalse(dimmer.onTouch(IdleTouch.DOWN, 0L))
        assertFalse(dimmer.update(10 * minute, dialogOpen = false))
        assertFalse(dimmer.onTouch(IdleTouch.UP, 10 * minute))
        assertTrue(dimmer.update(15 * minute, dialogOpen = false))
    }
}
