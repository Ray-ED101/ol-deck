package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.PhoneDimensions
import com.rayed.deck.data.cleanPhoneDimensions
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.data.panelConfigHash
import com.rayed.deck.model.Actions
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.PendingVolume
import com.rayed.deck.util.SliderMath
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TILE_ELEMENT_IDS
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.accentDuotoneMatrix
import com.rayed.deck.util.clampElementOffset
import com.rayed.deck.util.cleanElementOffsets
import com.rayed.deck.util.cleanTileColour
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.defaultTileSize
import com.rayed.deck.util.readableTileText
import com.rayed.deck.util.reconciledPendingVolume
import com.rayed.deck.util.resizeTile
import com.rayed.deck.util.statStyles
import com.rayed.deck.util.tileCatalogueEntries
import com.rayed.deck.util.tileContentScale
import com.rayed.deck.util.tileElementIds
import com.rayed.deck.util.tileLimits
import com.rayed.deck.util.tileLogoIds
import com.rayed.deck.util.validTile
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * v0.7.1 on the phone: the shared codec fields exactly as the contract
 * spells them, no maximum tile size, per-tile themes and icon treatment,
 * moved elements, temperatures at the boundary, the phone's real
 * dimensions, a catalogue with no duplicates in it, and the mixer's
 * vertical fader maths.
 */
class V071Tests {

    private val logo = "a".repeat(32)
    private val otherLogo = "b".repeat(32)

    private fun layoutsWith(tile: PanelTile): PanelLayouts =
        defaultPanelLayouts().copy(home = PageLayout(listOf(tile)))

    private fun roundTrip(tile: PanelTile): PanelTile =
        decodePanelLayouts(
            encodePanelLayouts(layoutsWith(tile)),
            defaultPanelLayouts(),
        ).home.tiles.single()

    @Test
    fun `a tile theme, icon treatment and moved elements round trip`() {
        val tile = PanelTile(
            "cpu",
            TileKind.CPU,
            GridRect(0, 0, 11, 13),
            TileConfig(
                themeAccent = "#30D158",
                themeBackground = "#10231A",
                themeText = "#FFFFFF",
                iconThemed = false,
                elementOffsets = listOf(
                    ElementOffset("value", 120, -80),
                    ElementOffset("graph", 0, 200),
                ),
            ),
        )
        assertEquals(tile, roundTrip(tile))
        // The wire spells the contract's names, and the themed default
        // is absent rather than a field every tile carries.
        val json = JSONObject(encodePanelLayouts(layoutsWith(tile)))
            .getJSONObject("pages").getJSONArray("home").getJSONObject(0)
        assertEquals("#30D158", json.getString("themeAccent"))
        assertEquals("#10231A", json.getString("themeBackground"))
        assertEquals("#FFFFFF", json.getString("themeText"))
        assertFalse(json.getBoolean("iconThemed"))
        assertEquals("value", json.getJSONArray("elementOffsets").getJSONObject(0).getString("id"))
        val plain = JSONObject(
            encodePanelLayouts(
                layoutsWith(PanelTile("c", TileKind.CPU, GridRect(0, 0, 11, 13))),
            ),
        ).getJSONObject("pages").getJSONArray("home").getJSONObject(0)
        assertFalse(plain.has("iconThemed"))
        assertFalse(plain.has("themeAccent"))
        assertFalse(plain.has("elementOffsets"))
        assertTrue(roundTrip(PanelTile("c", TileKind.CPU, GridRect(0, 0, 11, 13))).config.iconThemed)
    }

    @Test
    fun `an invalid colour drops to the deck theme, never the page`() {
        assertEquals("#2997FF", cleanTileColour("#2997ff"))
        assertNull(cleanTileColour("2997FF"))
        assertNull(cleanTileColour("#2997F"))
        assertNull(cleanTileColour("#GGGGGG"))
        assertNull(cleanTileColour("#FF2997FF"))
        val tile = validTile(
            PanelTile(
                "cpu",
                TileKind.CPU,
                GridRect(0, 0, 11, 13),
                TileConfig(
                    themeAccent = "blue",
                    themeBackground = "#121218",
                    themeText = "#12345",
                ),
            ),
        )!!
        assertNull(tile.config.themeAccent)
        assertEquals("#121218", tile.config.themeBackground)
        assertNull(tile.config.themeText)
    }

    @Test
    fun `element offsets are the kind's own, bounded and first wins`() {
        // The contract's per-kind elements, whole.
        assertEquals(listOf("title", "value", "date", "detail", "ci"), tileElementIds(TileKind.CLOCK))
        assertEquals(
            listOf(
                "title", "artwork", "track", "artist", "subtitle", "progress",
                "previous", "play", "next", "switch",
            ),
            tileElementIds(TileKind.MEDIA),
        )
        assertEquals(
            listOf("title", "master") + (1..9).map { "channel$it" } + "paging",
            tileElementIds(TileKind.APP_VOLUME),
        )
        assertEquals(
            listOf("title", "value", "graph", "bar", "detail"),
            tileElementIds(TileKind.STAT),
        )
        TileKind.entries.forEach { kind ->
            assertTrue("$kind", tileElementIds(kind).all { it in TILE_ELEMENT_IDS })
            assertTrue("$kind", tileElementIds(kind).isNotEmpty())
        }
        assertEquals(
            listOf(ElementOffset("value", 100, 0)),
            cleanElementOffsets(
                TileKind.CPU,
                listOf(
                    ElementOffset("value", 100, 0),
                    // A duplicate, an element CPU does not have, an
                    // unknown id, out of range, and the default place.
                    ElementOffset("value", 200, 0),
                    ElementOffset("artwork", 10, 10),
                    ElementOffset("nope", 10, 10),
                    ElementOffset("graph", 901, 0),
                    ElementOffset("graph", 0, -901),
                    ElementOffset("title", 0, 0),
                ),
            ),
        )
        assertEquals(
            listOf(ElementOffset("graph", -900, 900)),
            cleanElementOffsets(TileKind.CPU, listOf(ElementOffset("graph", -900, 900))),
        )
        // At most twenty-four entries are even read.
        val many = List(24) { ElementOffset("nope$it", 1, 1) } +
            ElementOffset("value", 5, 5)
        assertTrue(cleanElementOffsets(TileKind.CPU, many).isEmpty())
        // A stored offset in the wrong shape is no offset, not a lost page.
        val stored = encodePanelLayouts(
            PanelLayouts(
                PageLayout(emptyList()),
                PageLayout(listOf(PanelTile("cpu", TileKind.CPU, GridRect(0, 0, 11, 13)))),
                PageLayout(emptyList()),
            ),
        ).replace(
            "\"height\":13",
            "\"height\":13,\"elementOffsets\":[{\"id\":\"value\",\"x\":\"5\",\"y\":0}," +
                "{\"id\":\"graph\",\"x\":40,\"y\":0},7]",
        )
        val decoded = decodePanelLayouts(stored, defaultPanelLayouts()).home.tiles.single()
        assertEquals(listOf(ElementOffset("graph", 40, 0)), decoded.config.elementOffsets)
    }

    @Test
    fun `shortcut button logos ride the shortcuts card alone`() {
        val tile = PanelTile(
            "s",
            TileKind.SHORTCUTS,
            GridRect(0, 0, 11, 11),
            TileConfig(
                shortcutIds = Actions.defaultHomeShortcutIds,
                shortcutLogoIds = listOf(logo, "", otherLogo, ""),
            ),
        )
        val kept = roundTrip(tile)
        assertEquals(listOf(logo, "", otherLogo), kept.config.shortcutLogoIds)
        // The layout names them, so storage and icon sync keep them.
        assertEquals(setOf(logo, otherLogo), layoutsWith(kept).tileLogoIds())
        // An invalid entry is the drawing; no other tile carries them.
        val cleaned = validTile(
            tile.copy(
                config = tile.config.copy(
                    shortcutLogoIds = listOf("../path", logo, "", "", otherLogo),
                ),
            ),
        )!!
        assertEquals(listOf("", logo), cleaned.config.shortcutLogoIds)
        assertTrue(
            validTile(
                PanelTile(
                    "c",
                    TileKind.CPU,
                    GridRect(0, 0, 11, 13),
                    TileConfig(shortcutLogoIds = listOf(logo)),
                ),
            )!!.config.shortcutLogoIds.isEmpty(),
        )
    }

    @Test
    fun `no tile has a maximum size and the minimums are unchanged`() {
        val minimums = mapOf(
            TileKind.CLOCK to (10 to 8), TileKind.CPU to (8 to 8),
            TileKind.MEMORY to (8 to 8), TileKind.NETWORK to (9 to 8),
            TileKind.MEDIA to (19 to 10), TileKind.SHORTCUTS to (10 to 10),
            TileKind.VOLUME to (10 to 9), TileKind.CPU_HISTORY to (16 to 8),
            TileKind.SYSTEM_MEMORY to (10 to 8), TileKind.STORAGE to (13 to 9),
            TileKind.SYSTEM_NETWORK to (10 to 8), TileKind.PROCESSES to (13 to 9),
            TileKind.GPU to (10 to 8), TileKind.APP_VOLUME to (14 to 10),
            TileKind.ACTION to (8 to 8), TileKind.STAT to (8 to 8),
            TileKind.NOTE to (8 to 8), TileKind.PC_APP to (8 to 8),
            TileKind.COMMAND to (8 to 8), TileKind.BRIGHTNESS to (10 to 8),
            TileKind.TASKBAR_APP to (8 to 8), TileKind.WINDOWS_CONTROL to (8 to 8),
            TileKind.BRIGHTNESS_MIXER to (14 to 10),
        )
        TileKind.entries.forEach { kind ->
            val limits = tileLimits(kind)
            assertEquals("$kind", minimums[kind], limits.minWidth to limits.minHeight)
            assertEquals("$kind", 48, limits.maxWidth)
            assertEquals("$kind", 24, limits.maxHeight)
        }
        // A whole page is a valid tile, and a resize may ask for it.
        val page = PageLayout(listOf(PanelTile("cpu", TileKind.CPU, GridRect(0, 0, 11, 13))))
        assertEquals(
            GridRect(0, 0, 48, 24),
            resizeTile(page, "cpu", 99, 99).tile("cpu")?.rect,
        )
        assertEquals(
            GridRect(0, 0, 48, 24),
            roundTrip(PanelTile("cpu", TileKind.CPU, GridRect(0, 0, 48, 24))).rect,
        )
        // Below the minimum is still refused whole.
        assertNull(validTile(PanelTile("cpu", TileKind.CPU, GridRect(0, 0, 7, 8))))
    }

    @Test
    fun `content grows with the tile and the shipped sizes are exact`() {
        TileKind.entries.forEach { kind ->
            // CPU, CPU history and GPU share one reference size so
            // their header matches at the same rectangle (next round).
            val (width, height) = when (kind) {
                TileKind.CPU, TileKind.CPU_HISTORY, TileKind.GPU -> 16 to 11
                else -> defaultTileSize(kind)
            }
            assertEquals("$kind", 1f, tileContentScale(kind, GridRect(0, 0, width, height)), 0.001f)
            assertTrue(
                "$kind",
                tileContentScale(kind, GridRect(0, 0, 48, 24)) > 1.3f,
            )
            val limits = tileLimits(kind)
            val small = tileContentScale(
                kind,
                GridRect(0, 0, limits.minWidth, limits.minHeight),
            )
            assertTrue("$kind $small", small in 0.82f..1f)
        }
        // Only wide does not grow text the height cannot hold.
        assertTrue(tileContentScale(TileKind.CPU, GridRect(0, 0, 48, 11)) <= 1.35f)
    }

    @Test
    fun `the catalogue has no identical entries and buttons are buttons`() {
        val entries = tileCatalogueEntries()
        assertEquals(
            entries.size,
            entries.map { Triple(it.category, it.label, it.configKey) }.toSet().size,
        )
        assertEquals(entries.size, entries.map { it.category to it.label }.toSet().size)
        assertEquals(entries.size, entries.map { it.configKey }.toSet().size)
        // Every action is a button in the Actions category; no graph is
        // promised for one, and every stat style a metric can wear is
        // its own named entry.
        assertEquals(
            Actions.catalogue.size,
            entries.count { it.category == "Actions" },
        )
        assertTrue(entries.filter { it.category == "Actions" }.none { "graph" in it.label })
        StatMetric.entries.forEach { metric ->
            assertEquals(
                "$metric",
                statStyles(metric).size,
                entries.count { it.configKey.startsWith("STAT:${metric.name}:") },
            )
        }
        assertTrue(entries.any { it.label == "CPU stat · graph" })
        assertTrue(entries.any { it.label == "CPU · number + graph" })
        assertTrue(entries.any { it.label == "CPU · wide preset, same card" })
        // A graph style exists only where real history does.
        assertFalse(StatStyle.GRAPH in statStyles(StatMetric.MEMORY))
        assertFalse(StatStyle.METER in statStyles(StatMetric.PING))
    }

    @Test
    fun `unreadable tile text is drawn readable and a duotone keeps alpha`() {
        assertEquals(0xFFFFFFFFL, readableTileText(0xFF121218L, 0xFFFFFFFFL))
        // White on white and black on black are not text anyone can read.
        assertEquals(0xFF000000L, readableTileText(0xFFFFFFFFL, 0xFFFFFFFFL))
        assertEquals(0xFFFFFFFFL, readableTileText(0xFF000000L, 0xFF101010L))
        val matrix = accentDuotoneMatrix(0xFF2997FFL)
        assertEquals(20, matrix.size)
        // Alpha row is identity; dark pixels are lifted, not left black.
        assertEquals(1f, matrix[18], 0.001f)
        assertTrue(matrix[14] > 0f)
        // A white pixel lands on the accent: luminance weights sum to
        // one, at three quarters, plus the quarter lift.
        val blue = (matrix[10] + matrix[11] + matrix[12]) * 255f + matrix[14]
        assertEquals(255f, blue, 1f)
    }

    @Test
    fun `a dragged element cannot be lost behind the card`() {
        // A 100x20 element at the tile's top-left, dragged far away:
        // at least the visible strip stays inside on each axis.
        val clamped = clampElementOffset(
            id = "title",
            xPermille = 900,
            yPermille = -900,
            tileWidthPx = 400f,
            tileHeightPx = 200f,
            defaultLeftPx = 0f,
            defaultTopPx = 0f,
            elementWidthPx = 100f,
            elementHeightPx = 20f,
            minVisiblePx = 28f,
        )
        // Right: left edge at most 400-28; up: the whole 20px height is
        // the strip, so it cannot go above its default at all.
        assertTrue(clamped.x / 1000f * 400f <= 372f + 1f)
        assertEquals(0, clamped.y)
        // Inside the bounds a drag is exactly where the finger put it.
        val free = clampElementOffset(
            "title", 250, 250, 400f, 200f, 0f, 0f, 100f, 20f, 28f,
        )
        assertEquals(ElementOffset("title", 250, 250), free)
        // The contract's bounds hold whatever the measurements say.
        val unmeasured = clampElementOffset(
            "title", 5000, -5000, 0f, 0f, 0f, 0f, 0f, 0f, 28f,
        )
        assertEquals(ElementOffset("title", 900, -900), unmeasured)
    }

    private fun stateWith(extra: String): String = """
        {
          "hostName": "DESK-PC", "uptimeSeconds": 60, "cpuPercent": 10.0,
          "cpuHistory": [10.0],
          "memory": {"totalBytes": 1000, "usedBytes": 500},
          "network": {"downBytesPerSecond": 0.0, "upBytesPerSecond": 0.0,
                      "historyDownBytesPerSecond": []},
          "disks": [], "processes": [],
          "volume": {"available": true, "level": 64, "muted": false},
          "media": {"available": false, "title": null, "artist": null,
                    "isPlaying": false},
          "actions": []$extra
        }
    """.trimIndent()

    @Test
    fun `temperatures are sane numbers or nothing at all`() {
        val hot = JsonParsing.parseState(
            stateWith(
                """, "cpuTemperatureCelsius": 62.4,
                   "gpu": {"available": true, "utilizationPercent": 50.0,
                           "history": [50.0], "temperatureCelsius": 71.0}""",
            ),
        )
        assertEquals(62.4, hot.cpuTemperatureCelsius!!, 0.001)
        assertEquals(71.0, hot.gpu!!.temperatureCelsius!!, 0.001)
        // Absent, null, a string and out of 0..125 are all no temperature.
        assertNull(JsonParsing.parseState(stateWith("")).cpuTemperatureCelsius)
        listOf("null", "\"62\"", "-1", "125.1", "900").forEach { raw ->
            assertNull(
                raw,
                JsonParsing.parseState(
                    stateWith(""", "cpuTemperatureCelsius": $raw"""),
                ).cpuTemperatureCelsius,
            )
        }
        assertEquals(
            125.0,
            JsonParsing.parseState(
                stateWith(""", "cpuTemperatureCelsius": 125"""),
            ).cpuTemperatureCelsius!!,
            0.001,
        )
        val bogusGpu = JsonParsing.parseState(
            stateWith(
                """, "gpu": {"available": true, "history": [],
                             "temperatureCelsius": 300}""",
            ),
        )
        assertNull(bogusGpu.gpu!!.temperatureCelsius)
    }

    @Test
    fun `the phone dimensions ride the config and an invalid one is absent`() {
        val phone = PhoneDimensions(2400, 1080, 420)
        val config = PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings(), phone)
        val encoded = encodePanelConfig(config)
        assertEquals(2400, encoded.getJSONObject("phone").getInt("widthPx"))
        assertEquals(1080, encoded.getJSONObject("phone").getInt("heightPx"))
        assertEquals(420, encoded.getJSONObject("phone").getInt("densityDpi"))
        assertEquals(phone, decodePanelConfig(encoded)!!.phone)
        // The same phone hashes the same; no phone is a different document.
        assertEquals(panelConfigHash(config), panelConfigHash(decodePanelConfig(encoded)!!))
        assertNull(cleanPhoneDimensions(PhoneDimensions(319, 1080, 420)))
        assertNull(cleanPhoneDimensions(PhoneDimensions(2400, 6001, 420)))
        assertNull(cleanPhoneDimensions(PhoneDimensions(2400, 1080, 71)))
        assertNull(cleanPhoneDimensions(PhoneDimensions(2400, 1080, 901)))
        // An invalid phone object costs the object, never the document.
        val invalid = encodePanelConfig(config).put(
            "phone",
            JSONObject().put("widthPx", 10).put("heightPx", 10).put("densityDpi", 10),
        )
        assertNull(decodePanelConfig(invalid)!!.phone)
        val wrong = encodePanelConfig(config).put("phone", "2400x1080")
        assertNull(decodePanelConfig(wrong)!!.phone)
        val absent = encodePanelConfig(config).apply { remove("phone") }
        assertNull(decodePanelConfig(absent)!!.phone)
    }

    @Test
    fun `a vertical fader reads from the top and master pending is shared`() {
        assertEquals(100f, SliderMath.valueForVerticalPosition(10f, 220f, 10f), 0.001f)
        assertEquals(0f, SliderMath.valueForVerticalPosition(210f, 220f, 10f), 0.001f)
        assertEquals(50f, SliderMath.valueForVerticalPosition(110f, 220f, 10f), 0.001f)
        // Outside the travel clamps to the ends, like the slider.
        assertEquals(100f, SliderMath.valueForVerticalPosition(-50f, 220f, 10f), 0.001f)
        assertEquals(0f, SliderMath.valueForVerticalPosition(500f, 220f, 10f), 0.001f)
        listOf(0f, 25f, 64f, 100f).forEach { level ->
            assertEquals(
                level,
                SliderMath.valueForVerticalPosition(
                    SliderMath.centerForVerticalValue(level, 220f, 10f),
                    220f,
                    10f,
                ),
                0.001f,
            )
        }
        // The one pending master level: standing under a finger and
        // through a stale poll, done when the PC reports it.
        val pending = PendingVolume(70, 1_000L)
        assertEquals(pending, reconciledPendingVolume(pending, 64, 1_500L, true))
        assertEquals(pending, reconciledPendingVolume(pending, 64, 1_500L, false))
        assertNull(reconciledPendingVolume(pending, 70, 1_500L, false))
        assertNull(reconciledPendingVolume(pending, 64, 9_000L, false))
    }
}
