package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.audioDefaultBody
import com.rayed.deck.net.brightnessBody
import com.rayed.deck.net.parseEditorRenderRequest
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.ExtraPage
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.addExtraPage
import com.rayed.deck.util.cleanElementOffsets
import com.rayed.deck.util.clampElementOffset
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.deleteExtraPage
import com.rayed.deck.util.moveExtraPage
import com.rayed.deck.util.renameExtraPage
import com.rayed.deck.util.resizedElementOffset
import com.rayed.deck.util.startPageIndex
import com.rayed.deck.util.tileElementIds
import com.rayed.deck.util.validExtraPages
import com.rayed.deck.util.validTile
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** v0.7.5: transforms, ungrouped elements, new kinds, extra pages. */
class V075Tests {

    private val id = "0123456789abcdef0123456789abcdef"

    @Test
    fun `scales are stored bounded and a default entry is not`() {
        assertEquals(
            listOf(ElementOffset("value", 0, 0, 2000, 500)),
            cleanElementOffsets(
                TileKind.CPU,
                listOf(
                    ElementOffset("value", 0, 0, 2000, 500),
                    ElementOffset("graph", 0, 0, 399, 1000),
                    ElementOffset("title", 0, 0, 1000, 3001),
                    ElementOffset("detail", 0, 0),
                ),
            ),
        )
        // A corner drag scales by the share of the element's own size.
        assertEquals(
            ElementOffset("value", 10, 20, 1500, 400),
            resizedElementOffset(ElementOffset("value", 10, 20), 50f, -500f, 100f, 50f),
        )
        assertEquals(
            3000,
            resizedElementOffset(ElementOffset("value", 0, 0), 999f, 0f, 100f, 50f).scaleX,
        )
        // Moving keeps the scales it was given.
        val moved = clampElementOffset(
            "value", 100, 0, 1000f, 500f, 0f, 0f, 100f, 50f, 20f,
            scaleX = 2000, scaleY = 500,
        )
        assertEquals(2000, moved.scaleX)
        assertEquals(500, moved.scaleY)
    }

    @Test
    fun `scale wire shape omits defaults and round trips`() {
        val tile = PanelTile(
            "cpu", TileKind.CPU, GridRect(0, 0, 11, 13),
            TileConfig(
                elementOffsets = listOf(
                    ElementOffset("value", 0, 0, 2000, 1000),
                    ElementOffset("graph", 40, 0),
                ),
            ),
        )
        val layouts = PanelLayouts(
            PageLayout(emptyList()), PageLayout(listOf(tile)), PageLayout(emptyList()),
        )
        val json = encodePanelLayouts(layouts)
        assertTrue(json.contains("\"scaleX\":2000"))
        assertFalse(json.contains("\"scaleY\""))
        assertEquals(
            tile.config.elementOffsets,
            decodePanelLayouts(json, defaultPanelLayouts()).home.tiles.single()
                .config.elementOffsets,
        )
    }

    @Test
    fun `legacy groups expand only when no individual is stored`() {
        val expanded = cleanElementOffsets(
            TileKind.MEDIA,
            listOf(ElementOffset("body", 100, -50, 2000, 2000), ElementOffset("controls", 0, 80)),
        )
        assertEquals(
            setOf("track", "artist", "subtitle", "previous", "play", "next"),
            expanded.map { it.id }.toSet(),
        )
        // x/y only, never the group's scale.
        assertTrue(expanded.all { it.scaleX == 1000 && it.scaleY == 1000 })
        assertEquals(100, expanded.first { it.id == "track" }.x)
        // One individual stored: the group does not overwrite the rest.
        assertEquals(
            listOf(ElementOffset("track", 5, 5)),
            cleanElementOffsets(
                TileKind.MEDIA,
                listOf(ElementOffset("body", 100, 100), ElementOffset("track", 5, 5)),
            ),
        )
        assertEquals(
            listOf(ElementOffset("slider", 30, 0)),
            cleanElementOffsets(TileKind.VOLUME, listOf(ElementOffset("controls", 30, 0))),
        )
        assertEquals(
            11,
            cleanElementOffsets(
                TileKind.APP_VOLUME,
                listOf(ElementOffset("controls", 1, 0), ElementOffset("list", 2, 0)),
            ).size,
        )
        // The contract's ids, spot-checked whole.
        assertEquals(
            listOf("title", "value", "mute", "detail", "slider", "output", "input"),
            tileElementIds(TileKind.VOLUME),
        )
        assertEquals(
            listOf("title", "value", "slider", "detail", "selector"),
            tileElementIds(TileKind.BRIGHTNESS),
        )
        assertEquals(
            listOf("icon", "title", "subtitle"),
            tileElementIds(TileKind.WINDOWS_CONTROL),
        )
    }

    @Test
    fun `new kinds validate by opaque and fixed ids alone`() {
        assertTrue(
            validTile(PanelTile("b", TileKind.BRIGHTNESS, GridRect(0, 0, 16, 11))) != null,
        )
        val bad = validTile(
            PanelTile(
                "b", TileKind.BRIGHTNESS, GridRect(0, 0, 16, 11),
                TileConfig(displayId = "../path", displayLabel = "x"),
            ),
        )!!
        assertNull(bad.config.displayId)
        assertNull(
            validTile(
                PanelTile(
                    "t", TileKind.TASKBAR_APP, GridRect(0, 0, 12, 12),
                    TileConfig(taskbarId = "C:\\app.exe", taskbarLabel = "App"),
                ),
            ),
        )
        assertTrue(
            validTile(
                PanelTile(
                    "t", TileKind.TASKBAR_APP, GridRect(0, 0, 12, 12),
                    TileConfig(taskbarId = id, taskbarLabel = "App"),
                ),
            ) != null,
        )
        assertNull(
            validTile(
                PanelTile(
                    "w", TileKind.WINDOWS_CONTROL, GridRect(0, 0, 12, 12),
                    TileConfig(controlId = "shutdown"),
                ),
            ),
        )
        // Other kinds carry none of the new fields.
        val cpu = validTile(
            PanelTile(
                "c", TileKind.CPU, GridRect(0, 0, 11, 13),
                TileConfig(taskbarId = id, controlId = "vpn", displayId = id),
            ),
        )!!
        assertNull(cpu.config.taskbarId)
        assertNull(cpu.config.controlId)
        assertNull(cpu.config.displayId)
    }

    @Test
    fun `extra pages add rename reorder delete and start`() {
        var layouts = defaultPanelLayouts()
        layouts = addExtraPage(layouts, "page-aaaa1111", "Games")
        layouts = addExtraPage(layouts, "page-bbbb2222", "Work")
        assertEquals(
            listOf("system", "home", "controls", "page-aaaa1111", "page-bbbb2222"),
            layouts.pageKeys(),
        )
        layouts = renameExtraPage(layouts, "page-aaaa1111", "Play")
        assertEquals("Play", layouts.pageName("page-aaaa1111"))
        layouts = moveExtraPage(layouts, "page-bbbb2222", -1)
        assertEquals("page-bbbb2222", layouts.extraPages.first().id)
        assertEquals(4, startPageIndex(layouts, PanelPage.HOME, "page-aaaa1111"))
        layouts = deleteExtraPage(layouts, "page-aaaa1111")
        // A deleted start page falls back to the core choice.
        assertEquals(1, startPageIndex(layouts, PanelPage.HOME, "page-aaaa1111"))
        // Core pages are not deletable, bad ids and a sixth page refuse.
        assertEquals(layouts, deleteExtraPage(layouts, "home"))
        assertEquals(layouts, addExtraPage(layouts, "Home", "Nope"))
        var full = layouts
        (0 until 6).forEach { full = addExtraPage(full, "page-cccc000$it", "P$it") }
        assertEquals(5, full.extraPages.size)
        assertNull(
            validExtraPages(
                listOf(
                    ExtraPage("page-aaaa1111", "A", PageLayout(emptyList())),
                    ExtraPage("page-aaaa1111", "B", PageLayout(emptyList())),
                ),
            ),
        )
        assertNull(validExtraPages(listOf(ExtraPage("page-aaaa1111", "x".repeat(25), PageLayout(emptyList())))))
    }

    @Test
    fun `extra pages and start id round trip the synced document`() {
        val layouts = addExtraPage(defaultPanelLayouts(), "page-aaaa1111", "Games")
            .withLayoutKey(
                "page-aaaa1111",
                PageLayout(
                    listOf(
                        PanelTile(
                            "w", TileKind.WINDOWS_CONTROL, GridRect(0, 0, 12, 12),
                            TileConfig(controlId = "project"),
                        ),
                    ),
                ),
            )
        val config = PanelConfig(
            "Rayed", layouts, PanelSettings(startPageId = "page-aaaa1111"),
        )
        val json = encodePanelConfig(config)
        assertTrue(json.getJSONObject("layout").has("extraPages"))
        assertEquals(config, decodePanelConfig(JSONObject(json.toString())))
        // A start id with no such page is cleared, not synced.
        val stale = PanelConfig(
            "Rayed", defaultPanelLayouts(), PanelSettings(startPageId = "page-aaaa1111"),
        )
        assertFalse(encodePanelConfig(stale).getJSONObject("settings").has("startPageId"))
        // No extras: the document is the old shape.
        assertFalse(
            encodePanelConfig(PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()))
                .getJSONObject("layout").has("extraPages"),
        )
        // The PC editor may ask for an extra page, not a missing one.
        fun request(page: String) = JSONObject()
            .put("version", 1).put("id", "a".repeat(64)).put("page", page)
            .put("config", encodePanelConfig(config)).toString()
        assertEquals("page-aaaa1111", parseEditorRenderRequest(request("page-aaaa1111"))?.page)
        assertNull(parseEditorRenderRequest(request("page-zzzz9999")))
    }

    private val state = """
        {"hostName":"PC","uptimeSeconds":1,"cpuPercent":1.0,"cpuHistory":[],
         "memory":{"totalBytes":2,"usedBytes":1},
         "network":{"downBytesPerSecond":0.0,"upBytesPerSecond":0.0,
                    "historyDownBytesPerSecond":[]},
         "disks":[],"processes":[],
         "volume":{"available":true,"level":50,"muted":false},
         "media":{"available":false,"title":null,"artist":null,"isPlaying":false},
         "actions":[]}
    """.trimIndent()

    @Test
    fun `new state parses bounded and an older agent is null`() {
        val old = JsonParsing.parseState(state)
        assertNull(old.displays)
        assertNull(old.taskbarApps)
        assertNull(old.windowsControls)
        assertNull(old.audioDevices)
        val displays = (0 until 10).joinToString(",") {
            """{"id":"${"%032x".format(it + 1)}","name":"D$it","brightness":70,""" +
                """"available":true,"kind":"external"}"""
        }
        val body = state.dropLast(1) + """,
          "displays":[$displays,{"id":"path","name":"bad","brightness":1,
             "available":true,"kind":"internal"}],
          "taskbarApps":[{"id":"$id","label":"Browser","running":true},
             {"id":"$id","label":"Dupe","running":false},
             {"id":"x","label":"Bad","running":true}],
          "windowsControls":[{"id":"vpn","available":true,"active":null},
             {"id":"shutdown","available":true,"active":true}],
          "audioDevices":{"outputs":[{"id":"$id","name":"Speakers","current":true}],
             "inputs":[]}}"""
        val parsed = JsonParsing.parseState(body)
        assertEquals(8, parsed.displays?.size)
        assertEquals(1, parsed.taskbarApps?.size)
        assertTrue(parsed.taskbarApps!!.single().running)
        assertEquals(listOf("vpn"), parsed.windowsControls?.map { it.id })
        assertNull(parsed.windowsControls!!.single().active)
        assertEquals("Speakers", parsed.audioDevices?.outputs?.single()?.name)
        // A malformed block costs only itself.
        val broken = JsonParsing.parseState(state.dropLast(1) + ""","displays":7}""")
        assertNull(broken.displays)
        assertEquals("PC", broken.hostName)
    }

    @Test
    fun `endpoint bodies and answers are exact`() {
        assertEquals(
            JSONObject().put("id", id).put("level", 100).toString(),
            brightnessBody(id, 140),
        )
        assertEquals(
            JSONObject().put("id", id).put("kind", "input").toString(),
            audioDefaultBody(id, "input"),
        )
        assertEquals(
            id to 70,
            JsonParsing.parseBrightnessUpdate("""{"ok":true,"id":"$id","level":70}"""),
        )
        val (ok, running, message) = JsonParsing.parseTaskbarToggle(
            """{"ok":false,"id":"$id","running":true,"message":"Still open"}""",
        )
        assertFalse(ok)
        assertTrue(running)
        assertEquals("Still open", message)
    }
}
