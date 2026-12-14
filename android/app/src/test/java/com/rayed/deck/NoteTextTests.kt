package com.rayed.deck

import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.NoteLine
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.noteLines
import com.rayed.deck.util.validTile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class NoteTextTests {

    @Test
    fun `a line beginning dash space is a bullet of the rest`() {
        assertEquals(
            listOf(
                NoteLine.Ordinary("Today"),
                NoteLine.Bullet("edit the video"),
                NoteLine.Bullet("upload it"),
                NoteLine.Ordinary("then rest"),
            ),
            noteLines("Today\n- edit the video\n- upload it\nthen rest"),
        )
        // Only the marker goes: the words after it are kept exactly,
        // a second dash and the spaces after it included.
        assertEquals(listOf(NoteLine.Bullet("- nested")), noteLines("- - nested"))
        assertEquals(listOf(NoteLine.Bullet("  spaced")), noteLines("-   spaced"))
        assertEquals(listOf(NoteLine.Bullet("")), noteLines("- "))
    }

    @Test
    fun `anything else is the line as written`() {
        assertEquals(
            listOf(
                NoteLine.Ordinary("-x"),
                NoteLine.Ordinary("-"),
                NoteLine.Ordinary(" - indented"),
                NoteLine.Ordinary("a - b"),
                NoteLine.Ordinary("• already a bullet"),
            ),
            noteLines("-x\n-\n - indented\na - b\n• already a bullet"),
        )
    }

    @Test
    fun `blank lines and the edges are kept`() {
        assertEquals(
            listOf(
                NoteLine.Bullet("one"),
                NoteLine.Ordinary(""),
                NoteLine.Ordinary(""),
                NoteLine.Bullet("two"),
            ),
            noteLines("- one\n\n\n- two"),
        )
        assertEquals(listOf(NoteLine.Ordinary("")), noteLines(""))
        assertEquals(
            listOf(NoteLine.Ordinary("one"), NoteLine.Ordinary("")),
            noteLines("one\n"),
        )
        assertEquals(listOf(NoteLine.Ordinary("one line")), noteLines("one line"))
    }

    @Test
    fun `the raw text is what storage keeps, dashes and all`() {
        val raw = "Today\n- edit\n\n- upload"
        val tile = PanelTile(
            "tile.note",
            TileKind.NOTE,
            GridRect(0, 0, 12, 11),
            TileConfig(note = raw),
        )
        assertEquals(raw, validTile(tile)?.config?.note)
        val defaults = defaultPanelLayouts()
        val layouts = defaults.withPage(PanelPage.CONTROLS, PageLayout(listOf(tile)))
        val encoded = encodePanelLayouts(layouts)
        // The marker is in the stored text, not a bullet character a
        // later editor would have to guess back into a dash.
        assertTrue(encoded.contains("- edit"))
        assertEquals(layouts, decodePanelLayouts(encoded, defaults))
    }
}
