package com.rayed.deck

import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.model.Actions
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.util.DeckOrientation
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.MoveResult
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.addTile
import com.rayed.deck.util.configureTile
import com.rayed.deck.util.deckOrientation
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.firstFit
import com.rayed.deck.util.moveTile
import com.rayed.deck.util.removeTile
import com.rayed.deck.util.resizeTile
import com.rayed.deck.util.statStyles
import com.rayed.deck.util.validPageLayout
import com.rayed.deck.util.validTile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PanelLayoutTests {

    private val defaults = defaultPanelLayouts()

    @Test
    fun `the shipped panel is valid on the grid, page by page`() {
        PanelPage.entries.forEach { page ->
            assertEquals(defaults.page(page), validPageLayout(defaults.page(page).tiles))
        }
        assertEquals(7, defaults.home.tiles.size)
        assertEquals(5, defaults.system.tiles.size)
        assertEquals(8, defaults.controls.tiles.size)
        assertEquals(GridRect(0, 13, 25, 11), defaults.home.tile("home.media")?.rect)
    }

    @Test
    fun `old picker choices migrate in their order`() {
        val controls = listOf(
            Actions.BRAVE, Actions.CHROME, Actions.NOTEPAD, Actions.FILES,
            Actions.CALCULATOR, Actions.SETTINGS, Actions.SLEEP_PC, Actions.LOCK_PC,
        )
        val shortcuts = listOf(Actions.EDGE, Actions.VSCODE, Actions.MUTE_VOLUME, Actions.FILES)
        val migrated = defaultPanelLayouts(controls, shortcuts)
        assertEquals(controls, migrated.controls.tiles.map { it.config.actionId })
        assertEquals(
            shortcuts,
            migrated.home.tile("home.shortcuts")?.config?.shortcutIds,
        )
        // A half-remembered selection falls back whole, as the picker did.
        assertEquals(
            Actions.defaultControlIds,
            defaultPanelLayouts(listOf(Actions.CHROME)).controls.tiles.map { it.config.actionId },
        )
    }

    @Test
    fun `edge contact is not overlap`() {
        assertFalse(GridRect(0, 0, 12, 12).overlaps(GridRect(12, 0, 12, 12)))
        assertFalse(GridRect(0, 0, 12, 12).overlaps(GridRect(0, 12, 12, 12)))
        assertTrue(GridRect(0, 0, 12, 12).overlaps(GridRect(11, 0, 12, 12)))
    }

    @Test
    fun `a move into empty cells moves only that tile`() {
        val page = removeTile(defaults.home, "home.cpu")
        val result = moveTile(page, "home.clock", GridRect(14, 0, 14, 13))
        // Clock is wider than the hole, so this is not the empty case.
        assertTrue(result is MoveResult.Invalid)
        val smaller = resizeTile(page, "home.clock", 10, 8)
        val moved = moveTile(smaller, "home.clock", GridRect(14, 0, 10, 8))
        assertTrue(moved is MoveResult.Moved)
        val layout = (moved as MoveResult.Moved).layout
        assertEquals(GridRect(14, 0, 10, 8), layout.tile("home.clock")?.rect)
        assertEquals(
            smaller.tiles.filter { it.id != "home.clock" },
            layout.tiles.filter { it.id != "home.clock" },
        )
    }

    /** A swap, with every card's shape and the whole page checked. */
    private fun swapped(
        page: PageLayout,
        id: String,
        proposed: GridRect,
    ): MoveResult.Swapped {
        val result = moveTile(page, id, proposed)
        assertTrue("$id to $proposed: $result", result is MoveResult.Swapped)
        result as MoveResult.Swapped
        page.tiles.forEach { before ->
            val after = result.layout.tile(before.id)!!
            assertEquals(
                "${before.id} kept its size",
                before.rect.width to before.rect.height,
                after.rect.width to after.rect.height,
            )
            assertTrue(after.rect.insideGrid())
        }
        result.layout.tiles.withIndex().forEach { (index, tile) ->
            assertTrue(
                "${tile.id} overlaps nobody",
                result.layout.tiles.drop(index + 1).none { it.rect.overlaps(tile.rect) },
            )
        }
        return result
    }

    @Test
    fun `dropping onto a same-size tile swaps their places`() {
        val result = swapped(defaults.controls, "controls.0", GridRect(12, 0, 12, 12))
        assertEquals(GridRect(12, 0, 12, 12), result.layout.tile("controls.0")?.rect)
        assertEquals(GridRect(0, 0, 12, 12), result.layout.tile("controls.1")?.rect)
        assertEquals("controls.1", result.otherId)
        assertFalse(result.reflowed)
    }

    @Test
    fun `different shapes trade places at their own sizes, nobody else touched`() {
        // The real-device bug: Clock is wider than CPU, and the shapes
        // themselves must move, not the contents inside fixed cards.
        val result = swapped(defaults.home, "home.clock", GridRect(14, 0, 14, 13))
        assertEquals(GridRect(11, 0, 14, 13), result.layout.tile("home.clock")?.rect)
        assertEquals(GridRect(0, 0, 11, 13), result.layout.tile("home.cpu")?.rect)
        assertFalse(result.reflowed)
        assertEquals(
            defaults.home.tiles.filter { it.id != "home.clock" && it.id != "home.cpu" },
            result.layout.tiles.filter { it.id != "home.clock" && it.id != "home.cpu" },
        )
        // Media cannot live in the Shortcuts rectangle, and no longer
        // has to: the wide card takes the right of their shared span.
        val media = swapped(defaults.home, "home.media", GridRect(11, 13, 25, 11))
        assertEquals(GridRect(11, 13, 25, 11), media.layout.tile("home.media")?.rect)
        assertEquals(GridRect(0, 13, 11, 11), media.layout.tile("home.shortcuts")?.rect)
    }

    @Test
    fun `stacked and system cards swap at their own sizes`() {
        val volume = swapped(defaults.home, "home.network", GridRect(36, 11, 12, 13))
        assertEquals(GridRect(36, 11, 12, 13), volume.layout.tile("home.network")?.rect)
        assertEquals(GridRect(36, 0, 12, 11), volume.layout.tile("home.volume")?.rect)
        val shortcuts = swapped(defaults.home, "home.memory", GridRect(25, 11, 11, 13))
        assertEquals(GridRect(25, 11, 11, 13), shortcuts.layout.tile("home.memory")?.rect)
        assertEquals(GridRect(25, 0, 11, 11), shortcuts.layout.tile("home.shortcuts")?.rect)
        val history = swapped(
            defaults.system,
            "system.cpu-history",
            GridRect(16, 0, 32, 13),
        )
        assertEquals(
            GridRect(16, 0, 32, 13),
            history.layout.tile("system.cpu-history")?.rect,
        )
        assertEquals(GridRect(0, 0, 16, 13), history.layout.tile("system.memory")?.rect)
        val processes = swapped(defaults.system, "system.memory", GridRect(32, 11, 16, 13))
        assertEquals(GridRect(32, 11, 16, 13), processes.layout.tile("system.memory")?.rect)
        assertEquals(GridRect(32, 0, 16, 11), processes.layout.tile("system.processes")?.rect)
    }

    @Test
    fun `a full row reflows in its own span when the two alone cannot`() {
        // Clock across the full top row: a 14-wide card cannot live in
        // Network's 12-wide hole, so the band trades order and the
        // cards between shift, keeping their order and sizes.
        val clock = swapped(defaults.home, "home.clock", GridRect(34, 0, 14, 13))
        assertTrue(clock.reflowed)
        assertEquals(GridRect(34, 0, 14, 13), clock.layout.tile("home.clock")?.rect)
        assertEquals(GridRect(0, 0, 12, 13), clock.layout.tile("home.network")?.rect)
        assertEquals(GridRect(12, 0, 11, 13), clock.layout.tile("home.cpu")?.rect)
        assertEquals(GridRect(23, 0, 11, 13), clock.layout.tile("home.memory")?.rect)
        assertEquals(defaults.home.tile("home.media"), clock.layout.tile("home.media"))
        // The widest card onto the far edge, whose centre could never
        // reach Volume: the covered area says what the drag means.
        val media = swapped(defaults.home, "home.media", GridRect(23, 13, 25, 11))
        assertTrue(media.reflowed)
        assertEquals(GridRect(23, 13, 25, 11), media.layout.tile("home.media")?.rect)
        assertEquals(GridRect(0, 13, 12, 11), media.layout.tile("home.volume")?.rect)
        assertEquals(GridRect(12, 13, 11, 11), media.layout.tile("home.shortcuts")?.rect)
        val storage = swapped(defaults.system, "system.storage", GridRect(30, 13, 18, 11))
        assertTrue(storage.reflowed)
        assertEquals(GridRect(30, 13, 18, 11), storage.layout.tile("system.storage")?.rect)
        assertEquals(GridRect(0, 13, 16, 11), storage.layout.tile("system.processes")?.rect)
        assertEquals(GridRect(16, 13, 14, 11), storage.layout.tile("system.network")?.rect)
    }

    @Test
    fun `a contiguous column reflows the same way`() {
        // Engine geometry, heights no current kind quite asks for: the
        // column rule is the row rule turned, not a second mechanism.
        val page = PageLayout(
            listOf(
                PanelTile("a", TileKind.NOTE, GridRect(0, 0, 12, 10), TileConfig(note = "A")),
                PanelTile("b", TileKind.NOTE, GridRect(0, 10, 12, 8), TileConfig(note = "B")),
                PanelTile("c", TileKind.NOTE, GridRect(0, 18, 12, 6), TileConfig(note = "C")),
                PanelTile("d", TileKind.NOTE, GridRect(12, 0, 12, 24), TileConfig(note = "D")),
            ),
        )
        val result = swapped(page, "a", GridRect(0, 14, 12, 10))
        assertTrue(result.reflowed)
        assertEquals(GridRect(0, 14, 12, 10), result.layout.tile("a")?.rect)
        assertEquals(GridRect(0, 6, 12, 8), result.layout.tile("b")?.rect)
        assertEquals(GridRect(0, 0, 12, 6), result.layout.tile("c")?.rect)
        assertEquals(page.tile("d"), result.layout.tile("d"))
    }

    @Test
    fun `cross-row swaps a full page cannot hold are refused, never pushed`() {
        // No placement of either card at its own size, no band and no
        // cluster that fits: the honest answer is a snap-back, not a
        // cascade. CPU history onto the two cards under it used to be
        // one of these; since v0.7.7 it is a real cluster swap, tested
        // in ClusterSwapTileSizeTests.
        assertTrue(
            moveTile(defaults.home, "home.clock", GridRect(0, 11, 14, 13))
                is MoveResult.Invalid,
        )
        assertTrue(
            moveTile(defaults.home, "home.cpu", GridRect(25, 11, 11, 13))
                is MoveResult.Invalid,
        )
        assertTrue(
            moveTile(defaults.system, "system.memory", GridRect(0, 11, 16, 13))
                is MoveResult.Invalid,
        )
    }

    @Test
    fun `empty space and edges take the nearest kept shape`() {
        // Two cards alone: each lands on the other's top-left.
        val page = PageLayout(
            listOf(
                PanelTile("a", TileKind.STAT, GridRect(0, 0, 11, 11)),
                PanelTile("b", TileKind.CLOCK, GridRect(24, 0, 14, 13)),
            ),
        )
        val result = swapped(page, "a", GridRect(24, 0, 11, 11))
        assertEquals(GridRect(24, 0, 11, 11), result.layout.tile("a")?.rect)
        assertEquals(GridRect(0, 0, 14, 13), result.layout.tile("b")?.rect)
        // A wider card traded to the right edge stops at the edge,
        // not past it and not squeezed into the narrower hole.
        val edge = PageLayout(
            listOf(
                PanelTile("a", TileKind.CLOCK, GridRect(0, 0, 14, 13)),
                PanelTile("b", TileKind.NETWORK, GridRect(36, 0, 12, 13)),
            ),
        )
        val traded = swapped(edge, "a", GridRect(34, 0, 14, 13))
        assertEquals(GridRect(34, 0, 14, 13), traded.layout.tile("a")?.rect)
        assertEquals(GridRect(0, 0, 12, 13), traded.layout.tile("b")?.rect)
        // And a bottom-edge trade stops at the bottom.
        val bottom = PageLayout(
            listOf(
                PanelTile("a", TileKind.CLOCK, GridRect(0, 0, 14, 13)),
                PanelTile("b", TileKind.NOTE, GridRect(0, 16, 12, 8), TileConfig(note = "B")),
            ),
        )
        val down = swapped(bottom, "a", GridRect(0, 11, 14, 13))
        assertEquals(GridRect(0, 11, 14, 13), down.layout.tile("a")?.rect)
        assertEquals(GridRect(0, 0, 12, 8), down.layout.tile("b")?.rect)
    }

    @Test
    fun `a glancing overlap or a corner of four is not a swap`() {
        assertTrue(
            moveTile(defaults.home, "home.clock", GridRect(2, 0, 14, 13))
                is MoveResult.Invalid,
        )
        val page = resizeTile(defaults.controls, "controls.0", 8, 8)
        assertTrue(
            moveTile(page, "controls.0", GridRect(20, 8, 8, 8)) is MoveResult.Invalid,
        )
        // Out of the grid is not a place either.
        assertTrue(
            moveTile(defaults.home, "home.clock", GridRect(40, 0, 14, 13))
                is MoveResult.Invalid,
        )
    }

    @Test
    fun `resize clamps at neighbours, limits and the grid`() {
        // A full page: CPU can shrink, and growing back stops at Memory.
        val shrunk = resizeTile(defaults.home, "home.cpu", 8, 8)
        assertEquals(GridRect(14, 0, 8, 8), shrunk.tile("home.cpu")?.rect)
        val grown = resizeTile(shrunk, "home.cpu", 40, 40)
        assertEquals(GridRect(14, 0, 11, 13), grown.tile("home.cpu")?.rect)
        // Below the minimum is the minimum.
        assertEquals(
            GridRect(14, 0, 8, 8),
            resizeTile(defaults.home, "home.cpu", 1, 1).tile("home.cpu")?.rect,
        )
    }

    @Test
    fun `remove then add back finds the first free space`() {
        val page = removeTile(defaults.home, "home.cpu")
        assertEquals(GridRect(14, 0, 11, 13), firstFit(page, TileKind.CPU))
        val back = addTile(page, "home.cpu", TileKind.CPU)
        assertNotNull(back)
        assertEquals(defaults.home.tiles.toSet(), back?.tiles?.toSet())
        // The full shipped page still has no room for another Clock;
        // room is the only refusal, never the card already there
        // (TilePlacementTests places it again wherever there is room).
        assertNull(addTile(defaults.home, "x", TileKind.CLOCK))
    }

    @Test
    fun `a full page has no room and says so by returning null`() {
        assertNull(
            addTile(
                defaults.home,
                "note",
                TileKind.NOTE,
                TileConfig(note = "Hello"),
            ),
        )
    }

    @Test
    fun `custom duplicates are welcome and Controls is not exactly eight`() {
        var page = removeTile(defaults.controls, "controls.0")
        page = removeTile(page, "controls.1")
        val ping = TileConfig(stat = StatMetric.PING, style = StatStyle.NUMBER)
        page = addTile(page, "ping.1", TileKind.STAT, ping)!!
        page = addTile(page, "ping.2", TileKind.STAT, ping)!!
        assertEquals(8, page.tiles.size)
        page = removeTile(page, "ping.2")
        assertEquals(7, page.tiles.size)
        assertNotNull(validPageLayout(page.tiles))
    }

    @Test
    fun `only safe tile configs survive validation`() {
        fun tile(kind: TileKind, config: TileConfig) =
            PanelTile("t", kind, GridRect(0, 0, 12, 12), config)
        // No command, no path, no unknown action has a shape here.
        assertNull(validTile(tile(TileKind.ACTION, TileConfig(actionId = "shell"))))
        assertNull(
            validTile(
                tile(TileKind.PC_APP, TileConfig(appId = "C:/apps/obs.exe", appLabel = "OBS")),
            ),
        )
        assertNotNull(
            validTile(
                tile(
                    TileKind.PC_APP,
                    TileConfig(appId = "0123456789abcdef0123456789abcdef", appLabel = "OBS"),
                ),
            ),
        )
        assertNull(validTile(tile(TileKind.NOTE, TileConfig(note = "x".repeat(141)))))
        assertNull(validTile(tile(TileKind.NOTE, TileConfig(note = "  "))))
        assertNull(
            validTile(
                tile(TileKind.STAT, TileConfig(stat = StatMetric.DRIVE, style = StatStyle.METER)),
            ),
        )
        // A style the metric cannot wear reads as a plain number.
        val ping = validTile(
            tile(TileKind.STAT, TileConfig(stat = StatMetric.PING, style = StatStyle.GRAPH)),
        )
        assertEquals(StatStyle.NUMBER, ping?.config?.style)
        // No page is the wrong page any more, but a card under its
        // kind's minimum still is not a layout: Media needs 19 wide.
        assertNull(validTile(tile(TileKind.MEDIA, TileConfig())))
        assertNotNull(
            validTile(PanelTile("m", TileKind.MEDIA, GridRect(0, 0, 19, 10))),
        )
    }

    @Test
    fun `stat styles need real history or a real whole`() {
        assertEquals(
            listOf(StatStyle.NUMBER, StatStyle.METER, StatStyle.GRAPH),
            statStyles(StatMetric.CPU),
        )
        assertFalse(StatStyle.GRAPH in statStyles(StatMetric.MEMORY))
        assertEquals(listOf(StatStyle.NUMBER), statStyles(StatMetric.PING))
        assertEquals(listOf(StatStyle.NUMBER), statStyles(StatMetric.UPTIME))
    }

    @Test
    fun `shortcuts are configured on the card`() {
        val ids = listOf(Actions.BRAVE, Actions.NOTEPAD, Actions.SLEEP_PC, Actions.FILES)
        val next = configureTile(
            defaults.home,
            "home.shortcuts",
            TileConfig(shortcutIds = ids),
        )
        assertEquals(ids, next?.tile("home.shortcuts")?.config?.shortcutIds)
    }

    @Test
    fun `a layout round trips through storage`() {
        var home = removeTile(defaults.home, "home.network")
        home = addTile(
            home,
            "tile.note",
            TileKind.NOTE,
            TileConfig(note = "Edit the video"),
        )!!
        val layouts = defaults.withPage(PanelPage.HOME, home)
        assertEquals(layouts, decodePanelLayouts(encodePanelLayouts(layouts), defaults))
    }

    @Test
    fun `one corrupt page falls back and the others are kept`() {
        val encoded = encodePanelLayouts(
            defaults.withPage(
                PanelPage.CONTROLS,
                removeTile(defaults.controls, "controls.7"),
            ),
        )
        // Overlap Home's clock onto its CPU in the stored text.
        val corrupt = encoded.replace("\"column\":14", "\"column\":0")
        val decoded = decodePanelLayouts(corrupt, defaults)
        assertEquals(defaults.home, decoded.home)
        assertEquals(7, decoded.controls.tiles.size)
    }

    @Test
    fun `junk and future versions read as defaults`() {
        assertEquals(defaults, decodePanelLayouts(null, defaults))
        assertEquals(defaults, decodePanelLayouts("not json", defaults))
        assertEquals(
            defaults,
            decodePanelLayouts("""{"version":99,"pages":{}}""", defaults),
        )
        assertEquals(
            defaults,
            decodePanelLayouts(
                """{"version":1,"pages":{"home":[{"id":"x","kind":"CLOCK",""" +
                    """"column":"0","row":0,"width":14,"height":13}]}}""",
                defaults,
            ),
        )
    }

    @Test
    fun `duplicate ids are not a page, duplicate cards are`() {
        val clock = defaults.home.tile("home.clock")!!
        assertNull(validPageLayout(listOf(clock, clock)))
        // The same card twice, two instance ids: a layout the editor
        // makes on purpose now, so storage claiming one is trusted.
        assertNotNull(
            validPageLayout(
                listOf(clock, clock.copy(id = "other", rect = GridRect(20, 0, 14, 13))),
            ),
        )
        // Two instances sharing an id are refused wherever they sit.
        assertNull(
            validPageLayout(
                listOf(clock, clock.copy(rect = GridRect(20, 0, 14, 13))),
            ),
        )
        assertEquals(PageLayout(emptyList()), validPageLayout(emptyList()))
    }

    @Test
    fun `the editor is landscape over portrait settings`() {
        assertEquals(
            DeckOrientation.LANDSCAPE,
            deckOrientation(hasFirstName = true, paired = true, settingsOpen = true, editorOpen = true),
        )
        assertEquals(
            DeckOrientation.PORTRAIT,
            deckOrientation(hasFirstName = true, paired = true, settingsOpen = true),
        )
    }
}

class PcAppsParsingTests {

    @Test
    fun `ids and labels only, bounded and deduplicated`() {
        val apps = JsonParsing.parsePcApps(
            """{"apps":[
                {"id":"0123456789abcdef0123456789abcdef","label":"OBS"},
                {"id":"0123456789abcdef0123456789abcdef","label":"Again"},
                {"id":"C:/apps/evil.exe","label":"Path"},
                {"id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","label":""},
                {"id":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","label":"Discord"}
            ]}""",
        )
        assertEquals(listOf("OBS", "Discord"), apps.map { it.label })
    }

    @Test
    fun `an empty list is ordinary`() {
        assertEquals(emptyList<Any>(), JsonParsing.parsePcApps("""{"apps":[]}"""))
    }

    @Test(expected = AgentException::class)
    fun `a body that is not the list is refused`() {
        JsonParsing.parsePcApps("""{"apps":{}}""")
    }
}
