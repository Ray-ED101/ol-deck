package com.rayed.deck

import com.rayed.deck.util.DEFAULT_ELEMENT_SCALE
import com.rayed.deck.util.MAX_ELEMENT_SCALE
import com.rayed.deck.util.MIN_ELEMENT_SCALE
import com.rayed.deck.util.elementScalePercentText
import com.rayed.deck.util.elementSizeText
import com.rayed.deck.util.parseElementScalePercent
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

/**
 * v0.7.7 sections 4 and 6: the selected element's size, in the words
 * both tile editors show and take back. The same cases stand in the
 * agent's ElementSizeTests.cs, so the two editors cannot drift apart.
 * That the bar and fields follow a finger is device behaviour no unit
 * test proves; the numbers they show and accept are these.
 */
class ElementSizeTests {

    @Test
    fun `permille is shown exactly, one decimal and no trailing noise`() {
        assertEquals("100", elementScalePercentText(DEFAULT_ELEMENT_SCALE))
        assertEquals("40", elementScalePercentText(MIN_ELEMENT_SCALE))
        assertEquals("300", elementScalePercentText(MAX_ELEMENT_SCALE))
        assertEquals("123.4", elementScalePercentText(1234))
        assertEquals("120", elementScalePercentText(1200))
        assertEquals("120.9", elementScalePercentText(1209))
        assertEquals("99.5", elementScalePercentText(995))
        assertEquals("40.1", elementScalePercentText(401))
        assertEquals("299.9", elementScalePercentText(2999))
    }

    @Test
    fun `the bar names the element, then width by height`() {
        assertEquals("Graph · size 120% × 80.5%", elementSizeText("Graph", 1200, 805))
        assertEquals(
            "Temperature · size 300% × 40%",
            elementSizeText("Temperature", MAX_ELEMENT_SCALE, MIN_ELEMENT_SCALE),
        )
        assertEquals(
            "Title · size 100% × 100%",
            elementSizeText("Title", DEFAULT_ELEMENT_SCALE, DEFAULT_ELEMENT_SCALE),
        )
    }

    @Test
    fun `a typed size keeps its decimal and the contract's ends`() {
        assertEquals(1234, parseElementScalePercent("123.4"))
        assertEquals(1234, parseElementScalePercent("123,4"))
        assertEquals(1200, parseElementScalePercent("120"))
        assertEquals(1200, parseElementScalePercent("120."))
        assertEquals(1200, parseElementScalePercent(" 120.0% "))
        assertEquals(400, parseElementScalePercent("40"))
        assertEquals(3000, parseElementScalePercent("300"))
        assertEquals(2999, parseElementScalePercent("299.9"))
        assertEquals(400, parseElementScalePercent("040"))
        // Every stored scale round-trips through the fields unchanged.
        for (permille in MIN_ELEMENT_SCALE..MAX_ELEMENT_SCALE) {
            assertEquals(
                permille,
                parseElementScalePercent(elementScalePercentText(permille)),
            )
        }
    }

    @Test
    fun `nothing is rounded clamped or guessed into a size`() {
        // Outside 40..300%, ends included in the refusal a tenth out.
        for (raw in listOf("39.9", "300.1", "0", "1000", "999999")) {
            assertNull(raw, parseElementScalePercent(raw))
        }
        // More precision than permille holds, signs, letters, a
        // second separator, nothing at all, and a number long enough
        // to overflow a careless parse.
        for (raw in listOf(
            "123.45", "123.40", "-120", "+120", "abc", "12a", "1.2.3",
            "1,2.3", ".5", "", "  ", "%", "12 0", "1234567",
            "99999999999999999999",
        )) {
            assertNull(raw, parseElementScalePercent(raw))
        }
    }
}
