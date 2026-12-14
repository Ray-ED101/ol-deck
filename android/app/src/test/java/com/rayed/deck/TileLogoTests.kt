package com.rayed.deck

import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.model.Actions
import com.rayed.deck.net.PC_APP_ICON_RETRY_MS
import com.rayed.deck.net.PcAppIconTracker
import com.rayed.deck.net.isPng
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.isTileLogoId
import com.rayed.deck.util.tileLogoIds
import com.rayed.deck.util.validTile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class TileLogoTests {

    private val defaults = defaultPanelLayouts()
    private val logo = "0123456789abcdef0123456789abcdef"

    @Test
    fun `a logo id is one opaque shape and nothing else`() {
        assertTrue(isTileLogoId(logo))
        assertFalse(isTileLogoId(null))
        assertFalse(isTileLogoId("../$logo"))
        assertFalse(isTileLogoId("$logo.png"))
        assertFalse(isTileLogoId(logo.uppercase()))
        assertFalse(isTileLogoId(logo.dropLast(1)))
        assertFalse(isTileLogoId("content://media/external/images/1"))
    }

    @Test
    fun `launch tiles keep a logo and the rest never carry one`() {
        fun tile(kind: TileKind, config: TileConfig) =
            PanelTile("t", kind, GridRect(0, 0, 12, 12), config)
        val action = validTile(
            tile(TileKind.ACTION, TileConfig(actionId = Actions.CHROME, logoId = logo)),
        )
        assertEquals(logo, action?.config?.logoId)
        val pcApp = validTile(
            tile(
                TileKind.PC_APP,
                TileConfig(
                    appId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                    appLabel = "OBS",
                    logoId = logo,
                ),
            ),
        )
        assertEquals(logo, pcApp?.config?.logoId)
        // A stat, a note and a prebuilt card have no logo shape at all.
        assertNull(
            validTile(
                tile(TileKind.STAT, TileConfig(stat = StatMetric.PING, logoId = logo)),
            )?.config?.logoId,
        )
        assertNull(
            validTile(
                tile(TileKind.NOTE, TileConfig(note = "Hello", logoId = logo)),
            )?.config?.logoId,
        )
        // A malformed id costs the logo, never the tile or the page.
        val traversal = validTile(
            tile(
                TileKind.ACTION,
                TileConfig(actionId = Actions.CHROME, logoId = "../../pairing"),
            ),
        )
        assertEquals(Actions.CHROME, traversal?.config?.actionId)
        assertNull(traversal?.config?.logoId)
    }

    @Test
    fun `a logo round trips and a layout before logos still reads`() {
        val controls = defaults.controls.copy(
            tiles = defaults.controls.tiles.map {
                if (it.id == "controls.0") {
                    it.copy(config = it.config.copy(logoId = logo))
                } else {
                    it
                }
            },
        )
        val layouts = defaults.withPage(PanelPage.CONTROLS, controls)
        assertEquals(layouts, decodePanelLayouts(encodePanelLayouts(layouts), defaults))
        assertEquals(setOf(logo), layouts.tileLogoIds())
        // Written by v0.4, with no logo field anywhere: the same
        // version, the same panel, no logos claimed.
        val before = encodePanelLayouts(defaults)
        assertFalse(before.contains("logoId"))
        assertEquals(defaults, decodePanelLayouts(before, defaults))
        // A hand-edited traversal reads as a tile without a logo.
        val hostile = encodePanelLayouts(layouts).replace(logo, "../../pairing")
        assertEquals(defaults, decodePanelLayouts(hostile, defaults))
    }

    @Test
    fun `only a PNG signature is a PNG`() {
        val png = byteArrayOf(
            0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 1, 2,
        )
        assertTrue(isPng(png))
        assertFalse(isPng(png.copyOf(8)))
        assertFalse(isPng("{\"error\":\"no icon\"}".toByteArray()))
        assertFalse(isPng(byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 0xFF.toByte(), 0, 1, 2, 3, 4, 5)))
        assertFalse(isPng(ByteArray(0)))
    }

    @Test
    fun `pc icons are asked once, not on a poll`() {
        val tracker = PcAppIconTracker()
        val apps = listOf("a".repeat(32), "b".repeat(32))
        assertEquals(apps, tracker.request(apps, 0L))
        // In flight is not asked again, however often the list polls.
        assertEquals(emptyList<String>(), tracker.request(apps, 10_000L))
        tracker.succeeded(apps[0])
        tracker.failed(apps[1], 10_000L)
        assertEquals(emptyList<String>(), tracker.request(apps, 20_000L))
        // The missing one is retried in minutes; the cached one never.
        assertEquals(
            listOf(apps[1]),
            tracker.request(apps, 10_000L + PC_APP_ICON_RETRY_MS),
        )
        tracker.succeeded(apps[1])
        assertEquals(emptyList<String>(), tracker.request(apps, 99_000_000L))
    }

    @Test
    fun `a removed app is forgotten and a cancelled fetch is not a failure`() {
        val tracker = PcAppIconTracker()
        val app = "a".repeat(32)
        assertEquals(listOf(app), tracker.request(listOf(app), 0L))
        tracker.succeeded(app)
        assertEquals(emptyList<String>(), tracker.request(emptyList(), 1L))
        // The same id back at the PC is a program to ask about again.
        assertEquals(listOf(app), tracker.request(listOf(app), 2L))
        tracker.cancelled(app)
        assertEquals(listOf(app), tracker.request(listOf(app), 3L))
    }
}
