package com.rayed.deck

import com.rayed.deck.util.DECK_CARD_PADDING_X_DP
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.HARDWARE_TEMPERATURE_SLOT_DP
import com.rayed.deck.util.HARDWARE_VALUE_SLOT_DP
import com.rayed.deck.util.editorSampleState
import com.rayed.deck.util.hardwareHeaderGeometry
import com.rayed.deck.util.hardwareHeaderOffset
import com.rayed.deck.util.hardwareTitle
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * The shared CPU/GPU header after the 2026-12-16 editor screenshot:
 * the CPU tile's long processor name with both figure slots empty,
 * the GPU beside it whole. The header, sample readings and weighted
 * name are shared, so that is per-tile; these pin the parts code can
 * promise — the name only ever gets the remainder, the slots fit the
 * card at any text scale, and a stored move cannot place a header
 * element outside the tile. They do not claim the screenshot's exact
 * stored transform, which was not available to read.
 */
class HardwareHeaderTests {

    @Test
    fun `figures hold the right edge and the name gets only the remainder`() {
        // About the screenshot's CPU tile, and a shipped-size one.
        listOf(380f to 1.15f, 320f to 1f, 200f to 0.82f).forEach { (width, grown) ->
            val slots = hardwareHeaderGeometry(width, grown, grown)
            assertEquals(
                width - DECK_CARD_PADDING_X_DP,
                slots.valueLeftDp + slots.valueWidthDp, 0.01f,
            )
            assertEquals(HARDWARE_VALUE_SLOT_DP * grown, slots.valueWidthDp, 0.01f)
            assertEquals(
                HARDWARE_TEMPERATURE_SLOT_DP * grown, slots.temperatureWidthDp, 0.01f,
            )
            assertTrue(slots.titleWidthDp > 0f)
            assertEquals(
                slots.temperatureLeftDp,
                slots.titleLeftDp + slots.titleWidthDp + slots.gapDp, 0.01f,
            )
        }
        // Larger text takes its room from the name, not the figures.
        val plain = hardwareHeaderGeometry(320f, 1f, 1f)
        val large = hardwareHeaderGeometry(320f, 1f, 1.1f)
        assertTrue(large.valueWidthDp > plain.valueWidthDp)
        assertTrue(large.titleWidthDp < plain.titleWidthDp)
        assertEquals(
            320f - DECK_CARD_PADDING_X_DP,
            large.valueLeftDp + large.valueWidthDp, 0.01f,
        )
    }

    @Test
    fun `small tile under large text still keeps both slots in the card`() {
        // A minimum-width CPU tile (about 150dp) with the large text
        // setting over a large accessibility scale: the full slots
        // cannot fit, so they share the content width instead of the
        // row running past the card.
        val slots = hardwareHeaderGeometry(150f, 0.82f, 0.82f * 1.1f * 1.6f)
        assertTrue(slots.temperatureLeftDp >= DECK_CARD_PADDING_X_DP - 0.01f)
        assertEquals(
            150f - DECK_CARD_PADDING_X_DP,
            slots.valueLeftDp + slots.valueWidthDp, 0.01f,
        )
        assertTrue(slots.temperatureWidthDp > 0f && slots.valueWidthDp > 0f)
        assertEquals(0f, slots.titleWidthDp, 0.01f)
        // In proportion, so the percent keeps the larger slot.
        assertTrue(slots.valueWidthDp > slots.temperatureWidthDp)
    }

    @Test
    fun `a stored move outside the tile is drawn whole inside it`() {
        val slots = hardwareHeaderGeometry(380f, 1.15f, 1.15f)
        fun drawn(stored: ElementOffset) = hardwareHeaderOffset(
            stored, 380f, 170f,
            slots.valueLeftDp, 12f, slots.valueWidthDp, 29f,
            20f, 15f,
        )!!
        // Past every edge, as a move saved against an older default
        // can land: the box comes to rest inside, size untouched.
        listOf(
            ElementOffset("value", 900, 0),
            ElementOffset("value", -900, 0),
            ElementOffset("value", 0, -900),
            ElementOffset("value", 0, 900),
            ElementOffset("value", 500, -400),
        ).forEach { stored ->
            val kept = drawn(stored)
            val left = slots.valueLeftDp + kept.x / 1000f * 380f
            val top = 12f + kept.y / 1000f * 170f
            assertTrue("$stored left $left", left >= -0.5f)
            assertTrue(
                "$stored right ${left + slots.valueWidthDp}",
                left + slots.valueWidthDp <= 380.5f,
            )
            assertTrue("$stored top $top", top >= -0.5f)
            assertTrue("$stored bottom ${top + 29f}", top + 29f <= 170.5f)
            assertEquals(stored.scaleX, kept.scaleX)
            assertEquals(stored.scaleY, kept.scaleY)
        }
        // No entry and a move that already fits are left exactly alone.
        assertNull(
            hardwareHeaderOffset(
                null, 380f, 170f, slots.valueLeftDp, 12f,
                slots.valueWidthDp, 29f, 20f, 15f,
            ),
        )
        val fits = ElementOffset("value", -200, 300)
        assertEquals(fits, drawn(fits))
    }

    @Test
    fun `absolute and legacy sizes clamp by the box really drawn`() {
        // An absolute 6 x 2 cell box (120 x 30dp here) moved off the
        // right: held by that box, and the stored cells stand.
        val absolute = ElementOffset(
            "temperature", 900, 0, widthCellsCenti = 600, heightCellsCenti = 200,
        )
        val kept = hardwareHeaderOffset(
            absolute, 380f, 170f, 240f, 16f, 53f, 19f, 20f, 15f,
        )!!
        assertEquals(600, kept.widthCellsCenti)
        assertEquals(200, kept.heightCellsCenti)
        assertTrue(240f + kept.x / 1000f * 380f + 120f <= 380.5f)
        // A legacy double-size element likewise; larger than the tile
        // starts at its edge.
        val legacy = hardwareHeaderOffset(
            ElementOffset("value", 900, 900, scaleX = 2000, scaleY = 2000),
            380f, 170f, 300f, 12f, 64f, 29f, 20f, 15f,
        )!!
        assertTrue(300f + legacy.x / 1000f * 380f + 128f <= 380.5f)
        val huge = hardwareHeaderOffset(
            ElementOffset(
                "value", 400, 400, widthCellsCenti = 4800, heightCellsCenti = 2400,
            ),
            380f, 170f, 300f, 12f, 64f, 29f, 20f, 15f,
        )!!
        assertEquals(0f, 300f + huge.x / 1000f * 380f, 0.5f)
        assertEquals(0f, 12f + huge.y / 1000f * 170f, 0.5f)
    }

    @Test
    fun `sample readings are there and only an override names real hardware`() {
        val sample = editorSampleState(null)
        assertEquals(42.0, sample.cpuPercent, 0.0)
        assertEquals(58.0, sample.cpuTemperatureCelsius!!, 0.0)
        assertEquals(19, sample.cpuHistory.size)
        assertEquals("Sample CPU", hardwareTitle(null, sample.cpuName, "CPU"))
        // A real name in a sample render is the tile's stored title
        // override, honoured whole; the header ellipsises its drawing.
        assertEquals(
            "INTEL CORE I3-4160 @3.60GHZ",
            hardwareTitle("INTEL CORE I3-4160 @3.60GHZ", sample.cpuName, "CPU"),
        )
    }
}
