package com.rayed.deck

import com.rayed.deck.util.SustainedAlert
import com.rayed.deck.util.SustainedAlertTracker
import com.rayed.deck.util.sustainedAlertText
import org.junit.Assert.assertEquals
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
        tracker.update(10 * second, cpuPercent = 95.0, memoryPercent = 92.0)
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(30 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(
            listOf(SustainedAlert.CPU, SustainedAlert.MEMORY),
            tracker.update(40 * second, cpuPercent = 95.0, memoryPercent = 92.0),
        )
        assertEquals(
            "CPU and Memory at 90% or more for 30 seconds",
            sustainedAlertText(tracker.visible()),
        )
        // Memory clearing leaves the CPU alert standing.
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(41 * second, cpuPercent = 95.0, memoryPercent = 50.0),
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
}
