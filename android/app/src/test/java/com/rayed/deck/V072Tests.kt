package com.rayed.deck

import com.rayed.deck.net.JsonParsing
import com.rayed.deck.util.FaderGesture
import com.rayed.deck.util.Format
import com.rayed.deck.util.editorSampleState
import com.rayed.deck.util.editorSampleWithDrive
import com.rayed.deck.util.faderGesture
import com.rayed.deck.util.gpuUnavailableText
import com.rayed.deck.util.gpuUtilization
import com.rayed.deck.util.gpuVram
import com.rayed.deck.util.graphHistory
import com.rayed.deck.util.graphY
import com.rayed.deck.util.mixerPage
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * v0.7.2: CPU/GPU visibility from the wire to the display model, the
 * editors' static sample, and the mixer's paging and fader rules.
 */
class V072Tests {

    /**
     * A realistic v0.7 agent state, field for field as Dtos.cs
     * serializes it (camelCase): this is the contract the phone is
     * held to, so a rename on either side fails here first.
     */
    private fun agentState(
        cpu: String = "\"cpuPercent\": 42.4, \"cpuHistory\": [20.0, 35.5, 42.4],",
        gpu: String = """
            {"available": true, "adapterName": "Graphics",
             "utilizationPercent": 57.0, "history": [30.0, 57.0],
             "engineName": "3D", "dedicatedUsedBytes": 4294967296,
             "dedicatedTotalBytes": 8589934592, "sharedUsedBytes": null,
             "sharedTotalBytes": null, "temperatureCelsius": 62.0}
        """.trimIndent(),
    ): String = """
        {
          "hostName": "DESK-PC", "uptimeSeconds": 26460,
          $cpu
          "memory": {"totalBytes": 17179869184, "usedBytes": 10737418240},
          "network": {"downBytesPerSecond": 6250000.0,
                      "upBytesPerSecond": 1250000.0,
                      "historyDownBytesPerSecond": [100.0, 6250000.0],
                      "pingMs": 12},
          "disks": [{"name": "C:", "label": "", "totalBytes": 512110190592,
                     "freeBytes": 198000000000}],
          "processes": [{"name": "chrome", "cpuPercent": 12.0,
                         "memoryBytes": 900000000, "gpuPercent": 7.5}],
          "volume": {"available": true, "level": 64, "muted": false,
                     "deviceName": "Speakers"},
          "media": {"available": false, "title": null, "artist": null,
                    "isPlaying": false, "artworkId": null,
                    "positionMs": null, "durationMs": null, "canSeek": false},
          "actions": [{"id": "chrome", "available": true}],
          "processRankings": null, "mediaSessions": null,
          "gpu": $gpu,
          "appAudio": {"available": true, "deviceName": "Speakers",
                       "sessions": []},
          "cpuTemperatureCelsius": null
        }
    """.trimIndent()

    @Test
    fun `realistic agent state carries cpu and gpu to the display model`() {
        val parsed = JsonParsing.parseState(agentState())
        assertEquals(42.4, parsed.cpuPercent, 0.001)
        assertEquals(listOf(20.0, 35.5, 42.4), parsed.cpuHistory)
        assertEquals("42", Format.percent(parsed.cpuPercent))
        assertEquals(57.0, gpuUtilization(parsed.gpu)!!, 0.001)
        assertEquals(listOf(30.0, 57.0), parsed.gpu!!.history)
        assertEquals(62.0, parsed.gpu!!.temperatureCelsius!!, 0.001)
        val vram = gpuVram(parsed.gpu!!)
        assertNotNull(vram)
        assertEquals(50.0, vram!!.percent, 0.1)
        assertNull(parsed.cpuTemperatureCelsius)
    }

    @Test
    fun `cpu percent shows with an empty or single point history`() {
        val empty = JsonParsing.parseState(
            agentState(cpu = "\"cpuPercent\": 42.4, \"cpuHistory\": [],"),
        )
        assertEquals("42", Format.percent(empty.cpuPercent))
        // The graph draws the one real current reading, not a blank.
        assertEquals(listOf(42.4), graphHistory(empty.cpuHistory, empty.cpuPercent))
        val one = JsonParsing.parseState(
            agentState(cpu = "\"cpuPercent\": 9.0, \"cpuHistory\": [9.0],"),
        )
        assertEquals(listOf(9.0), graphHistory(one.cpuHistory, one.cpuPercent))
        // No reading at all invents nothing.
        assertTrue(graphHistory(emptyList(), null).isEmpty())
        // An integer on the wire is still a number.
        val whole = JsonParsing.parseState(
            agentState(cpu = "\"cpuPercent\": 42, \"cpuHistory\": [0, 42],"),
        )
        assertEquals(42.0, whole.cpuPercent, 0.001)
        assertEquals(listOf(0.0, 42.0), whole.cpuHistory)
    }

    @Test
    fun `a graph line at zero or a hundred is inside the canvas`() {
        val height = 80f
        val inset = 2.5f
        assertTrue(graphY(0.0, 100.0, height, inset) < height)
        assertTrue(graphY(0.0, 100.0, height, inset) > height / 2f)
        assertTrue(graphY(100.0, 100.0, height, inset) > 0f)
        assertEquals(height / 2f, graphY(50.0, 100.0, height, inset), 0.01f)
        // Out-of-range and a tiny canvas stay inside too.
        assertTrue(graphY(400.0, 100.0, height, inset) >= inset)
        assertTrue(graphY(0.0, 100.0, 3f, inset) <= 3f)
    }

    @Test
    fun `gpu unavailable is honest and a level without history still draws`() {
        val none = JsonParsing.parseState(
            agentState(
                gpu = """{"available": false, "adapterName": null,
                    "utilizationPercent": null, "history": [],
                    "engineName": null, "dedicatedUsedBytes": null,
                    "dedicatedTotalBytes": null, "sharedUsedBytes": null,
                    "sharedTotalBytes": null, "temperatureCelsius": null}""",
            ),
        )
        assertNull(gpuUtilization(none.gpu))
        assertEquals("No GPU data", gpuUnavailableText(none.gpu))
        val short = JsonParsing.parseState(
            agentState(
                gpu = """{"available": true, "adapterName": "Graphics",
                    "utilizationPercent": 57.0, "history": [],
                    "engineName": "3D", "dedicatedUsedBytes": 4294967296,
                    "dedicatedTotalBytes": 8589934592, "sharedUsedBytes": null,
                    "sharedTotalBytes": null, "temperatureCelsius": null}""",
            ),
        )
        assertEquals(
            listOf(57.0),
            graphHistory(short.gpu!!.history, gpuUtilization(short.gpu)),
        )
        assertNotNull(gpuVram(short.gpu!!))
    }

    @Test
    fun `the editor sample has every element's data even with no pc`() {
        val sample = editorSampleState(null)
        assertTrue(sample.cpuHistory.size >= 2)
        assertNotNull(sample.cpuTemperatureCelsius)
        assertNotNull(gpuUtilization(sample.gpu))
        assertNotNull(gpuVram(sample.gpu!!))
        assertTrue(sample.gpu!!.history.size >= 2)
        assertNotNull(sample.media.title)
        assertNotNull(sample.media.positionMs)
        assertNotNull(sample.media.durationMs)
        assertFalse(sample.media.isPlaying) // static
        assertTrue(sample.network.historyDownBytesPerSecond.size >= 2)
        assertNotNull(sample.network.pingMs)
        assertTrue(sample.processes.isNotEmpty())
        assertNotNull(sample.processRankings?.gpu)
        assertTrue(sample.appAudio!!.sessions.isNotEmpty())
        assertTrue(sample.volume.available)
        assertTrue(sample.disks.isNotEmpty())
        assertTrue(sample.actions.values.all { it })
        // A drive tile whose drive is away still gets its value/bar.
        val withDrive = editorSampleWithDrive(sample, "E:")
        assertTrue(withDrive.disks.any { it.name == "E:" })
        assertEquals(sample, editorSampleWithDrive(sample, "C:"))
        // Identity carries over; measurements do not.
        val real = JsonParsing.parseState(agentState())
        assertEquals("DESK-PC", editorSampleState(real).hostName)
        // Real drives first, padded with samples for row1..row4+more.
        assertEquals(real.disks, editorSampleState(real).disks.take(real.disks.size))
        assertEquals(5, editorSampleState(real).disks.size)
    }

    @Test
    fun `mixer pages hold whole channels and clamp to real pages`() {
        // Master is pinned and never pages; how many apps a page
        // holds, and how wide every channel is, is MixerPagingTests.
        val first = mixerPage(total = 7, perPage = 3, requested = 0)
        assertEquals(3, first.pageCount)
        assertEquals(0, first.start)
        assertEquals(3, first.endExclusive)
        assertFalse(first.canPrevious)
        assertTrue(first.canNext)

        val last = mixerPage(total = 7, perPage = 3, requested = 2)
        assertEquals(6, last.start)
        assertEquals(7, last.endExclusive)
        assertTrue(last.canPrevious)
        assertFalse(last.canNext)

        // Apps closing under a later page, and nonsense requests.
        assertEquals(0, mixerPage(total = 2, perPage = 3, requested = 5).page)
        assertEquals(2, mixerPage(total = 7, perPage = 3, requested = 99).page)
        assertEquals(0, mixerPage(total = 7, perPage = 3, requested = -2).page)
        val empty = mixerPage(total = 0, perPage = 3, requested = 4)
        assertEquals(1, empty.pageCount)
        assertFalse(empty.canNext)
        // Every app is on exactly one page.
        val seen = (0 until 3).flatMap { page ->
            val slice = mixerPage(7, 3, page)
            (slice.start until slice.endExclusive).toList()
        }
        assertEquals((0 until 7).toList(), seen)
    }

    @Test
    fun `a fader takes a tap or a vertical drag never a sideways brush`() {
        val slop = 18f
        assertEquals(FaderGesture.UNDECIDED, faderGesture(0f, 0f, slop))
        assertEquals(FaderGesture.UNDECIDED, faderGesture(10f, -12f, slop))
        assertEquals(FaderGesture.FADER, faderGesture(4f, -60f, slop))
        assertEquals(FaderGesture.FADER, faderGesture(-20f, 20f, slop))
        // The v0.7.1 failure: scrolling sideways across the faders.
        assertEquals(FaderGesture.IGNORED, faderGesture(-80f, 6f, slop))
        assertEquals(FaderGesture.IGNORED, faderGesture(80f, -30f, slop))
    }
}
