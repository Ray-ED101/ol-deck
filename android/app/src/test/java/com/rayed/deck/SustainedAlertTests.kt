package com.rayed.deck

import com.rayed.deck.util.SustainedAlert
import com.rayed.deck.util.SustainedAlertTracker
import com.rayed.deck.util.sustainedAlertText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class SustainedAlertTests {

    private val second = 1_000L

    @Test
    fun `thirty continuous hot seconds raise it and not a moment before`() {
        val tracker = SustainedAlertTracker()
        assertTrue(tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0).isEmpty())
        assertTrue(
            tracker.update(30 * second - 1, cpuPercent = 95.0, memoryPercent = 40.0)
                .isEmpty(),
        )
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(30 * second, cpuPercent = 90.0, memoryPercent = 40.0),
        )
    }

    @Test
    fun `a dip under ninety before the thirty seconds starts again`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 99.0, memoryPercent = 40.0)
        // One poll at 89.9: the load was not continuous, however hot.
        tracker.update(29 * second, cpuPercent = 89.9, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 99.0, memoryPercent = 40.0)
        assertTrue(tracker.update(59 * second, cpuPercent = 99.0, memoryPercent = 40.0).isEmpty())
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(60 * second, cpuPercent = 99.0, memoryPercent = 40.0),
        )
    }

    @Test
    fun `hysteresis holds a raised alert until eighty five`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        // Hovering in the eighties cannot flap it.
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(31 * second, cpuPercent = 86.0, memoryPercent = 40.0),
        )
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(32 * second, cpuPercent = 85.0, memoryPercent = 40.0),
        )
        assertTrue(tracker.update(33 * second, cpuPercent = 84.9, memoryPercent = 40.0).isEmpty())
    }

    @Test
    fun `dismissed stays hidden until the level clears`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        val raised = tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.dismiss(raised)
        // Still hot, then in the hysteresis band: still dismissed.
        assertTrue(tracker.update(90 * second, cpuPercent = 99.0, memoryPercent = 40.0).isEmpty())
        assertTrue(tracker.update(91 * second, cpuPercent = 86.0, memoryPercent = 40.0).isEmpty())
        tracker.update(92 * second, cpuPercent = 80.0, memoryPercent = 40.0)
        // Only a fresh thirty hot seconds after the clear raise it again.
        tracker.update(93 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        assertTrue(tracker.update(122 * second, cpuPercent = 95.0, memoryPercent = 40.0).isEmpty())
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(123 * second, cpuPercent = 95.0, memoryPercent = 40.0),
        )
    }

    @Test
    fun `cpu and memory are separate and can share the banner`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(5 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(
            listOf(SustainedAlert.CPU, SustainedAlert.MEMORY),
            tracker.update(35 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(
            "CPU and Memory at 90% or more for 30 seconds",
            sustainedAlertText(tracker.visible()),
        )
        // Memory clearing leaves the CPU alert standing.
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(36 * second, cpuPercent = 95.0, memoryPercent = 50.0),
        )
        assertEquals(
            "CPU at 90% or more for 30 seconds",
            sustainedAlertText(tracker.visible()),
        )
    }

    @Test
    fun `a disconnect forgets the clock`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 95.0)
        tracker.reset()
        // The gap was not thirty observed hot seconds.
        assertTrue(tracker.update(60 * second, cpuPercent = 95.0, memoryPercent = 95.0).isEmpty())
        assertEquals(
            listOf(SustainedAlert.CPU, SustainedAlert.MEMORY),
            tracker.update(90 * second, cpuPercent = 95.0, memoryPercent = 95.0),
        )
    }

    @Test
    fun `ten seconds from raising it dismisses itself and stays gone`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.drainNewlyRaised()
        assertEquals(40 * second, tracker.nextAutoDismissAtMs())
        // Polls of the same episode never move the deadline.
        tracker.update(35 * second, cpuPercent = 99.0, memoryPercent = 40.0)
        assertEquals(40 * second, tracker.nextAutoDismissAtMs())
        assertEquals(listOf(SustainedAlert.CPU), tracker.expire(40 * second - 1))
        assertTrue(tracker.expire(40 * second).isEmpty())
        assertNull(tracker.nextAutoDismissAtMs())
        // Still hot for minutes: the same episode never reappears.
        assertTrue(tracker.update(600 * second, cpuPercent = 99.0, memoryPercent = 40.0).isEmpty())
        assertTrue(tracker.drainNewlyRaised().isEmpty())
    }

    @Test
    fun `a poll after the ten seconds also finds it gone`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        assertTrue(tracker.update(40 * second, cpuPercent = 95.0, memoryPercent = 40.0).isEmpty())
    }

    @Test
    fun `one new episode is handed over once, never per poll`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        assertTrue(tracker.drainNewlyRaised().isEmpty())
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        assertEquals(listOf(SustainedAlert.CPU), tracker.drainNewlyRaised())
        tracker.update(31 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(32 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        assertTrue(tracker.drainNewlyRaised().isEmpty())
    }

    @Test
    fun `both raising in one poll are one handover`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 95.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 95.0)
        assertEquals(
            listOf(SustainedAlert.CPU, SustainedAlert.MEMORY),
            tracker.drainNewlyRaised(),
        )
        assertEquals(40 * second, tracker.nextAutoDismissAtMs())
    }

    @Test
    fun `a metric joining later gets its own episode and ten seconds`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(5 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        assertEquals(listOf(SustainedAlert.CPU), tracker.drainNewlyRaised())
        // Memory raises at 35, inside CPU's banner: its own episode.
        assertEquals(
            listOf(SustainedAlert.CPU, SustainedAlert.MEMORY),
            tracker.update(35 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(listOf(SustainedAlert.MEMORY), tracker.drainNewlyRaised())
        // CPU's ten seconds end at 40; memory keeps its own to 45.
        assertEquals(40 * second, tracker.nextAutoDismissAtMs())
        assertEquals(listOf(SustainedAlert.MEMORY), tracker.expire(40 * second))
        assertEquals(45 * second, tracker.nextAutoDismissAtMs())
        assertTrue(tracker.expire(45 * second).isEmpty())
    }

    @Test
    fun `joining after a manual dismiss still sounds its own episode`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(20 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        val raised = tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        tracker.drainNewlyRaised()
        tracker.dismiss(raised)
        assertTrue(tracker.visible().isEmpty())
        assertNull(tracker.nextAutoDismissAtMs())
        // Memory's thirty seconds end at 50: shown and new, CPU stays
        // dismissed inside its own episode.
        assertEquals(
            listOf(SustainedAlert.MEMORY),
            tracker.update(50 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(listOf(SustainedAlert.MEMORY), tracker.drainNewlyRaised())
        assertEquals(60 * second, tracker.nextAutoDismissAtMs())
    }

    @Test
    fun `only a cleared and fresh episode sounds again`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.drainNewlyRaised()
        tracker.expire(40 * second)
        // Hysteresis band is not a clear, however long it lasts.
        tracker.update(50 * second, cpuPercent = 86.0, memoryPercent = 40.0)
        tracker.update(200 * second, cpuPercent = 99.0, memoryPercent = 40.0)
        assertTrue(tracker.drainNewlyRaised().isEmpty())
        tracker.update(201 * second, cpuPercent = 50.0, memoryPercent = 40.0)
        tracker.update(202 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(232 * second, cpuPercent = 95.0, memoryPercent = 40.0),
        )
        assertEquals(listOf(SustainedAlert.CPU), tracker.drainNewlyRaised())
    }

    @Test
    fun `off and a threshold change leave no sound or timer behind`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 40.0)
        tracker.setThreshold(null)
        assertTrue(tracker.visible().isEmpty())
        assertTrue(tracker.drainNewlyRaised().isEmpty())
        assertNull(tracker.nextAutoDismissAtMs())
        assertTrue(tracker.update(600 * second, cpuPercent = 100.0, memoryPercent = 100.0).isEmpty())
        assertTrue(tracker.drainNewlyRaised().isEmpty())
        // A new level starts clean and can raise its own episode.
        tracker.setThreshold(80.0)
        tracker.update(700 * second, cpuPercent = 82.0, memoryPercent = 40.0)
        tracker.update(730 * second, cpuPercent = 82.0, memoryPercent = 40.0)
        assertEquals(listOf(SustainedAlert.CPU), tracker.drainNewlyRaised())
        assertEquals(740 * second, tracker.nextAutoDismissAtMs())
    }
}
