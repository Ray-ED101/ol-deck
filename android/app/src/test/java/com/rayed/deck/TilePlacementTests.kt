package com.rayed.deck

import com.rayed.deck.data.MAX_PANEL_CONFIG_BYTES
import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.data.parseRemotePanelConfig
import com.rayed.deck.model.Actions
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.BUILT_IN_TILE_KINDS
import com.rayed.deck.util.ExtraPage
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.CUSTOM_TILE_KINDS
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.LAYOUT_COLUMNS
import com.rayed.deck.util.LAYOUT_ROWS
import com.rayed.deck.util.MAX_COMMAND_DETAIL_LENGTH
import com.rayed.deck.util.MAX_COMMAND_LABEL_LENGTH
import com.rayed.deck.util.MAX_NOTE_LENGTH
import com.rayed.deck.util.MAX_SUBTITLE_OVERRIDE_LENGTH
import com.rayed.deck.util.MAX_TILES_PER_PAGE
import com.rayed.deck.util.MAX_TITLE_OVERRIDE_LENGTH
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.addTile
import com.rayed.deck.util.builtInCatalogueLabel
import com.rayed.deck.util.configureTile
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.prebuiltLabel
import com.rayed.deck.util.tileElementIds
import com.rayed.deck.util.tileLimits
import com.rayed.deck.util.tileTitle
import com.rayed.deck.util.validPageLayout
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Any card or tile anywhere, as many times as the grid has room for:
 * the catalogue, the engine, storage and the synced document, with
 * the shipped panel and every safety check exactly where they were.
 */
class TilePlacementTests {

    private val defaults = defaultPanelLayouts()
    private val empty = PageLayout(emptyList())

    /** A config each kind can really be placed with. */
    private fun configFor(kind: TileKind): TileConfig = when (kind) {
        TileKind.SHORTCUTS -> TileConfig(shortcutIds = Actions.defaultHomeShortcutIds)
        TileKind.ACTION -> TileConfig(actionId = Actions.CHROME)
        TileKind.STAT -> TileConfig(stat = StatMetric.PING, style = StatStyle.NUMBER)
        TileKind.NOTE -> TileConfig(note = "- edit\nplain")
        TileKind.PC_APP -> TileConfig(
            appId = "0123456789abcdef0123456789abcdef",
            appLabel = "OBS",
        )
        TileKind.COMMAND -> TileConfig(
            commandId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            commandLabel = "Screenshot",
            commandDetail = "Win+Shift+S",
            icon = "CAMERA",
        )
        TileKind.TASKBAR_APP -> TileConfig(
            taskbarId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
            taskbarLabel = "Browser",
        )
        TileKind.WINDOWS_CONTROL -> TileConfig(controlId = "screen-snip")
        else -> TileConfig()
    }

    /** Two of one kind at its minimum, side by side, with their own ids. */
    private fun pair(
        kind: TileKind,
        first: TileConfig = configFor(kind),
        second: TileConfig = configFor(kind),
    ): PageLayout {
        val limits = tileLimits(kind)
        return PageLayout(
            listOf(
                PanelTile(
                    "one",
                    kind,
                    GridRect(0, 0, limits.minWidth, limits.minHeight),
                    first,
                ),
                PanelTile(
                    "two",
                    kind,
                    GridRect(limits.minWidth, 0, limits.minWidth, limits.minHeight),
                    second,
                ),
            ),
        )
    }

    @Test
    fun `the built in catalogue is all sixteen, once each`() {
        assertEquals(
            listOf(
                TileKind.CLOCK, TileKind.CPU, TileKind.MEMORY, TileKind.NETWORK,
                TileKind.MEDIA, TileKind.SHORTCUTS, TileKind.VOLUME,
                TileKind.CPU_HISTORY, TileKind.SYSTEM_MEMORY, TileKind.STORAGE,
                TileKind.SYSTEM_NETWORK, TileKind.PROCESSES,
                TileKind.GPU, TileKind.APP_VOLUME, TileKind.BRIGHTNESS,
                TileKind.BRIGHTNESS_MIXER,
            ),
            BUILT_IN_TILE_KINDS,
        )
        // Built-in and custom between them are every kind there is, so
        // no kind is left with a page it belongs to or none at all.
        assertEquals(
            TileKind.entries.toSet(),
            (BUILT_IN_TILE_KINDS + CUSTOM_TILE_KINDS).toSet(),
        )
        assertEquals(23, (BUILT_IN_TILE_KINDS + CUSTOM_TILE_KINDS).size)
    }

    @Test
    fun `the catalogue tells the two drawings apart and renames no card`() {
        assertEquals(
            listOf(
                "Clock", "CPU · number + graph", "Memory · number + bar",
                "Network · graph", "Now playing", "Shortcuts · 4 buttons",
                "Master volume", "CPU · wide preset, same card",
                "Memory detailed · bar + totals", "Storage · drive bars",
                "Network large · number + graph", "Top processes",
                "GPU · graph + VRAM bar", "App volume · mixer",
                "Brightness · display slider",
                "Brightness mixer · all displays",
            ),
            BUILT_IN_TILE_KINDS.map(::builtInCatalogueLabel),
        )
        // On the panel each card keeps the title it shipped with.
        assertEquals("Memory", prebuiltLabel(TileKind.SYSTEM_MEMORY))
        assertEquals("Network", prebuiltLabel(TileKind.SYSTEM_NETWORK))
        assertEquals(
            "Memory",
            tileTitle(PanelTile("m", TileKind.SYSTEM_MEMORY, GridRect(0, 0, 10, 8))),
        )
        assertEquals(
            "Network",
            tileTitle(PanelTile("n", TileKind.SYSTEM_NETWORK, GridRect(0, 0, 10, 8))),
        )
    }

    @Test
    fun `every kind sits twice on every page and survives storage`() {
        TileKind.entries.forEach { kind ->
            val layout = validPageLayout(pair(kind).tiles)
            assertNotNull("$kind twice", layout)
            PanelPage.entries.forEach { page ->
                val layouts = defaults.withPage(page, layout!!)
                assertEquals(
                    "$kind on $page",
                    layouts,
                    decodePanelLayouts(encodePanelLayouts(layouts), defaults),
                )
            }
        }
    }

    @Test
    fun `a card already placed is still on offer and placed again`() {
        TileKind.entries.forEach { kind ->
            val once = addTile(empty, "one", kind, configFor(kind))!!
            // The catalogue the sheet reads is the whole constant, and
            // the engine behind it has no memory of the first one.
            val twice = addTile(once, "two", kind, configFor(kind))
            assertNotNull("$kind again", twice)
            assertEquals(listOf("one", "two"), twice?.tiles?.map { it.id })
            assertNotNull(validPageLayout(twice!!.tiles))
        }
    }

    @Test
    fun `the same kind is added until the grid has no room, and no further`() {
        TileKind.entries.forEach { kind ->
            var layout = empty
            var count = 0
            while (true) {
                layout = addTile(layout, "tile.$count", kind, configFor(kind)) ?: break
                count++
            }
            // Even Media, the widest card, fits four times over; what
            // stopped the loop is room, checked by asking once more.
            assertTrue("$kind fitted $count", count >= 4)
            assertEquals(count, layout.tiles.map { it.id }.toSet().size)
            assertNotNull("$kind full", validPageLayout(layout.tiles))
            assertNull(addTile(layout, "one.more", kind, configFor(kind)))
        }
    }

    @Test
    fun `a new Shortcuts card starts shipped and edits only itself`() {
        var layout = addTile(empty, "one", TileKind.SHORTCUTS, configFor(TileKind.SHORTCUTS))!!
        layout = addTile(layout, "two", TileKind.SHORTCUTS, configFor(TileKind.SHORTCUTS))!!
        assertEquals(
            Actions.defaultHomeShortcutIds,
            layout.tile("two")?.config?.shortcutIds,
        )
        val chosen = listOf(Actions.BRAVE, Actions.NOTEPAD, Actions.SLEEP_PC, Actions.FILES)
        val edited = configureTile(
            layout,
            "two",
            TileConfig(
                shortcutIds = chosen,
                shortcutLabels = listOf("Web"),
                titleOverride = "Later",
            ),
        )!!
        assertEquals(chosen, edited.tile("two")?.config?.shortcutIds)
        assertEquals(listOf("Web"), edited.tile("two")?.config?.shortcutLabels)
        // The first card, which the old sheet would have edited by
        // mistake, is whole and unrenamed.
        assertEquals(layout.tile("one"), edited.tile("one"))
    }

    @Test
    fun `duplicate custom tiles keep independent configs`() {
        val cases = listOf(
            Triple(
                TileKind.NOTE,
                TileConfig(note = "- first"),
                TileConfig(note = "second"),
            ),
            Triple(
                TileKind.STAT,
                TileConfig(stat = StatMetric.PING, style = StatStyle.NUMBER),
                TileConfig(stat = StatMetric.CPU, style = StatStyle.GRAPH),
            ),
            Triple(
                TileKind.ACTION,
                TileConfig(actionId = Actions.CHROME, label = "Web"),
                TileConfig(actionId = Actions.CHROME, label = "Again"),
            ),
            Triple(
                TileKind.PC_APP,
                TileConfig(appId = "a".repeat(32), appLabel = "OBS"),
                TileConfig(appId = "a".repeat(32), appLabel = "OBS", titleOverride = "Record"),
            ),
            Triple(
                TileKind.COMMAND,
                TileConfig(commandId = "b".repeat(32), commandLabel = "Snap"),
                TileConfig(commandId = "b".repeat(32), commandLabel = "Snap", icon = "CAMERA"),
            ),
        )
        cases.forEach { (kind, first, second) ->
            val layout = validPageLayout(pair(kind, first, second).tiles)!!
            val edited = configureTile(
                layout,
                "two",
                layout.tile("two")!!.config.copy(subtitleOverride = "Edited"),
            )!!
            assertEquals("$kind first", layout.tile("one"), edited.tile("one"))
            assertEquals("Edited", edited.tile("two")?.config?.subtitleOverride)
            assertEquals(
                "$kind stored",
                edited,
                decodePanelLayouts(
                    encodePanelLayouts(defaults.withPage(PanelPage.SYSTEM, edited)),
                    defaults,
                ).system,
            )
        }
    }

    /** Duplicates and cross-page cards all over, in the shared shape. */
    private fun everywhere(): PanelLayouts = PanelLayouts(
        system = PageLayout(
            listOf(
                PanelTile("s.media.1", TileKind.MEDIA, GridRect(0, 0, 19, 10)),
                PanelTile("s.media.2", TileKind.MEDIA, GridRect(19, 0, 19, 10)),
                PanelTile("s.volume", TileKind.VOLUME, GridRect(38, 0, 10, 9)),
                PanelTile("s.processes.1", TileKind.PROCESSES, GridRect(0, 10, 13, 9)),
                PanelTile("s.processes.2", TileKind.PROCESSES, GridRect(13, 10, 13, 9)),
            ),
        ),
        home = PageLayout(
            listOf(
                PanelTile("h.history.1", TileKind.CPU_HISTORY, GridRect(0, 0, 16, 8)),
                PanelTile("h.history.2", TileKind.CPU_HISTORY, GridRect(16, 0, 16, 8)),
                PanelTile("h.storage", TileKind.STORAGE, GridRect(32, 0, 13, 9)),
                PanelTile("h.memory.detailed", TileKind.SYSTEM_MEMORY, GridRect(0, 9, 10, 8)),
                PanelTile("h.network.large", TileKind.SYSTEM_NETWORK, GridRect(10, 9, 10, 8)),
                PanelTile("h.memory", TileKind.MEMORY, GridRect(20, 9, 8, 8)),
                PanelTile("h.network", TileKind.NETWORK, GridRect(28, 9, 9, 8)),
            ),
        ),
        controls = PageLayout(
            listOf(
                PanelTile("c.clock.1", TileKind.CLOCK, GridRect(0, 0, 10, 8)),
                PanelTile("c.clock.2", TileKind.CLOCK, GridRect(10, 0, 10, 8)),
                PanelTile(
                    "c.shortcuts.1",
                    TileKind.SHORTCUTS,
                    GridRect(20, 0, 10, 10),
                    TileConfig(shortcutIds = Actions.defaultHomeShortcutIds),
                ),
                PanelTile(
                    "c.shortcuts.2",
                    TileKind.SHORTCUTS,
                    GridRect(30, 0, 10, 10),
                    TileConfig(
                        shortcutIds = listOf(
                            Actions.BRAVE,
                            Actions.NOTEPAD,
                            Actions.SLEEP_PC,
                            Actions.FILES,
                        ),
                        shortcutLabels = listOf("Web"),
                    ),
                ),
                PanelTile(
                    "c.note",
                    TileKind.NOTE,
                    GridRect(0, 10, 12, 11),
                    TileConfig(note = "- one\nplain\n- two"),
                ),
                PanelTile("c.volume", TileKind.VOLUME, GridRect(12, 10, 10, 9)),
            ),
        ),
    )

    @Test
    fun `duplicates round trip through storage and the synced document`() {
        val layouts = everywhere()
        PanelPage.entries.forEach { page ->
            assertEquals("$page", layouts.page(page), validPageLayout(layouts.page(page).tiles))
        }
        assertEquals(layouts, decodePanelLayouts(encodePanelLayouts(layouts), defaults))
        val config = PanelConfig("Rayed", layouts, PanelSettings())
        assertEquals(
            config,
            decodePanelConfig(JSONObject(encodePanelConfig(config).toString())),
        )
        // The shape and version an older side reads are unchanged; it
        // is only its own one-of-each check that would refuse this.
        val root = JSONObject(encodePanelLayouts(layouts))
        assertEquals(1, root.getInt("version"))
        assertEquals(
            "MEDIA",
            root.getJSONObject("pages").getJSONArray("system")
                .getJSONObject(0).getString("kind"),
        )
    }

    @Test
    fun `overlap, shared ids and unsafe configs are still refused`() {
        val clock = PanelTile("one", TileKind.CLOCK, GridRect(0, 0, 10, 8))
        assertNull(
            validPageLayout(listOf(clock, clock.copy(id = "two", rect = GridRect(9, 0, 10, 8)))),
        )
        assertNull(
            validPageLayout(listOf(clock, clock.copy(rect = GridRect(10, 0, 10, 8)))),
        )
        // Off the grid, under the minimum, blank id. There is no
        // maximum but the grid itself (V071Tests).
        assertNull(validPageLayout(listOf(clock.copy(rect = GridRect(39, 0, 10, 8)))))
        assertNull(validPageLayout(listOf(clock.copy(rect = GridRect(0, 0, 9, 8)))))
        assertNull(validPageLayout(listOf(clock.copy(id = " "))))
        // A page past the safety bound, however its tiles sit.
        assertNull(
            validPageLayout(
                (0..MAX_TILES_PER_PAGE).map { clock.copy(id = "tile.$it") },
            ),
        )
        // The configs no editor may place, duplicates or not.
        fun tile(kind: TileKind, config: TileConfig) =
            PanelTile("t", kind, GridRect(0, 0, 12, 12), config)
        assertNull(validPageLayout(listOf(tile(TileKind.ACTION, TileConfig(actionId = "shell")))))
        assertNull(
            validPageLayout(
                listOf(tile(TileKind.NOTE, TileConfig(note = "x".repeat(MAX_NOTE_LENGTH + 1)))),
            ),
        )
        assertNull(
            validPageLayout(
                listOf(
                    tile(
                        TileKind.COMMAND,
                        TileConfig(commandId = "calc.exe", commandLabel = "Calc"),
                    ),
                ),
            ),
        )
        assertNull(
            validPageLayout(
                listOf(
                    tile(
                        TileKind.PC_APP,
                        TileConfig(appId = "C:/apps/obs.exe", appLabel = "OBS"),
                    ),
                ),
            ),
        )
        // And the engine refuses a shared id or an unsafe config too,
        // rather than placing a second tile under the first one's name.
        val placed = addTile(empty, "one", TileKind.CLOCK)!!
        assertNull(addTile(placed, "one", TileKind.CPU))
        assertNull(addTile(empty, "x", TileKind.ACTION, TileConfig(actionId = "shell")))
    }

    @Test
    fun `the shipped panel and its reset are exactly what shipped`() {
        assertEquals(
            PanelLayouts(
                system = PageLayout(
                    listOf(
                        PanelTile(
                            "system.cpu-history",
                            TileKind.CPU_HISTORY,
                            GridRect(0, 0, 32, 13),
                        ),
                        PanelTile("system.memory", TileKind.SYSTEM_MEMORY, GridRect(32, 0, 16, 13)),
                        PanelTile("system.storage", TileKind.STORAGE, GridRect(0, 13, 18, 11)),
                        PanelTile(
                            "system.network",
                            TileKind.SYSTEM_NETWORK,
                            GridRect(18, 13, 14, 11),
                        ),
                        PanelTile("system.processes", TileKind.PROCESSES, GridRect(32, 13, 16, 11)),
                    ),
                ),
                home = PageLayout(
                    listOf(
                        PanelTile("home.clock", TileKind.CLOCK, GridRect(0, 0, 14, 13)),
                        PanelTile("home.cpu", TileKind.CPU, GridRect(14, 0, 11, 13)),
                        PanelTile("home.memory", TileKind.MEMORY, GridRect(25, 0, 11, 13)),
                        PanelTile("home.network", TileKind.NETWORK, GridRect(36, 0, 12, 13)),
                        PanelTile("home.media", TileKind.MEDIA, GridRect(0, 13, 25, 11)),
                        PanelTile(
                            "home.shortcuts",
                            TileKind.SHORTCUTS,
                            GridRect(25, 13, 11, 11),
                            TileConfig(shortcutIds = Actions.defaultHomeShortcutIds),
                        ),
                        PanelTile("home.volume", TileKind.VOLUME, GridRect(36, 13, 12, 11)),
                    ),
                ),
                controls = PageLayout(
                    Actions.defaultControlIds.mapIndexed { index, actionId ->
                        PanelTile(
                            "controls.$index",
                            TileKind.ACTION,
                            GridRect((index % 4) * 12, (index / 4) * 12, 12, 12),
                            TileConfig(actionId = actionId),
                        )
                    },
                ),
            ),
            defaults,
        )
        // Reset is these defaults, a page at a time or whole, over a
        // panel of duplicates as over any other.
        val changed = everywhere()
        PanelPage.entries.forEach { page ->
            assertEquals(
                defaults.page(page),
                changed.withPage(page, defaults.page(page)).page(page),
            )
        }
        // The user's old picker choices still migrate into the reset.
        val controls = listOf(
            Actions.BRAVE, Actions.CHROME, Actions.NOTEPAD, Actions.FILES,
            Actions.CALCULATOR, Actions.SETTINGS, Actions.SLEEP_PC, Actions.LOCK_PC,
        )
        val shortcuts = listOf(Actions.EDGE, Actions.VSCODE, Actions.MUTE_VOLUME, Actions.FILES)
        val migrated = defaultPanelLayouts(controls, shortcuts)
        assertEquals(controls, migrated.controls.tiles.map { it.config.actionId })
        assertEquals(shortcuts, migrated.home.tile("home.shortcuts")?.config?.shortcutIds)
        assertEquals(defaults.system, migrated.system)
    }

    @Test
    fun `a layout stored before this reads back tile for tile`() {
        val stored = """{"version":1,"pages":{
            "system":[{"id":"system.cpu-history","kind":"CPU_HISTORY","column":0,
                "row":0,"width":32,"height":13}],
            "home":[
                {"id":"home.clock","kind":"CLOCK","column":0,"row":0,
                    "width":14,"height":13,"titleOverride":"Desk clock"},
                {"id":"home.shortcuts","kind":"SHORTCUTS","column":25,"row":13,
                    "width":11,"height":11,
                    "shortcutIds":["chrome","vscode","files","lock-pc"]}],
            "controls":[
                {"id":"controls.0","kind":"ACTION","column":0,"row":0,
                    "width":12,"height":12,"actionId":"chrome"},
                {"id":"tile.note","kind":"NOTE","column":12,"row":0,
                    "width":12,"height":11,"note":"- old\nplain"}]}}"""
        assertEquals(
            PanelLayouts(
                system = PageLayout(
                    listOf(
                        PanelTile(
                            "system.cpu-history",
                            TileKind.CPU_HISTORY,
                            GridRect(0, 0, 32, 13),
                        ),
                    ),
                ),
                home = PageLayout(
                    listOf(
                        PanelTile(
                            "home.clock",
                            TileKind.CLOCK,
                            GridRect(0, 0, 14, 13),
                            TileConfig(titleOverride = "Desk clock"),
                        ),
                        PanelTile(
                            "home.shortcuts",
                            TileKind.SHORTCUTS,
                            GridRect(25, 13, 11, 11),
                            TileConfig(shortcutIds = Actions.defaultHomeShortcutIds),
                        ),
                    ),
                ),
                controls = PageLayout(
                    listOf(
                        PanelTile(
                            "controls.0",
                            TileKind.ACTION,
                            GridRect(0, 0, 12, 12),
                            TileConfig(actionId = Actions.CHROME),
                        ),
                        PanelTile(
                            "tile.note",
                            TileKind.NOTE,
                            GridRect(12, 0, 12, 11),
                            TileConfig(note = "- old\nplain"),
                        ),
                    ),
                ),
            ),
            decodePanelLayouts(stored, defaults),
        )
    }

    /**
     * [length] UTF-16 units of the dearest text a valid field can hold.
     * Every limit here counts UTF-16 units, and org.json writes this
     * CJK character raw at three UTF-8 bytes a unit; a quote, a
     * backslash or a note's newline escapes to two bytes, a surrogate
     * pair is four bytes for two units, and controls never validate,
     * so nothing a tile may carry costs the phone more a unit. It is
     * also a letter, so the first name may be made of it.
     */
    private fun expensive(length: Int): String = "\u6f22".repeat(length)

    /**
     * What [json] costs in the agent's answer. Its .NET default encoder
     * writes each non-ASCII UTF-16 unit as a six-byte unicode escape,
     * twice what the phone pays for the text above; the ASCII in these
     * bodies is syntax, field names and plain values it leaves alone.
     * The agent's own tests measure its real serializer; this keeps
     * the phone's cap honest about the answer it has to read.
     */
    private fun agentEscapedBytes(json: String): Int =
        json.sumOf { if (it.code < 128) 1 else 6 }

    /** Eighteen minimum tiles filling the grid, every text at its limit. */
    private fun fullest(page: Int, kind: TileKind): PageLayout = PageLayout(
        (0 until 18).map { index ->
            val renamed = TileConfig(
                titleOverride = expensive(MAX_TITLE_OVERRIDE_LENGTH),
                subtitleOverride = expensive(MAX_SUBTITLE_OVERRIDE_LENGTH),
                themeAccent = "#2997FF",
                themeBackground = "#121218",
                themeText = "#FFFFFF",
                iconThemed = false,
                elementOffsets = tileElementIds(kind).map {
                    ElementOffset(it, -900, 900, 3000, 400)
                },
            )
            PanelTile(
                // The full 64 units an id may be, in the same dear text
                // as everything else — an id is only refused for being
                // blank or carrying a control — with the last character
                // stepped along the CJK block so no two ids are one.
                id = expensive(63) + ('\u6f22'.code + page * 18 + index).toChar(),
                kind = kind,
                rect = GridRect((index % 6) * 8, (index / 6) * 8, 8, 8),
                config = when (kind) {
                    TileKind.NOTE -> renamed.copy(note = expensive(MAX_NOTE_LENGTH))
                    else -> renamed.copy(
                        commandId = "a".repeat(32),
                        commandLabel = expensive(MAX_COMMAND_LABEL_LENGTH),
                        commandDetail = expensive(MAX_COMMAND_DETAIL_LENGTH),
                        icon = "DISPLAY_OFF",
                        logoId = "b".repeat(32),
                    )
                },
            )
        },
    )

    @Test
    fun `eighteen is the physical most and the fullest config fits the cap`() {
        // Every kind is at least 8 by 8, so no packing of the grid
        // beats eighteen, and the safety bound sits above the real one.
        TileKind.entries.forEach { kind ->
            val limits = tileLimits(kind)
            assertTrue("$kind", limits.minWidth >= 8 && limits.minHeight >= 8)
        }
        assertEquals(18, LAYOUT_COLUMNS * LAYOUT_ROWS / 64)
        assertTrue(MAX_TILES_PER_PAGE > 18)

        // Notes carry the longest text and commands the most fields,
        // so both are built at the physical most on all three pages:
        // eighteen minimum tiles a page, 64-unit ids and every text
        // field at its limit in the dearest text there is, beside the
        // longest name, repository, tile selections and setting names
        // and a revision with as many digits as a long can hold. The
        // cap is the whole body each way (net/AgentClient.kt) — the
        // upload with its base revision, and the agent's answer
        // holding a synced document and a pending one at once, in the
        // phone's spelling and in the agent's escaped one — so every
        // body is measured, not the document alone.
        listOf(TileKind.NOTE, TileKind.COMMAND).forEach { kind ->
            val layouts = PanelLayouts(
                system = fullest(0, kind),
                home = fullest(1, kind),
                controls = fullest(2, kind),
                extraPages = (0 until 5).map {
                    ExtraPage("page-fullest$it", expensive(24), fullest(3 + it, kind))
                },
            )
            PanelPage.entries.forEach { page ->
                assertEquals(
                    "$kind $page",
                    layouts.page(page),
                    validPageLayout(layouts.page(page).tiles),
                )
            }
            assertNull(addTile(layouts.home, "one.more", kind, configFor(kind)))
            val config = PanelConfig(
                name = expensive(30),
                layout = layouts,
                settings = PanelSettings(
                    idleDimMinutes = 15,
                    use24HourClock = false,
                    showClockSeconds = false,
                    controlIds = listOf(
                        Actions.TASK_MANAGER, Actions.MUTE_VOLUME,
                        Actions.DISPLAY_OFF, Actions.CALCULATOR,
                        Actions.PHOTOSHOP, Actions.PREMIERE,
                        Actions.SETTINGS, Actions.SLEEP_PC,
                    ),
                    homeShortcutIds = listOf(
                        Actions.TASK_MANAGER, Actions.MUTE_VOLUME,
                        Actions.DISPLAY_OFF, Actions.CALCULATOR,
                    ),
                    githubRepo = "o".repeat(39) + "/" + "r".repeat(100),
                    accent = AccentColour.PURPLE,
                    customAccent = 0xFF123456L,
                    theme = DeckThemeChoice.OLED_MINIMAL,
                    cardCorners = CardCorners.DEFAULT,
                    textSize = PanelTextSize.DEFAULT,
                    startPage = PanelPage.CONTROLS,
                    showHeaderBattery = false,
                    showHeaderPcName = false,
                    showHeaderConnection = false,
                    idleDimLevel = IdleDimLevel.VERY_DARK,
                    alertThreshold = AlertThreshold.NINETY_FIVE,
                    showClockDate = false,
                    showGitHubCi = false,
                ),
            )
            val upload = JSONObject()
                .put("baseRevision", Long.MAX_VALUE - 1)
                .put("config", encodePanelConfig(config))
                .toString()
            val answer = JSONObject()
                .put("revision", Long.MAX_VALUE - 1)
                .put("pendingRevision", Long.MAX_VALUE)
                .put("config", encodePanelConfig(config))
                .put("pendingConfig", encodePanelConfig(config))
                .toString()
            val bodies = listOf(
                "upload" to upload.toByteArray(Charsets.UTF_8).size,
                "answer" to answer.toByteArray(Charsets.UTF_8).size,
                "agent-escaped answer" to agentEscapedBytes(answer),
            )
            bodies.forEach { (body, bytes) ->
                assertTrue("$kind $body $bytes", bytes <= MAX_PANEL_CONFIG_BYTES)
            }
            assertEquals(
                config,
                decodePanelConfig(JSONObject(encodePanelConfig(config).toString())),
            )
            val remote = parseRemotePanelConfig(answer)
            assertNotNull("$kind answer", remote)
            assertEquals(config, remote?.config)
            assertEquals(config, remote?.pendingConfig)
        }
    }
}
