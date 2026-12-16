package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayoutsStrict
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayoutsJson
import com.rayed.deck.model.ScreenRecordingState
import com.rayed.deck.model.WindowsControlState
import com.rayed.deck.model.WindowsControls
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.renderedElement
import com.rayed.deck.util.BUILT_IN_TILE_KINDS
import com.rayed.deck.util.DEFAULT_ELEMENT_SCALE
import com.rayed.deck.util.ElementCells
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.MAX_ELEMENT_HEIGHT_CELLS_CENTI
import com.rayed.deck.util.MAX_ELEMENT_WIDTH_CELLS_CENTI
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.agentModeText
import com.rayed.deck.util.availableProcessSorts
import com.rayed.deck.util.effectiveProcessSort
import com.rayed.deck.util.formatProcessNetwork
import com.rayed.deck.util.processSortFromStored
import com.rayed.deck.util.processSortLabel
import com.rayed.deck.util.processesForSort
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.clampElementOffset
import com.rayed.deck.util.cyclingPageCount
import com.rayed.deck.util.cyclingRealPage
import com.rayed.deck.util.cyclingSettledCorrection
import com.rayed.deck.util.cyclingVirtualPage
import com.rayed.deck.util.defaultSliderOrientation
import com.rayed.deck.util.defaultTileSize
import com.rayed.deck.util.displayChannels
import com.rayed.deck.util.editorSampleState
import com.rayed.deck.util.effectiveSliderOrientation
import com.rayed.deck.util.elementCellSizeText
import com.rayed.deck.util.elementCellsText
import com.rayed.deck.util.hardwareTitle
import com.rayed.deck.util.measuredElementCells
import com.rayed.deck.util.mixerPage
import com.rayed.deck.util.mixerRowsPerPage
import com.rayed.deck.util.pageDots
import com.rayed.deck.util.parseElementCells
import com.rayed.deck.util.resizedElementCells
import com.rayed.deck.util.screenRecordingActive
import com.rayed.deck.util.tileElementIds
import com.rayed.deck.util.tileLimits
import com.rayed.deck.util.validPageLayout
import com.rayed.deck.util.validTile
import com.rayed.deck.util.visualElementScale
import com.rayed.deck.util.visualElementSizePx
import com.rayed.deck.util.windowsControlDisplay
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** v0.7.8 phone half: cells, names, orientations, mixer, cycling, recording. */
class V078Tests {

    @Test
    fun `cells are shown trimmed and typed back exactly`() {
        assertEquals("6.25", elementCellsText(625))
        assertEquals("2.5", elementCellsText(250))
        assertEquals("6", elementCellsText(600))
        assertEquals("0.1", elementCellsText(10))
        assertEquals("0.05", elementCellsText(5))
        assertEquals("48", elementCellsText(4800))
        assertEquals(
            "Graph · size 6.25 × 2.5 cells",
            elementCellSizeText("Graph", ElementCells(625, 250)),
        )
        assertEquals(625, parseElementCells("6.25", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(625, parseElementCells("6,25", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(600, parseElementCells(" 6 cells ", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(600, parseElementCells("6.", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(10, parseElementCells("0.1", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(4800, parseElementCells("48", MAX_ELEMENT_WIDTH_CELLS_CENTI))
        assertEquals(2400, parseElementCells("24", MAX_ELEMENT_HEIGHT_CELLS_CENTI))
        for (centi in 10..4800) {
            assertEquals(
                centi,
                parseElementCells(elementCellsText(centi), MAX_ELEMENT_WIDTH_CELLS_CENTI),
            )
        }
    }

    @Test
    fun `typed cells are never rounded clamped or guessed`() {
        for (raw in listOf(
            "", " ", "0", "0.09", "48.01", "49", "-6", "+6", "6.251",
            "6..2", "six", "6%", ".5", "6.2.5", "1234567",
        )) {
            assertNull(raw, parseElementCells(raw, MAX_ELEMENT_WIDTH_CELLS_CENTI))
        }
        assertNull(parseElementCells("24.01", MAX_ELEMENT_HEIGHT_CELLS_CENTI))
        assertNull(parseElementCells("48", MAX_ELEMENT_HEIGHT_CELLS_CENTI))
    }

    @Test
    fun `the same typed size is the same visual size in different tiles`() {
        val offset = ElementOffset(
            "graph", 0, 0, widthCellsCenti = 625, heightCellsCenti = 250,
        )
        // A small tile's graph and a huge tile's, natural sizes far
        // apart, at the one real cell pitch of the page.
        val small = visualElementSizePx(offset, 120f, 40f, 52f, 39f)
        val huge = visualElementSizePx(offset, 900f, 300f, 52f, 39f)
        assertEquals(small, huge)
        assertEquals(6.25f * 52f, small.first, 0.001f)
        assertEquals(2.5f * 39f, small.second, 0.001f)
        // The layer scale enforces exactly that box over the natural.
        val scale = visualElementScale(offset, 120f, 40f, 52f, 39f)
        assertEquals(small.first, 120f * scale.first, 0.001f)
        assertEquals(small.second, 40f * scale.second, 0.001f)
        // Another phone's cell pitch scales the box with the grid.
        assertEquals(
            6.25f * 26f,
            visualElementSizePx(offset, 120f, 40f, 26f, 39f).first,
            0.001f,
        )
        // Live content that grows naturally keeps the chosen box.
        assertEquals(
            small,
            visualElementSizePx(offset, 240f, 80f, 52f, 39f),
        )
    }

    @Test
    fun `default and legacy sizes are measured and honoured`() {
        // No entry: the natural size, converted at the real pitch.
        assertEquals(
            ElementCells(400, 200),
            measuredElementCells(null, 208f, 78f, 52f, 39f),
        )
        val legacy = ElementOffset("graph", 10, -20, scaleX = 1500, scaleY = 800)
        assertEquals(
            208f * 1.5f to 78f * 0.8f,
            visualElementSizePx(legacy, 208f, 78f, 52f, 39f),
        )
        assertEquals(
            ElementCells(600, 160),
            measuredElementCells(legacy, 208f, 78f, 52f, 39f),
        )
        // An absolute entry reads back exactly, whatever is measured.
        val absolute = legacy.copy(widthCellsCenti = 625, heightCellsCenti = 250)
        assertEquals(
            ElementCells(625, 250),
            measuredElementCells(absolute, 208f, 78f, 52f, 39f),
        )
        // A legacy size past the stored bounds reads as what it is.
        val huge = ElementOffset("graph", 0, 0, scaleX = 3000, scaleY = 3000)
        assertEquals(6000, measuredElementCells(huge, 1040f, 78f, 52f, 39f).widthCenti)
    }

    @Test
    fun `a resize drag writes cells clamps and a move keeps them`() {
        val legacy = ElementOffset("graph", 10, -20, scaleX = 1500, scaleY = 800)
        val resized = resizedElementCells(legacy, 52f, -39f, 312f, 117f, 52f, 39f)
        assertEquals(700, resized.widthCellsCenti)
        assertEquals(200, resized.heightCellsCenti)
        assertEquals(DEFAULT_ELEMENT_SCALE, resized.scaleX)
        assertEquals(DEFAULT_ELEMENT_SCALE, resized.scaleY)
        assertEquals(10, resized.x)
        assertEquals(-20, resized.y)
        // A drag clamps to the stored bounds, both ends.
        val past = resizedElementCells(legacy, 100_000f, -100_000f, 312f, 117f, 52f, 39f)
        assertEquals(MAX_ELEMENT_WIDTH_CELLS_CENTI, past.widthCellsCenti)
        assertEquals(10, past.heightCellsCenti)
        // Moving never loses the absolute size.
        val moved = clampElementOffset(
            id = "graph", xPermille = 100, yPermille = 100,
            tileWidthPx = 500f, tileHeightPx = 300f,
            defaultLeftPx = 10f, defaultTopPx = 10f,
            elementWidthPx = 364f, elementHeightPx = 78f,
            minVisiblePx = 28f,
            widthCellsCenti = 700, heightCellsCenti = 200,
        )
        assertEquals(700, moved.widthCellsCenti)
        assertEquals(200, moved.heightCellsCenti)
    }

    private fun layouts(): PanelLayouts = PanelLayouts(
        system = PageLayout(emptyList()),
        home = PageLayout(
            listOf(
                PanelTile(
                    "v", TileKind.VOLUME, GridRect(0, 0, 12, 11),
                    TileConfig(
                        sliderOrientation = SliderOrientation.VERTICAL,
                        elementOffsets = listOf(
                            ElementOffset(
                                "slider", 5, -5,
                                widthCellsCenti = 625, heightCellsCenti = 250,
                            ),
                            ElementOffset("title", 0, 0, scaleX = 1500, scaleY = 800),
                        ),
                    ),
                ),
                PanelTile(
                    "b", TileKind.BRIGHTNESS_MIXER, GridRect(12, 0, 20, 13),
                    TileConfig(sliderOrientation = SliderOrientation.HORIZONTAL),
                ),
            ),
        ),
        controls = PageLayout(emptyList()),
    )

    @Test
    fun `cells orientation and the mixer round trip storage and sync`() {
        val layouts = layouts()
        assertEquals(
            layouts,
            decodePanelLayoutsStrict(JSONObject(encodePanelLayoutsJson(layouts).toString())),
        )
        val config = PanelConfig("Rayed", layouts, PanelSettings())
        assertEquals(
            config,
            decodePanelConfig(JSONObject(encodePanelConfig(config).toString())),
        )
        val tile = JSONObject(encodePanelLayoutsJson(layouts).toString())
            .getJSONObject("pages").getJSONArray("home").getJSONObject(0)
        assertEquals("VERTICAL", tile.getString("sliderOrientation"))
        val offset = tile.getJSONArray("elementOffsets").getJSONObject(0)
        assertEquals(625, offset.getInt("widthCellsCenti"))
        assertEquals(250, offset.getInt("heightCellsCenti"))
        // The legacy entry beside it carries no cells at all.
        val legacy = tile.getJSONArray("elementOffsets").getJSONObject(1)
        assertFalse(legacy.has("widthCellsCenti"))
        assertEquals(1500, legacy.getInt("scaleX"))
    }

    @Test
    fun `an absolute size in any other shape costs only its entry`() {
        fun mutated(change: (JSONObject) -> Unit): PanelLayouts? {
            val root = JSONObject(encodePanelLayoutsJson(layouts()).toString())
            val offset = root.getJSONObject("pages").getJSONArray("home")
                .getJSONObject(0).getJSONArray("elementOffsets").getJSONObject(0)
            change(offset)
            return decodePanelLayoutsStrict(root)
        }
        // One field without the other, out of bounds, a string, a fraction.
        for (change in listOf<(JSONObject) -> Unit>(
            { it.remove("heightCellsCenti") },
            { it.remove("widthCellsCenti") },
            { it.put("widthCellsCenti", 4801) },
            { it.put("heightCellsCenti", 2401) },
            { it.put("widthCellsCenti", 9) },
            { it.put("widthCellsCenti", "625") },
            { it.put("widthCellsCenti", 62.5) },
        )) {
            val decoded = mutated(change)!!
            val offsets = decoded.home.tile("v")!!.config.elementOffsets
            // The bad entry goes; the legacy one and the page stay.
            assertEquals(listOf("title"), offsets.map { it.id })
        }
        // An orientation this panel does not know refuses the page whole.
        val root = JSONObject(encodePanelLayoutsJson(layouts()).toString())
        root.getJSONObject("pages").getJSONArray("home").getJSONObject(0)
            .put("sliderOrientation", "DIAGONAL")
        assertNull(decodePanelLayoutsStrict(root))
    }

    @Test
    fun `orientation defaults are the shipped ones and only sliders carry it`() {
        assertEquals(SliderOrientation.HORIZONTAL, defaultSliderOrientation(TileKind.VOLUME))
        assertEquals(
            SliderOrientation.HORIZONTAL, defaultSliderOrientation(TileKind.BRIGHTNESS),
        )
        assertEquals(
            SliderOrientation.VERTICAL, defaultSliderOrientation(TileKind.APP_VOLUME),
        )
        assertEquals(
            SliderOrientation.VERTICAL, defaultSliderOrientation(TileKind.BRIGHTNESS_MIXER),
        )
        // Media seek is part of the media card, not a slider tile.
        assertNull(defaultSliderOrientation(TileKind.MEDIA))
        assertNull(effectiveSliderOrientation(TileKind.CLOCK, SliderOrientation.VERTICAL))
        assertEquals(
            SliderOrientation.HORIZONTAL, effectiveSliderOrientation(TileKind.VOLUME, null),
        )
        assertEquals(
            SliderOrientation.VERTICAL,
            effectiveSliderOrientation(TileKind.VOLUME, SliderOrientation.VERTICAL),
        )
        // Validation drops it from a kind that has no slider tile.
        val clock = validTile(
            PanelTile(
                "c", TileKind.CLOCK, GridRect(0, 0, 14, 13),
                TileConfig(sliderOrientation = SliderOrientation.VERTICAL),
            ),
        )!!
        assertNull(clock.config.sliderOrientation)
        val brightness = validTile(
            PanelTile(
                "b", TileKind.BRIGHTNESS, GridRect(0, 0, 16, 11),
                TileConfig(sliderOrientation = SliderOrientation.VERTICAL),
            ),
        )!!
        assertEquals(SliderOrientation.VERTICAL, brightness.config.sliderOrientation)
    }

    @Test
    fun `the brightness mixer is a built in like the app mixer`() {
        assertTrue(TileKind.BRIGHTNESS_MIXER in BUILT_IN_TILE_KINDS)
        assertEquals(tileLimits(TileKind.APP_VOLUME), tileLimits(TileKind.BRIGHTNESS_MIXER))
        assertEquals(14 to 10, tileLimits(TileKind.BRIGHTNESS_MIXER).let {
            it.minWidth to it.minHeight
        })
        assertEquals(20 to 13, defaultTileSize(TileKind.BRIGHTNESS_MIXER))
        assertEquals(
            listOf("title") + (1..8).map { "display$it" } + listOf("paging", "detail"),
            tileElementIds(TileKind.BRIGHTNESS_MIXER),
        )
        // Duplicates, independent configs, grid permitting.
        val page = validPageLayout(
            listOf(
                PanelTile("one", TileKind.BRIGHTNESS_MIXER, GridRect(0, 0, 20, 13)),
                PanelTile(
                    "two", TileKind.BRIGHTNESS_MIXER, GridRect(20, 0, 20, 13),
                    TileConfig(sliderOrientation = SliderOrientation.HORIZONTAL),
                ),
            ),
        )!!
        assertEquals(2, page.tiles.size)
        assertNull(page.tile("one")!!.config.sliderOrientation)
        assertEquals(
            SliderOrientation.HORIZONTAL, page.tile("two")!!.config.sliderOrientation,
        )
        // The sample has a full page and a paging strip to arrange.
        assertEquals(6, editorSampleState(null).displays?.size)
    }

    @Test
    fun `mixer rows and display channels fit whole or page`() {
        // Minimum-ish body: usable rows page, never thin clipped ones.
        assertEquals(1, mixerRowsPerPage(total = 6, available = 97f, pinned = 1))
        assertEquals(1, mixerRowsPerPage(total = 6, available = 97f, pinned = 0))
        // Everything whole needs no strip; a tall tile shows its four and more.
        assertEquals(2, mixerRowsPerPage(total = 2, available = 97f, pinned = 0))
        // The 52dp row pitch (see MixerPaging.kt): fewer whole rows
        // and a paging strip, never the cramped 36dp pitch again.
        assertEquals(4, mixerRowsPerPage(total = 6, available = 300f, pinned = 1))
        assertEquals(2, mixerRowsPerPage(total = 9, available = 220f, pinned = 1))
        assertEquals(6, mixerRowsPerPage(total = 6, available = 360f, pinned = 1))
        assertEquals(1, mixerRowsPerPage(total = 0, available = 97f, pinned = 1))
        // Paging over the rows lands on real pages.
        assertEquals(3, mixerPage(6, 2, 0).pageCount)
        assertEquals(4, mixerPage(6, 2, 2).start)
        // The minimum tile's inner width on the sized-on phone holds
        // four usable display channels.
        val minimum = displayChannels(234.4f, 58f)
        assertEquals(4, minimum.appsPerPage)
        assertTrue(minimum.channelWidth > 36f)
        // Wider adds only a whole comfortable channel.
        assertTrue(displayChannels(700f, 58f).appsPerPage >= 8)
        assertEquals(1, displayChannels(30f, 58f).appsPerPage)
    }

    @Test
    fun `pages cycle through extras with dots and start correct`() {
        for (count in listOf(3, 4, 8)) {
            assertEquals(count + 2, cyclingPageCount(count))
            // Right on the first draws the last; left on the last, the first.
            assertEquals(count - 1, cyclingRealPage(0, count))
            assertEquals(0, cyclingRealPage(count + 1, count))
            for (real in 0 until count) {
                assertEquals(real, cyclingRealPage(cyclingVirtualPage(real, count), count))
                assertNull(cyclingSettledCorrection(cyclingVirtualPage(real, count), count))
                assertEquals(
                    listOf(real),
                    pageDots(real, count).withIndex().filter { it.value }.map { it.index },
                )
            }
            // A settled sentinel returns to the real copy it drew.
            assertEquals(count, cyclingSettledCorrection(0, count))
            assertEquals(1, cyclingSettledCorrection(count + 1, count))
        }
        // A shrunken count never rests outside the real pages.
        assertEquals(1, cyclingSettledCorrection(9, 3))
        assertEquals(3, cyclingSettledCorrection(-2, 3))
        assertEquals(0, cyclingPageCount(0))
    }

    private val base = """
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
    fun `cpu name and recording parse exact and an older agent invents none`() {
        val commandId = "0123456789abcdef0123456789abcdef"
        val parsed = JsonParsing.parseState(
            base.dropLast(1) + ""","cpuName":"  Sample Processor 9000 ",
                "screenRecording":{"commandId":"$commandId","active":true}}""",
        )
        assertEquals("Sample Processor 9000", parsed.cpuName)
        assertEquals(ScreenRecordingState(commandId, true), parsed.screenRecording)
        // Unknown is null, never a guessed false.
        val unknown = JsonParsing.parseState(
            base.dropLast(1) +
                ""","screenRecording":{"commandId":"$commandId","active":null}}""",
        )
        assertNull(unknown.screenRecording?.active)
        // A shape nobody issued is no report at all.
        for (bad in listOf(
            ""","screenRecording":{"commandId":"record","active":true}}""",
            ""","screenRecording":{"active":true}}""",
            ""","screenRecording":true}""",
            ""","cpuName":7}""",
        )) {
            val state = JsonParsing.parseState(base.dropLast(1) + bad)
            assertNull(state.screenRecording)
            assertNull(state.cpuName)
        }
        val old = JsonParsing.parseState(base)
        assertNull(old.cpuName)
        assertNull(old.screenRecording)
        // Only an exact match with active true ever highlights.
        assertTrue(screenRecordingActive(parsed.screenRecording, commandId))
        assertFalse(screenRecordingActive(parsed.screenRecording, "f".repeat(32)))
        assertFalse(screenRecordingActive(unknown.screenRecording, commandId))
        assertFalse(
            screenRecordingActive(ScreenRecordingState(commandId, false), commandId),
        )
        assertFalse(screenRecordingActive(null, commandId))
        assertFalse(screenRecordingActive(parsed.screenRecording, null))
    }

    @Test
    fun `the proper name wins over generic and the override over both`() {
        assertEquals("Mine", hardwareTitle("Mine", "Real CPU", "CPU"))
        assertEquals("Real CPU", hardwareTitle(null, "Real CPU", "CPU"))
        assertEquals("CPU", hardwareTitle(null, null, "CPU"))
        assertEquals("GPU", hardwareTitle(null, "  ", "GPU"))
        // Samples are clearly samples, never his hardware.
        val sample = editorSampleState(null)
        assertEquals("Sample CPU", sample.cpuName)
        assertEquals("Sample GPU", sample.gpu?.adapterName)
    }

    @Test
    fun `focus assist names each of its three modes`() {
        val focus = WindowsControls.byId("focus-assist")!!
        fun display(active: Boolean, detail: String) = windowsControlDisplay(
            focus,
            listOf(WindowsControlState("focus-assist", true, active, detail)),
            current = true,
        )
        assertEquals("Off", display(false, "Off").subtitle)
        assertFalse(display(false, "Off").active)
        assertEquals("Priority only", display(true, "Priority only").subtitle)
        assertTrue(display(true, "Priority only").active)
        assertEquals("Alarms only", display(true, "Alarms only").subtitle)
        assertTrue(display(true, "Alarms only").active)
        // A renamed subtitle never replaces the mode.
        assertEquals(
            "Alarms only",
            windowsControlDisplay(
                focus,
                listOf(WindowsControlState("focus-assist", true, true, "Alarms only")),
                current = true,
                subtitleOverride = "Quiet",
            ).subtitle,
        )
    }

    @Test
    fun `phone rendered bounds reflect an absolute box past the old ceiling`() {
        // 48 cells on an 8-cell tile is about six tile widths.
        val bounds = renderedElement("graph", 0f, 0f, 2400, 300, 400, 300)!!
        assertEquals(6000, bounds.width)
        assertEquals(1000, bounds.height)
        assertEquals(8000, renderedElement("graph", 0f, 0f, 99999, 1, 400, 300)!!.width)
    }

    @Test
    fun `the agent mode is reported only when the agent said`() {
        assertEquals(
            true,
            JsonParsing.parseState(base.dropLast(1) + ""","agentAdmin":true}""").agentAdmin,
        )
        assertEquals(
            false,
            JsonParsing.parseState(base.dropLast(1) + ""","agentAdmin":false}""").agentAdmin,
        )
        // Older, null and any other shape are unknown, never non-admin.
        assertNull(JsonParsing.parseState(base).agentAdmin)
        for (raw in listOf("null", "\"admin\"", "1")) {
            assertNull(
                JsonParsing.parseState(
                    base.dropLast(1) + ""","agentAdmin":$raw}""",
                ).agentAdmin,
            )
        }
        assertEquals("Admin", agentModeText(true))
        assertEquals("Non-admin", agentModeText(false))
        assertNull(agentModeText(null))
    }

    @Test
    fun `network sort exists only when the pc ranked it`() {
        fun rankings(network: String?): String = base.dropLast(1) + """,
            "agentAdmin":true,
            "processRankings":{
              "cpu":[{"name":"chrome","cpuPercent":10.0,"memoryBytes":1000}],
              "ram":[{"name":"Code","cpuPercent":5.0,"memoryBytes":2000}]
              ${network?.let { ""","network":$it""" } ?: ""}}}"""
        val ranked = JsonParsing.parseState(
            rankings(
                """[{"name":"chrome","cpuPercent":10.0,"memoryBytes":1000,
                     "networkDownBytesPerSecond":1500000.0,
                     "networkUpBytesPerSecond":125000.0},
                    {"name":"game","cpuPercent":20.0,"memoryBytes":2000,
                     "networkDownBytesPerSecond":null,
                     "networkUpBytesPerSecond":250000.0}]""",
            ),
        )
        // No GPU ranking in this report, so no GPU chip either: each
        // metric stands on its own.
        assertEquals(
            listOf(ProcessSort.CPU, ProcessSort.RAM, ProcessSort.NETWORK),
            availableProcessSorts(ranked.processRankings),
        )
        assertEquals("NET", processSortLabel(ProcessSort.NETWORK))
        val rows = processesForSort(
            ranked.processes, ranked.processRankings, ProcessSort.NETWORK,
        )
        assertEquals(listOf("chrome", "game"), rows.map { it.name })
        assertEquals(1_500_000.0, rows[0].networkDownBytesPerSecond!!, 0.001)
        assertNull(rows[1].networkDownBytesPerSecond)
        assertEquals(
            "↓12.0 ↑1.00 Mb/s",
            formatProcessNetwork(
                rows[0].networkDownBytesPerSecond, rows[0].networkUpBytesPerSecond,
            ),
        )
        assertEquals("↓— ↑2.00 Mb/s", formatProcessNetwork(null, 250_000.0))
        assertEquals("—", formatProcessNetwork(null, null))
        // The stored choice survives, and falls back showing only.
        assertEquals(ProcessSort.NETWORK, processSortFromStored("NETWORK"))
        assertEquals(
            ProcessSort.CPU,
            effectiveProcessSort(
                ProcessSort.NETWORK,
                JsonParsing.parseState(rankings(null)).processRankings,
            ),
        )
        // Empty can rank; absent, null and malformed cannot, and a bad
        // network list never costs CPU and RAM beside it.
        assertTrue(
            ProcessSort.NETWORK in
                availableProcessSorts(JsonParsing.parseState(rankings("[]")).processRankings),
        )
        for (raw in listOf(null, "null", "\"lots\"", """[{"name":"x"}]""")) {
            val parsed = JsonParsing.parseState(rankings(raw))
            assertEquals(
                "$raw",
                listOf(ProcessSort.CPU, ProcessSort.RAM),
                availableProcessSorts(parsed.processRankings),
            )
            assertEquals(listOf("chrome"), parsed.processRankings!!.cpu.map { it.name })
        }
        // An insane rate is no rate, not a bar past the connection.
        val insane = JsonParsing.parseState(
            rankings(
                """[{"name":"x","cpuPercent":1.0,"memoryBytes":1,
                     "networkDownBytesPerSecond":-5.0,
                     "networkUpBytesPerSecond":"fast"}]""",
            ),
        )
        assertNull(insane.processRankings!!.network!![0].networkDownBytesPerSecond)
        assertNull(insane.processRankings!!.network!![0].networkUpBytesPerSecond)
    }
}
