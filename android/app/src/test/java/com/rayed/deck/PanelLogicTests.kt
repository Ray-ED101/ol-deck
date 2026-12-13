package com.rayed.deck

import com.rayed.deck.util.Format
import com.rayed.deck.util.MemoryLevel
import com.rayed.deck.util.SliderMath
import com.rayed.deck.util.memoryLevel
import com.rayed.deck.util.memoryPercent
import org.junit.Assert.assertEquals
import org.junit.Test

class MemoryLevelTests {

    @Test
    fun `green below 75 amber to 89 red from 90`() {
        assertEquals(MemoryLevel.NORMAL, memoryLevel(0.0))
        assertEquals(MemoryLevel.NORMAL, memoryLevel(50.0))
        assertEquals(MemoryLevel.NORMAL, memoryLevel(74.0))
        assertEquals(MemoryLevel.HIGH, memoryLevel(75.0))
        assertEquals(MemoryLevel.HIGH, memoryLevel(82.0))
        assertEquals(MemoryLevel.HIGH, memoryLevel(89.0))
        assertEquals(MemoryLevel.CRITICAL, memoryLevel(90.0))
        assertEquals(MemoryLevel.CRITICAL, memoryLevel(100.0))
    }

    @Test
    fun `the colour always matches the percentage shown`() {
        // 89.6% reads "90" on the card, so it is red, not amber; the
        // same at the amber boundary, and just under each rounding
        // point the lower colour still holds.
        assertEquals("90", Format.percent(89.6))
        assertEquals(MemoryLevel.CRITICAL, memoryLevel(89.6))
        assertEquals(MemoryLevel.HIGH, memoryLevel(89.4))
        assertEquals("75", Format.percent(74.6))
        assertEquals(MemoryLevel.HIGH, memoryLevel(74.6))
        assertEquals(MemoryLevel.NORMAL, memoryLevel(74.4))
    }

    @Test
    fun `out of range percentages clamp instead of falling through`() {
        assertEquals(MemoryLevel.NORMAL, memoryLevel(-20.0))
        assertEquals(MemoryLevel.CRITICAL, memoryLevel(140.0))
    }

    @Test
    fun `memory percent from real bytes`() {
        assertEquals(90.0, memoryPercent(9L, 10L), 0.001)
        assertEquals(75.0, memoryPercent(3L, 4L), 0.001)
        assertEquals(0.0, memoryPercent(0L, 10L), 0.001)
        // A PC reporting no total, or more used than total, still draws.
        assertEquals(0.0, memoryPercent(5L, 0L), 0.001)
        assertEquals(100.0, memoryPercent(20L, 10L), 0.001)
        assertEquals(
            MemoryLevel.CRITICAL,
            memoryLevel(memoryPercent(7_100_000_000L, 7_900_000_000L)),
        )
    }
}

class SliderMathTests {

    // A 224-wide track with a 12-radius thumb: the centre travels
    // 12..212, so every expected value below is exact.
    private val width = 224f
    private val radius = 12f

    @Test
    fun `the ends of the travel are 0 and 100`() {
        assertEquals(0f, SliderMath.valueForPosition(12f, width, radius), 0.001f)
        assertEquals(100f, SliderMath.valueForPosition(212f, width, radius), 0.001f)
        assertEquals(50f, SliderMath.valueForPosition(112f, width, radius), 0.001f)
        assertEquals(25f, SliderMath.valueForPosition(62f, width, radius), 0.001f)
    }

    @Test
    fun `tapping past either end clamps to that end`() {
        // The hit area is the whole card width, wider than the thumb's
        // travel, and a drag can leave the card altogether.
        assertEquals(0f, SliderMath.valueForPosition(0f, width, radius), 0.001f)
        assertEquals(0f, SliderMath.valueForPosition(-80f, width, radius), 0.001f)
        assertEquals(100f, SliderMath.valueForPosition(width, width, radius), 0.001f)
        assertEquals(100f, SliderMath.valueForPosition(900f, width, radius), 0.001f)
    }

    @Test
    fun `the whole thumb stays inside the track`() {
        assertEquals(12f, SliderMath.centerForValue(0f, width, radius), 0.001f)
        assertEquals(212f, SliderMath.centerForValue(100f, width, radius), 0.001f)
        assertEquals(112f, SliderMath.centerForValue(50f, width, radius), 0.001f)
        assertEquals(12f, SliderMath.centerForValue(-30f, width, radius), 0.001f)
        assertEquals(212f, SliderMath.centerForValue(130f, width, radius), 0.001f)
    }

    @Test
    fun `position and value round trip`() {
        listOf(0f, 1f, 18f, 50f, 73f, 99f, 100f).forEach { value ->
            val centre = SliderMath.centerForValue(value, width, radius)
            assertEquals(value, SliderMath.valueForPosition(centre, width, radius), 0.001f)
        }
        // And on a different density, where both numbers scale together.
        val centre = SliderMath.centerForValue(18f, 588f, 31.5f)
        assertEquals(18f, SliderMath.valueForPosition(centre, 588f, 31.5f), 0.001f)
    }

    @Test
    fun `a track too narrow for the thumb does not divide by nothing`() {
        assertEquals(0f, SliderMath.valueForPosition(10f, 24f, radius), 0.001f)
        assertEquals(0f, SliderMath.valueForPosition(10f, 0f, radius), 0.001f)
        assertEquals(12f, SliderMath.centerForValue(50f, 24f, radius), 0.001f)
        assertEquals(0f, SliderMath.centerForValue(50f, 0f, radius), 0.001f)
    }
}
