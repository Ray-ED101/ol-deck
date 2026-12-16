package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.decodePanelLayoutsStrict
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.data.encodePanelLayoutsJson
import com.rayed.deck.model.AppAudioSession
import com.rayed.deck.model.AppAudioState
import com.rayed.deck.model.GpuState
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.VolumeCoalescer
import com.rayed.deck.net.appVolumeBody
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.TileLimits
import com.rayed.deck.util.availableProcessSorts
import com.rayed.deck.util.builtInCatalogueDetail
import com.rayed.deck.util.builtInCatalogueLabel
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.defaultTileSize
import com.rayed.deck.util.effectiveProcessSort
import com.rayed.deck.util.expiredPendingAppAudio
import com.rayed.deck.util.gpuDetailText
import com.rayed.deck.util.gpuVram
import com.rayed.deck.util.gpuUnavailableText
import com.rayed.deck.util.gpuUtilization
import com.rayed.deck.util.pendingAppAudioAfterMuteFailure
import com.rayed.deck.util.pendingAppAudioWithLevel
import com.rayed.deck.util.pendingAppAudioWithMuteTap
import com.rayed.deck.util.processesForSort
import com.rayed.deck.util.reconciledPendingAppAudio
import com.rayed.deck.util.shownAppAudio
import com.rayed.deck.util.statLabel
import com.rayed.deck.util.statStyles
import com.rayed.deck.util.tileLimits
import com.rayed.deck.util.validPageLayout
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

/**
 * The v0.7 half of the panel: GPU and per-app volume at the boundary,
 * in the layout, in the process rankings and under a finger, with an
 * older agent degrading to honest unavailable cards throughout.
 */
class GpuAndAppVolumeTests {

    private fun stateWith(extra: String = ""): String = """
        {
          "hostName": "DESK-PC",
          "uptimeSeconds": 23040,
          "cpuPercent": 34.5,
          "cpuHistory": [10.0, 20.0, 34.5],
          "memory": {"totalBytes": 17179869184, "usedBytes": 10522669875},
          "network": {
            "downBytesPerSecond": 6000000.0,
            "upBytesPerSecond": 1200000.0,
            "historyDownBytesPerSecond": [100.0, 6000000.0]
          },
          "disks": [],
          "processes": [{"name": "chrome", "cpuPercent": 12.0,
                         "memoryBytes": 900000000, "gpuPercent": 7.5}],
          "volume": {"available": true, "level": 64, "muted": false},
          "media": {"available": false, "title": null, "artist": null,
                    "isPlaying": false},
          "actions": []$extra
        }
    """.trimIndent()

    private val gpuJson = """
        {"available": true, "adapterName": "GeForce RTX 4060",
         "utilizationPercent": 82.5, "history": [10.0, 40.0, 82.5],
         "engineName": "3D",
         "dedicatedUsedBytes": 3435973836, "dedicatedTotalBytes": 8589934592,
         "sharedUsedBytes": 536870912, "sharedTotalBytes": 17179869184}
    """.trimIndent()

    private val audioJson = """
        {"available": true, "deviceName": "Speakers",
         "sessions": [
           {"id": "spotify-1", "name": "Spotify", "level": 40,
            "muted": false, "active": true},
           {"id": "chrome-2", "name": "Chrome", "level": 100,
            "muted": true, "active": false}]}
    """.trimIndent()

    @Test
    fun `an older agent has no gpu and no mixer never invented ones`() {
        val parsed = JsonParsing.parseState(
            stateWith().replace(", \"gpuPercent\": 7.5", ""),
        )
        assertNull(parsed.gpu)
        assertNull(parsed.appAudio)
        assertNull(parsed.processes.single().gpuPercent)
        assertNull(gpuUtilization(parsed.gpu))
        assertTrue("agent" in gpuUnavailableText(parsed.gpu))
    }

    @Test
    fun `the gpu and the mixer parse as reported`() {
        val parsed = JsonParsing.parseState(
            stateWith(""", "gpu": $gpuJson, "appAudio": $audioJson"""),
        )
        val gpu = parsed.gpu!!
        assertTrue(gpu.available)
        assertEquals("GeForce RTX 4060", gpu.adapterName)
        assertEquals(82.5, gpu.utilizationPercent!!, 0.001)
        assertEquals(listOf(10.0, 40.0, 82.5), gpu.history)
        assertEquals("3D", gpu.engineName)
        assertEquals(3435973836L, gpu.dedicatedUsedBytes)
        assertEquals(8589934592L, gpu.dedicatedTotalBytes)
        assertEquals(536870912L, gpu.sharedUsedBytes)
        assertEquals(17179869184L, gpu.sharedTotalBytes)
        assertEquals(7.5, parsed.processes.single().gpuPercent!!, 0.001)

        val audio = parsed.appAudio!!
        assertTrue(audio.available)
        assertEquals("Speakers", audio.deviceName)
        assertEquals(
            listOf(
                AppAudioSession("spotify-1", "Spotify", 40, muted = false, active = true),
                AppAudioSession("chrome-2", "Chrome", 100, muted = true, active = false),
            ),
            audio.sessions,
        )
        // The master volume is exactly where it always was.
        assertEquals(64, parsed.volume.level)
    }

    @Test
    fun `nullable gpu fields stand alone and unavailable is honest`() {
        val bare = JsonParsing.parseState(
            stateWith(
                """, "gpu": {"available": true, "adapterName": null,
                   "utilizationPercent": 12.0, "history": [12.0],
                   "engineName": null, "dedicatedUsedBytes": null,
                   "dedicatedTotalBytes": null, "sharedUsedBytes": null,
                   "sharedTotalBytes": null}""",
            ),
        ).gpu!!
        assertEquals(12.0, gpuUtilization(bare)!!, 0.001)
        assertNull(gpuDetailText(bare))
        assertNull(gpuVram(bare))

        val unavailable = JsonParsing.parseState(
            stateWith(""", "gpu": {"available": false, "history": []}"""),
        ).gpu
        assertFalse(unavailable!!.available)
        assertNull(gpuUtilization(unavailable))
        assertEquals("No GPU data", gpuUnavailableText(unavailable))

        // Available with no level is no measurement, never 0%.
        val noLevel = JsonParsing.parseState(
            stateWith(
                """, "gpu": {"available": true, "utilizationPercent": null,
                   "history": []}""",
            ),
        ).gpu
        assertNull(gpuUtilization(noLevel))
        assertEquals("Level not reported", gpuUnavailableText(noLevel))

        val quiet = JsonParsing.parseState(
            stateWith(""", "appAudio": {"available": true, "sessions": []}"""),
        ).appAudio!!
        assertTrue(quiet.available)
        assertTrue(quiet.sessions.isEmpty())
        val noDevice = JsonParsing.parseState(
            stateWith(""", "appAudio": {"available": false, "sessions": []}"""),
        ).appAudio!!
        assertFalse(noDevice.available)
    }

    @Test
    fun `a malformed gpu or mixer block is unavailable never a crash`() {
        listOf(
            "null",
            "\"fast\"",
            """{"history": []}""",
            """{"available": "yes", "history": []}""",
            """{"available": true}""",
            """{"available": true, "history": "lots"}""",
            """{"available": true, "history": [1.0, "2"]}""",
            """{"available": true, "history": [1.0, null]}""",
        ).forEach { raw ->
            assertNull(raw, JsonParsing.parseState(stateWith(""", "gpu": $raw""")).gpu)
        }
        listOf(
            "null",
            "\"loud\"",
            """{"sessions": []}""",
            """{"available": 1, "sessions": []}""",
            """{"available": true}""",
            """{"available": true, "sessions": {}}""",
        ).forEach { raw ->
            assertNull(
                raw,
                JsonParsing.parseState(stateWith(""", "appAudio": $raw""")).appAudio,
            )
        }
    }

    @Test
    fun `gpu numbers names and history are bounded at the boundary`() {
        val history = (0..129).joinToString(",")
        val gpu = JsonParsing.parseState(
            stateWith(
                """, "gpu": {"available": true,
                   "adapterName": "${"A".repeat(200)}",
                   "utilizationPercent": 140.0, "history": [$history],
                   "engineName": "  3D  ",
                   "dedicatedUsedBytes": 999, "dedicatedTotalBytes": 10,
                   "sharedUsedBytes": -5, "sharedTotalBytes": 17179869184}""",
            ),
        ).gpu!!
        assertEquals(100.0, gpu.utilizationPercent!!, 0.001)
        // The newest 120 points, held to the scale.
        assertEquals(120, gpu.history.size)
        assertEquals(10.0, gpu.history.first(), 0.001)
        assertEquals(100.0, gpu.history.last(), 0.001)
        assertEquals(120, gpu.adapterName!!.length)
        assertEquals("3D", gpu.engineName)
        // Used past its total costs the pair; a negative used costs
        // only itself, and the real total stays.
        assertNull(gpu.dedicatedUsedBytes)
        assertNull(gpu.dedicatedTotalBytes)
        assertNull(gpu.sharedUsedBytes)
        assertEquals(17179869184L, gpu.sharedTotalBytes)
        assertNull(gpuVram(gpu))

        // A level in the wrong shape is no level, not a guessed one.
        val wrong = JsonParsing.parseState(
            stateWith(
                """, "gpu": {"available": true, "utilizationPercent": "82",
                   "history": []}""",
            ),
        ).gpu
        assertNull(gpuUtilization(wrong))
    }

    @Test
    fun `one bad session costs only itself and the list is bounded`() {
        val audio = JsonParsing.parseState(
            stateWith(
                """, "appAudio": {"available": true, "deviceName": "  Speakers  ",
                   "sessions": [
                     {"id": "a", "name": "Spotify", "level": 140,
                      "muted": false, "active": true},
                     {"id": "a", "name": "Again", "level": 1,
                      "muted": false, "active": true},
                     {"id": "", "name": "No id", "level": 1,
                      "muted": false, "active": true},
                     {"id": "b", "name": "", "level": 1,
                      "muted": false, "active": true},
                     {"id": "c", "name": "String level", "level": "40",
                      "muted": false, "active": true},
                     {"id": "d", "name": "No booleans", "level": 40},
                     "junk",
                     {"id": "e", "name": "Chrome", "level": -3,
                      "muted": true, "active": false}]}""",
            ),
        ).appAudio!!
        assertEquals("Speakers", audio.deviceName)
        assertEquals(listOf("a", "e"), audio.sessions.map { it.id })
        assertEquals(listOf(100, 0), audio.sessions.map { it.level })

        val many = (0 until 70).joinToString(",") { index ->
            """{"id": "s$index", "name": "App $index", "level": 50,
                "muted": false, "active": false}"""
        }
        val bounded = JsonParsing.parseState(
            stateWith(""", "appAudio": {"available": true, "sessions": [$many]}"""),
        ).appAudio!!
        assertEquals(64, bounded.sessions.size)
    }

    @Test
    fun `the gpu lines name only what arrived`() {
        val gpu = GpuState(
            available = true,
            adapterName = "GeForce RTX 4060",
            utilizationPercent = 82.5,
            engineName = "3D",
            dedicatedUsedBytes = 3435973836L,
            dedicatedTotalBytes = 8589934592L,
            sharedUsedBytes = 536870912L,
            sharedTotalBytes = 17179869184L,
        )
        assertEquals("GeForce RTX 4060 · 3D", gpuDetailText(gpu))
        assertEquals("GeForce RTX 4060", gpuDetailText(gpu.copy(engineName = null)))
        // VRAM is a bar with its percentage, like RAM's; shared memory
        // is not drawn, and no sane total is no bar at all.
        assertEquals(0.4f, gpuVram(gpu)!!.fraction, 0.001f)
        assertEquals(40.0, gpuVram(gpu)!!.percent, 0.001)
        assertNull(gpuVram(gpu.copy(dedicatedTotalBytes = null)))
        assertNull(gpuVram(gpu.copy(dedicatedUsedBytes = null)))
        assertNull(
            gpuVram(
                gpu.copy(
                    dedicatedUsedBytes = 9L,
                    dedicatedTotalBytes = 8L,
                ),
            ),
        )
    }

    private fun rankings(gpu: String?): String {
        val row = { name: String, extra: String ->
            """{"name": "$name", "cpuPercent": 5.0, "memoryBytes": 1000$extra}"""
        }
        val gpuField = gpu?.let { """, "gpu": $it""" }.orEmpty()
        return stateWith(
            """, "processRankings": {"cpu": [${row("chrome", "")}],
               "ram": [${row("Code", "")}]$gpuField}""",
        )
    }

    @Test
    fun `gpu sort exists only when the pc ranked it`() {
        val ranked = JsonParsing.parseState(
            rankings(
                """[{"name": "game", "cpuPercent": 20.0, "memoryBytes": 2000,
                     "gpuPercent": 91.25},
                    {"name": "dwm", "cpuPercent": 2.0, "memoryBytes": 500,
                     "gpuPercent": null}]""",
            ),
        )
        assertEquals(
            listOf(ProcessSort.CPU, ProcessSort.RAM, ProcessSort.GPU),
            availableProcessSorts(ranked.processRankings),
        )
        val rows = processesForSort(
            ranked.processes,
            ranked.processRankings,
            ProcessSort.GPU,
        )
        // The PC's own ranking and figures, a missing one left missing.
        assertEquals(listOf("game", "dwm"), rows.map { it.name })
        assertEquals(91.25, rows[0].gpuPercent!!, 0.001)
        assertNull(rows[1].gpuPercent)
        // CPU and RAM are exactly what they were.
        assertEquals(
            listOf("chrome"),
            processesForSort(ranked.processes, ranked.processRankings, ProcessSort.CPU)
                .map { it.name },
        )
        assertEquals(
            listOf("Code"),
            processesForSort(ranked.processes, ranked.processRankings, ProcessSort.RAM)
                .map { it.name },
        )

        // An empty ranking is a PC that can rank, with nothing using it.
        val empty = JsonParsing.parseState(rankings("[]"))
        assertTrue(ProcessSort.GPU in availableProcessSorts(empty.processRankings))

        // Absent, null and malformed are no GPU option, and a malformed
        // GPU list never costs the CPU and RAM rankings beside it.
        listOf(null, "null", "\"lots\"", """[{"name": "x"}]""").forEach { raw ->
            val parsed = JsonParsing.parseState(rankings(raw))
            assertEquals(
                "$raw",
                listOf(ProcessSort.CPU, ProcessSort.RAM),
                availableProcessSorts(parsed.processRankings),
            )
            assertEquals(listOf("chrome"), parsed.processRankings!!.cpu.map { it.name })
        }
    }

    @Test
    fun `a gpu choice falls back showing only and returns with the ranking`() {
        val chosen = ProcessSort.GPU
        val without = JsonParsing.parseState(rankings(null)).processRankings
        assertEquals(ProcessSort.CPU, effectiveProcessSort(chosen, without))
        assertEquals(ProcessSort.CPU, effectiveProcessSort(chosen, null))
        // The choice itself was never rewritten, so the ranking coming
        // back is the whole repair.
        val with = JsonParsing.parseState(rankings("[]")).processRankings
        assertEquals(ProcessSort.GPU, effectiveProcessSort(chosen, with))
    }

    @Test
    fun `the new cards keep the shared contract and the shipped pages`() {
        assertEquals(TileLimits(10, 8, 48, 24), tileLimits(TileKind.GPU))
        assertEquals(TileLimits(14, 10, 48, 24), tileLimits(TileKind.APP_VOLUME))
        assertEquals(16 to 11, defaultTileSize(TileKind.GPU))
        assertEquals(20 to 13, defaultTileSize(TileKind.APP_VOLUME))
        assertEquals("GPU · graph + VRAM bar", builtInCatalogueLabel(TileKind.GPU))
        assertEquals("Graphics", builtInCatalogueDetail(TileKind.GPU))
        assertEquals("App volume · mixer", builtInCatalogueLabel(TileKind.APP_VOLUME))
        assertEquals("Per-app mixer", builtInCatalogueDetail(TileKind.APP_VOLUME))
        assertEquals("GPU", statLabel(StatMetric.GPU))
        assertEquals(
            listOf(StatStyle.NUMBER, StatStyle.METER, StatStyle.GRAPH),
            statStyles(StatMetric.GPU),
        )
        // Nobody's shipped page gains a card they did not add.
        val defaults = defaultPanelLayouts()
        PanelPage.entries.forEach { page ->
            val kinds = defaults.page(page).tiles.map { it.kind }
            assertFalse("$page", TileKind.GPU in kinds)
            assertFalse("$page", TileKind.APP_VOLUME in kinds)
        }
        // Outside the limits is refused, like every other kind.
        assertNull(
            validPageLayout(listOf(PanelTile("g", TileKind.GPU, GridRect(0, 0, 9, 8)))),
        )
        assertNull(
            validPageLayout(
                listOf(PanelTile("a", TileKind.APP_VOLUME, GridRect(0, 0, 14, 9))),
            ),
        )
    }

    @Test
    fun `duplicates and a gpu stat survive storage and sync whole`() {
        val defaults = defaultPanelLayouts()
        val page = PageLayout(
            listOf(
                PanelTile(
                    "gpu.one",
                    TileKind.GPU,
                    GridRect(0, 0, 16, 11),
                    TileConfig(titleOverride = "Graphics", subtitleOverride = "The 4060"),
                ),
                PanelTile("gpu.two", TileKind.GPU, GridRect(16, 0, 10, 8)),
                PanelTile(
                    "mix.one",
                    TileKind.APP_VOLUME,
                    GridRect(0, 11, 20, 13),
                    TileConfig(subtitleOverride = "Desk"),
                ),
                PanelTile("mix.two", TileKind.APP_VOLUME, GridRect(20, 11, 14, 10)),
                PanelTile(
                    "stat.gpu",
                    TileKind.STAT,
                    GridRect(34, 0, 11, 11),
                    TileConfig(stat = StatMetric.GPU, style = StatStyle.GRAPH),
                ),
            ),
        )
        assertEquals(page, validPageLayout(page.tiles))
        PanelPage.entries.forEach { panelPage ->
            val layouts = defaults.withPage(panelPage, page)
            assertEquals(
                "$panelPage storage",
                layouts,
                decodePanelLayouts(encodePanelLayouts(layouts), defaults),
            )
            assertEquals(
                "$panelPage strict",
                layouts,
                decodePanelLayoutsStrict(encodePanelLayoutsJson(layouts)),
            )
            val config = PanelConfig("Rayed", layouts, PanelSettings())
            assertEquals(
                "$panelPage synced",
                config,
                decodePanelConfig(encodePanelConfig(config)),
            )
        }
        // Independent instances: one card's renamed text is its own.
        assertEquals("Graphics", page.tile("gpu.one")?.config?.titleOverride)
        assertNull(page.tile("gpu.two")?.config?.titleOverride)
        val encoded = encodePanelLayouts(defaults.withPage(PanelPage.HOME, page))
        listOf("\"kind\":\"GPU\"", "\"kind\":\"APP_VOLUME\"", "\"stat\":\"GPU\"")
            .forEach { assertTrue(it, it in encoded) }
    }

    @Test
    fun `an unknown kind metric or style is refused whole never dropped`() {
        val defaults = defaultPanelLayouts()
        val page = PageLayout(
            listOf(
                PanelTile("gpu", TileKind.GPU, GridRect(0, 0, 16, 11)),
                PanelTile(
                    "stat",
                    TileKind.STAT,
                    GridRect(16, 0, 11, 11),
                    TileConfig(stat = StatMetric.GPU, style = StatStyle.METER),
                ),
            ),
        )
        val layouts = defaults.withPage(PanelPage.HOME, page)
        // A future kind, a future metric on a stat, the same metric
        // smuggled onto a card that has none, and a future style: the
        // synced document is refused whole every time, and storage
        // falls back that page whole rather than keeping the rest.
        val corruptions = listOf<(JSONArray) -> Unit>(
            { it.getJSONObject(0).put("kind", "TEMPERATURES") },
            { it.getJSONObject(1).put("stat", "TEMPERATURE") },
            { it.getJSONObject(0).put("stat", "TEMPERATURE") },
            { it.getJSONObject(1).put("style", "DIAL") },
            { it.getJSONObject(1).put("stat", 7) },
        )
        corruptions.forEach { corrupt ->
            val root = encodePanelLayoutsJson(layouts)
            corrupt(root.getJSONObject("pages").getJSONArray("home"))
            assertNull(decodePanelLayoutsStrict(root))
            val stored = decodePanelLayouts(root.toString(), defaults)
            assertEquals(defaults.home, stored.home)
            assertEquals(defaults.system, stored.system)
            val document = encodePanelConfig(PanelConfig("Rayed", layouts, PanelSettings()))
            document.put("layout", root)
            assertNull(decodePanelConfig(document))
        }
    }

    private val spotify = AppAudioSession("a", "Spotify", 40, muted = false, active = true)
    private val chrome = AppAudioSession("b", "Chrome", 100, muted = false, active = false)
    private val mixer = AppAudioState(true, "Speakers", listOf(spotify, chrome))

    @Test
    fun `a dragged level outvotes stale polls and the pc wins in the end`() {
        val pending = pendingAppAudioWithLevel(emptyMap(), "a", 75, nowMs = 1_000)
        // A stale poll inside the grace changes nothing, on any card:
        // the shown report is the one map every duplicate reads.
        val stale = reconciledPendingAppAudio(pending, mixer, 2_000, emptySet())
        assertEquals(75, shownAppAudio(mixer, stale)!!.sessions[0].level)
        assertEquals(100, shownAppAudio(mixer, stale)!!.sessions[1].level)
        // Held still past the grace, the finger still stands.
        assertEquals(
            pending,
            reconciledPendingAppAudio(pending, mixer, 60_000, setOf("a")),
        )
        assertEquals(pending, expiredPendingAppAudio(pending, 60_000, setOf("a")))
        // Caught up, or the grace run out, and the PC is the truth.
        val caughtUp = mixer.copy(sessions = listOf(spotify.copy(level = 75), chrome))
        assertTrue(reconciledPendingAppAudio(pending, caughtUp, 2_000, emptySet()).isEmpty())
        assertTrue(reconciledPendingAppAudio(pending, mixer, 4_000, emptySet()).isEmpty())
        assertTrue(expiredPendingAppAudio(pending, 4_000, emptySet()).isEmpty())
        // A session that ended, an unavailable mixer and an older agent
        // take the pending change with them.
        assertTrue(
            reconciledPendingAppAudio(
                pending,
                mixer.copy(sessions = listOf(chrome)),
                2_000,
                emptySet(),
            ).isEmpty(),
        )
        assertTrue(
            reconciledPendingAppAudio(pending, mixer.copy(available = false), 2_000, emptySet())
                .isEmpty(),
        )
        assertTrue(reconciledPendingAppAudio(pending, null, 2_000, emptySet()).isEmpty())
    }

    @Test
    fun `a mute and a drag on one session never keep each other alive`() {
        var pending = pendingAppAudioWithLevel(emptyMap(), "a", 75, nowMs = 1_000)
        pending = pendingAppAudioWithMuteTap(pending, "a", displayedMuted = false, 1_100, 1)
        val shown = shownAppAudio(mixer, pending)!!.sessions[0]
        assertEquals(75, shown.level)
        assertTrue(shown.muted)
        // The PC reports the mute but not yet the level: only the level
        // is still pending.
        val muteArrived = mixer.copy(sessions = listOf(spotify.copy(muted = true), chrome))
        val kept = reconciledPendingAppAudio(pending, muteArrived, 2_000, emptySet())
        assertEquals(75, kept["a"]?.level?.level)
        assertNull(kept["a"]?.muted)
        // A refused mute reverts its own tap only, never the drag and
        // never a newer tap.
        val newer = pendingAppAudioWithMuteTap(pending, "a", displayedMuted = true, 1_200, 2)
        assertEquals(newer, pendingAppAudioAfterMuteFailure(newer, "a", sequence = 1))
        val reverted = pendingAppAudioAfterMuteFailure(newer, "a", sequence = 2)
        assertNull(reverted["a"]?.muted)
        assertEquals(75, reverted["a"]?.level?.level)
    }

    @Test
    fun `the app volume body carries the id and one change`() {
        val level = JSONObject(appVolumeBody("spotify-1", level = 140, muted = null))
        assertEquals("spotify-1", level.getString("id"))
        assertEquals(100, level.getInt("level"))
        assertFalse(level.has("muted"))
        val mute = JSONObject(appVolumeBody("spotify-1", level = null, muted = true))
        assertTrue(mute.getBoolean("muted"))
        assertFalse(mute.has("level"))
        try {
            appVolumeBody("spotify-1", level = null, muted = null)
            fail("an empty change was built")
        } catch (expected: IllegalArgumentException) {
            // At least one of the two, always.
        }
    }

    @Test
    fun `only the pcs own ok is an app volume success`() {
        val update = JsonParsing.parseAppVolumeUpdate(
            """{"ok": true, "id": "spotify-1", "level": 75, "muted": false}""",
        )
        assertEquals("spotify-1", update.id)
        assertEquals(75, update.level)
        assertFalse(update.muted)
        listOf(
            """{"ok": false, "id": "a", "level": 1, "muted": false}""",
            """{"ok": true, "level": 1, "muted": false}""",
            """{"ok": true, "id": "a", "level": "1", "muted": false}""",
            """{"ok": true, "id": "a", "level": 1}""",
            "junk",
        ).forEach { raw ->
            try {
                JsonParsing.parseAppVolumeUpdate(raw)
                fail(raw)
            } catch (expected: AgentException) {
                // Not a success this phone will dress up.
            }
        }
    }

    @Test
    fun `sessions coalesce apart and each final level is sent last`() {
        val first = VolumeCoalescer()
        val second = VolumeCoalescer()
        assertEquals(10, first.offer(10))
        // One app in flight never queues another behind it.
        assertEquals(90, second.offer(90))
        assertNull(first.offer(20))
        assertNull(first.offer(30))
        assertEquals(30, first.complete(10))
        assertNull(first.complete(30))
        assertNull(second.complete(90))
    }
}
