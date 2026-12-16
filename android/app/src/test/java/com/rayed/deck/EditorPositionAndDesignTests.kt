package com.rayed.deck

import com.rayed.deck.model.ScreenRecordingState
import com.rayed.deck.util.ElementCells
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.ElementPositionCells
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.MIXER_CHANNEL_GAP_DP
import com.rayed.deck.util.MIXER_MIN_CHANNEL_DP
import com.rayed.deck.util.MIXER_ROW_DP
import com.rayed.deck.util.MIXER_ROW_GAP_DP
import com.rayed.deck.util.MeasuredElement
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.TileSizeResult
import com.rayed.deck.util.applyTilePosition
import com.rayed.deck.util.builtInCatalogueLabel
import com.rayed.deck.util.defaultTileSize
import com.rayed.deck.util.elementOffsetForPosition
import com.rayed.deck.util.elementPositionCells
import com.rayed.deck.util.elementPositionText
import com.rayed.deck.util.mixerPreferredChannel
import com.rayed.deck.util.mixerRowsPerPage
import com.rayed.deck.util.parseElementPosition
import com.rayed.deck.util.prebuiltLabel
import com.rayed.deck.util.screenRecordingActive
import com.rayed.deck.util.tileElementIds
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class EditorPositionAndDesignTests {
    private val page = PageLayout(
        listOf(
            PanelTile("a", TileKind.CPU, GridRect(0, 0, 11, 13)),
            PanelTile("b", TileKind.MEMORY, GridRect(11, 0, 11, 13)),
        ),
    )

    @Test
    fun `typed tile X Y is exact on the 48 by 24 grid or refused`() {
        val moved = applyTilePosition(page, "a", "37", "11") as TileSizeResult.Applied
        assertEquals(GridRect(37, 11, 11, 13), moved.layout.tile("a")!!.rect)
        // Edge contact with a neighbour is a fit, not an overlap.
        val beside = applyTilePosition(page, "a", "22", "0") as TileSizeResult.Applied
        assertEquals(22, beside.layout.tile("a")!!.rect.column)
        // Overlap, past either edge, negative and non-whole all refuse.
        assertTrue(applyTilePosition(page, "a", "11", "0") is TileSizeResult.Refused)
        assertTrue(applyTilePosition(page, "a", "38", "0") is TileSizeResult.Refused)
        assertTrue(applyTilePosition(page, "a", "0", "12") is TileSizeResult.Refused)
        assertTrue(applyTilePosition(page, "a", "-1", "0") is TileSizeResult.Refused)
        assertTrue(applyTilePosition(page, "a", "1.5", "0") is TileSizeResult.Refused)
        assertTrue(applyTilePosition(page, "gone", "0", "0") is TileSizeResult.Refused)
        // The page a refusal was asked about is untouched, so the
        // editor's undo stack only ever holds real changes.
        assertEquals(GridRect(0, 0, 11, 13), page.tile("a")!!.rect)
    }

    @Test
    fun `element X Y reads from the measured default place and stored offset`() {
        val measured = MeasuredElement(ElementCells(200, 100), 1.5f, 0.5f)
        assertEquals(
            ElementPositionCells(150, 50),
            elementPositionCells(measured, null, 10f, 10f),
        )
        assertEquals(
            ElementPositionCells(250, 0),
            elementPositionCells(measured, ElementOffset("graph", 100, -50), 10f, 10f),
        )
        assertNull(elementPositionCells(MeasuredElement(ElementCells(200, 100)), null, 10f, 10f))
        assertEquals("1.20", elementPositionText(120))
        assertEquals("-0.05", elementPositionText(-5))
        assertEquals("0.00", elementPositionText(0))
    }

    @Test
    fun `typed element X Y stores the nearest permille and keeps the size`() {
        val measured = MeasuredElement(ElementCells(200, 100), 1.5f, 0.5f)
        val start = ElementOffset("graph", 0, 0, widthCellsCenti = 625, heightCellsCenti = 250)
        val next = elementOffsetForPosition(
            start, ElementPositionCells(253, 50), measured, 10f, 10f,
        )!!
        assertEquals(103, next.x)
        assertEquals(625, next.widthCellsCenti)
        assertEquals(250, next.heightCellsCenti)
        assertEquals(253, elementPositionCells(measured, next, 10f, 10f)!!.xCenti)
        // A 48-cell tile's permille is 0.048 cells: 1.23 lands on the
        // nearest stored step and reads back honestly as 1.25.
        val wide = MeasuredElement(ElementCells(200, 100), 0f, 0f)
        val landed = elementOffsetForPosition(
            ElementOffset("graph", 0, 0), ElementPositionCells(123, 0), wide, 48f, 24f,
        )!!
        assertEquals(26, landed.x)
        assertEquals(125, elementPositionCells(wide, landed, 48f, 24f)!!.xCenti)
        // Partly off the tile is allowed, wholly off or past the
        // permille bounds is refused, never clamped.
        assertTrue(
            elementOffsetForPosition(
                start, ElementPositionCells(-100, 50), measured, 10f, 10f,
            ) != null,
        )
        assertNull(
            elementOffsetForPosition(
                start, ElementPositionCells(-200, 50), measured, 10f, 10f,
            ),
        )
        assertNull(
            elementOffsetForPosition(
                start, ElementPositionCells(1000, 50), measured, 10f, 10f,
            ),
        )
        assertNull(
            elementOffsetForPosition(
                start,
                ElementPositionCells(0, 50),
                MeasuredElement(ElementCells(200, 100), 9.5f, 0.5f),
                10f,
                10f,
            ),
        )
    }

    @Test
    fun `element coordinates parse to two decimals and no further`() {
        assertEquals(123, parseElementPosition("1.23"))
        assertEquals(-50, parseElementPosition("-0.5"))
        assertEquals(200, parseElementPosition(" 2 cells "))
        assertEquals(125, parseElementPosition("1,25"))
        assertNull(parseElementPosition("1.234"))
        assertNull(parseElementPosition("x"))
        assertNull(parseElementPosition("49"))
        assertNull(parseElementPosition(""))
    }

    @Test
    fun `horizontal mixer pitch sits inside the vertical channel range`() {
        val pitch = MIXER_ROW_DP + MIXER_ROW_GAP_DP
        assertEquals(52f, pitch, 0.001f)
        assertTrue(pitch >= MIXER_MIN_CHANNEL_DP + MIXER_CHANNEL_GAP_DP)
        assertTrue(pitch <= mixerPreferredChannel(1f) + MIXER_CHANNEL_GAP_DP)
        // Three rows exactly, then a dp less pages instead of cramming.
        assertEquals(3, mixerRowsPerPage(total = 3, available = 142f, pinned = 0))
        assertEquals(2, mixerRowsPerPage(total = 3, available = 141f, pinned = 0))
        // Brightness mixer (nothing pinned) and app volume (Master
        // pinned) share the rule; degenerate room still shows one.
        assertEquals(1, mixerRowsPerPage(total = 8, available = 40f, pinned = 0))
        assertEquals(1, mixerRowsPerPage(total = 8, available = 40f, pinned = 1))
    }

    @Test
    fun `both CPU kinds are one card with two starting sizes`() {
        assertEquals("CPU", prebuiltLabel(TileKind.CPU))
        assertEquals("CPU", prebuiltLabel(TileKind.CPU_HISTORY))
        assertEquals("CPU · wide preset, same card", builtInCatalogueLabel(TileKind.CPU_HISTORY))
        assertTrue(defaultTileSize(TileKind.CPU_HISTORY).first > defaultTileSize(TileKind.CPU).first)
        // Saved kinds and their shipped element ids are untouched:
        // the wide kind's history line was never a separate element.
        assertEquals(
            listOf("title", "value", "temperature", "graph"),
            tileElementIds(TileKind.CPU_HISTORY),
        )
    }

    @Test
    fun `recording lights only on a true from the PC`() {
        val id = "a".repeat(32)
        assertTrue(screenRecordingActive(ScreenRecordingState(id, true), id))
        assertFalse(screenRecordingActive(ScreenRecordingState(id, null), id))
        assertFalse(screenRecordingActive(ScreenRecordingState(id, false), id))
        assertFalse(screenRecordingActive(null, id))
        assertFalse(screenRecordingActive(ScreenRecordingState(id, true), "b".repeat(32)))
    }
}
