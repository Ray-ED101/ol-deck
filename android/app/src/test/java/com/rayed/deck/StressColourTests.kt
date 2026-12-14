package com.rayed.deck

import com.rayed.deck.util.DEFAULT_CRITICAL_ARGB
import com.rayed.deck.util.DEFAULT_WARNING_ARGB
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.UsageLevel
import com.rayed.deck.util.colourChannel
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.storedStressColour
import com.rayed.deck.util.usageGraphSegments
import com.rayed.deck.util.withColourChannel
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class StressColourTests {

    @Test
    fun `the defaults are the shipped amber and red`() {
        assertEquals(0xFFFF9F0AL, PanelSettings().warningColour)
        assertEquals(0xFFFF453AL, PanelSettings().criticalColour)
        assertEquals("#FF9F0A", formatHexColour(DEFAULT_WARNING_ARGB))
        assertEquals("#FF453A", formatHexColour(DEFAULT_CRITICAL_ARGB))
    }

    @Test
    fun `hex parses with or without the hash and round trips`() {
        assertEquals(0xFF123ABCL, parseHexColour("#123ABC"))
        assertEquals(0xFF123ABCL, parseHexColour("123abc"))
        assertEquals(0xFF000000L, parseHexColour(" #000000 "))
        assertEquals(0xFFFFFFFFL, parseHexColour("#FFFFFF"))
        listOf(0xFF123ABCL, DEFAULT_WARNING_ARGB, DEFAULT_CRITICAL_ARGB).forEach {
            assertEquals(it, parseHexColour(formatHexColour(it)))
        }
    }

    @Test
    fun `anything that is not six hex digits is refused`() {
        listOf(
            null, "", "#", "#FFF", "#12345", "#1234567", "#80123456",
            "#GGGGGG", "red", "#12 3456", "##123456", "#-12345",
        ).forEach { assertNull(it, parseHexColour(it)) }
    }

    @Test
    fun `missing or corrupt stored colours fall back and chosen ones keep`() {
        assertEquals(DEFAULT_WARNING_ARGB, storedStressColour(null, DEFAULT_WARNING_ARGB))
        assertEquals(DEFAULT_CRITICAL_ARGB, storedStressColour("junk", DEFAULT_CRITICAL_ARGB))
        assertEquals(0xFF00FF00L, storedStressColour("#00FF00", DEFAULT_WARNING_ARGB))
        // Sanitising keeps a real choice and repairs an impossible one
        // without touching the other colour.
        val safe = sanitizePanelSettings(
            PanelSettings(warningColour = 0xFF00FF00L, criticalColour = 0x1234L),
        )
        assertEquals(0xFF00FF00L, safe.warningColour)
        assertEquals(DEFAULT_CRITICAL_ARGB, safe.criticalColour)
        assertEquals(
            DEFAULT_WARNING_ARGB,
            sanitizePanelSettings(PanelSettings(warningColour = -1L)).warningColour,
        )
    }

    @Test
    fun `sliders move one channel and clamp`() {
        val colour = 0xFF102030L
        assertEquals(0x10, colourChannel(colour, 16))
        assertEquals(0x20, colourChannel(colour, 8))
        assertEquals(0x30, colourChannel(colour, 0))
        assertEquals(0xFFFF2030L, withColourChannel(colour, 16, 300))
        assertEquals(0xFF100030L, withColourChannel(colour, 8, -5))
    }

    @Test
    fun `a calm graph is one normal piece per poll`() {
        val segments = usageGraphSegments(listOf(10.0, 40.0, 74.0))
        assertEquals(2, segments.size)
        assertTrue(segments.all { it.level == UsageLevel.NORMAL })
        assertTrue(usageGraphSegments(emptyList()).isEmpty())
        assertTrue(usageGraphSegments(listOf(99.0)).isEmpty())
    }

    @Test
    fun `only the stressed history is coloured, split at the crossings`() {
        // 50 -> 100 crosses the rounded 75 boundary (74.5) and the
        // rounded 90 boundary (89.5) between the two polls.
        val segments = usageGraphSegments(listOf(50.0, 100.0))
        assertEquals(
            listOf(UsageLevel.NORMAL, UsageLevel.HIGH, UsageLevel.CRITICAL),
            segments.map { it.level },
        )
        assertEquals(74.5, segments[0].toPercent, 0.001)
        assertEquals(0.49, segments[0].toIndex, 0.001)
        assertEquals(89.5, segments[1].toPercent, 0.001)
        assertEquals(100.0, segments[2].toPercent, 0.001)
        // The pieces meet: no gap and no overlap in the line.
        segments.zipWithNext().forEach { (a, b) ->
            assertEquals(a.toIndex, b.fromIndex, 0.001)
            assertEquals(a.toPercent, b.fromPercent, 0.001)
        }
    }

    @Test
    fun `coming back down colours the same boundaries in reverse`() {
        val segments = usageGraphSegments(listOf(95.0, 80.0, 20.0))
        assertEquals(
            listOf(
                UsageLevel.CRITICAL, UsageLevel.HIGH,
                UsageLevel.HIGH, UsageLevel.NORMAL,
            ),
            segments.map { it.level },
        )
    }

    @Test
    fun `the graph never disagrees with the rounded number`() {
        // 89.6 reads "90", so a flat line there is critical, not high;
        // 74.6 reads "75" and is high.
        assertTrue(
            usageGraphSegments(listOf(89.6, 89.6)).all { it.level == UsageLevel.CRITICAL },
        )
        assertTrue(
            usageGraphSegments(listOf(74.6, 74.6)).all { it.level == UsageLevel.HIGH },
        )
        assertTrue(
            usageGraphSegments(listOf(75.0, 89.0)).all { it.level == UsageLevel.HIGH },
        )
    }

    @Test
    fun `a hot current poll does not recolour calm history`() {
        val segments = usageGraphSegments(listOf(10.0, 12.0, 11.0, 99.0))
        assertEquals(UsageLevel.NORMAL, segments[0].level)
        assertEquals(UsageLevel.NORMAL, segments[1].level)
        assertEquals(UsageLevel.CRITICAL, segments.last().level)
    }

    @Test
    fun `out of range and non finite polls clamp`() {
        val segments = usageGraphSegments(listOf(-20.0, 140.0, Double.NaN))
        assertEquals(0.0, segments.first().fromPercent, 0.001)
        assertEquals(100.0, segments[2].toPercent, 0.001)
        assertEquals(0.0, segments.last().toPercent, 0.001)
    }
}
