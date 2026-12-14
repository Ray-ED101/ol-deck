package com.rayed.deck

import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.agentErrorMessage
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The v0.3.1 fields, and a v0.3 agent that has never heard of them. */
class NewProtocolFieldsTests {

    private val state = """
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
          "disks": [{"name": "C:", "label": "Windows",
                     "totalBytes": 512110190592, "freeBytes": 195000000000}],
          "processes": [{"name": "chrome", "cpuPercent": 12.0, "memoryBytes": 900000000}],
          "volume": {"available": true, "level": 64, "muted": false},
          "media": {"available": true, "title": "A song", "artist": "Someone",
                    "isPlaying": true},
          "actions": [{"id": "chrome", "available": true},
                      {"id": "lock-pc", "available": true}]
        }
    """.trimIndent()

    @Test
    fun `an older agent degrades to no new fields at all`() {
        val parsed = JsonParsing.parseState(state)
        assertNull(parsed.network.pingMs)
        assertNull(parsed.volume.deviceName)
        assertNull(parsed.media.positionMs)
        assertNull(parsed.media.durationMs)
        assertFalse(parsed.media.canSeek)
        // And its silence on the new tiles is simply not available.
        listOf("brave", "edge", "photoshop", "notepad", "calculator", "sleep-pc", "display-off")
            .forEach { assertFalse(it, parsed.isAvailable(it)) }
        assertTrue(parsed.isAvailable("chrome"))
    }

    @Test
    fun `the new fields parse as reported`() {
        val parsed = JsonParsing.parseState(
            state
                .replace(
                    "\"historyDownBytesPerSecond\": [100.0, 6000000.0]",
                    "\"historyDownBytesPerSecond\": [100.0, 6000000.0], \"pingMs\": 12",
                )
                .replace(
                    "\"muted\": false}",
                    "\"muted\": false, \"deviceName\": \"Desk Speakers\"}",
                )
                .replace(
                    "\"isPlaying\": true}",
                    "\"isPlaying\": true, \"positionMs\": 30000, " +
                        "\"durationMs\": 180000, \"canSeek\": true}",
                )
                .replace(
                    "{\"id\": \"lock-pc\", \"available\": true}",
                    "{\"id\": \"lock-pc\", \"available\": true}, " +
                        "{\"id\": \"brave\", \"available\": true}, " +
                        "{\"id\": \"sleep-pc\", \"available\": false}",
                ),
        )
        assertEquals(12, parsed.network.pingMs)
        assertEquals("Desk Speakers", parsed.volume.deviceName)
        assertEquals(30_000L, parsed.media.positionMs)
        assertEquals(180_000L, parsed.media.durationMs)
        assertTrue(parsed.media.canSeek)
        assertTrue(parsed.isAvailable("brave"))
        assertFalse(parsed.isAvailable("sleep-pc"))
    }

    @Test
    fun `null and malformed new fields are not reported never a crash`() {
        fun parsed(ping: String, device: String, media: String) = JsonParsing.parseState(
            state
                .replace(
                    "\"historyDownBytesPerSecond\": [100.0, 6000000.0]",
                    "\"historyDownBytesPerSecond\": [100.0, 6000000.0], \"pingMs\": $ping",
                )
                .replace("\"muted\": false}", "\"muted\": false, \"deviceName\": $device}")
                .replace("\"isPlaying\": true}", "\"isPlaying\": true, $media}"),
        )
        val nulls = parsed(
            "null",
            "null",
            "\"positionMs\": null, \"durationMs\": null, \"canSeek\": false",
        )
        assertNull(nulls.network.pingMs)
        assertNull(nulls.volume.deviceName)
        assertNull(nulls.media.durationMs)

        val junk = parsed(
            "\"12\"",
            "123",
            "\"positionMs\": \"30\", \"durationMs\": 180000, \"canSeek\": \"yes\"",
        )
        assertNull(junk.network.pingMs)
        assertNull(junk.volume.deviceName)
        assertNull(junk.media.positionMs)
        assertFalse(junk.media.canSeek)

        // Out of range clamps or drops at the boundary, as ever.
        assertNull(parsed("-4", "\"  \"", "\"canSeek\": true").network.pingMs)
        val clamped = parsed(
            "12",
            "\"Speakers\"",
            "\"positionMs\": 999000, \"durationMs\": 180000, \"canSeek\": true",
        )
        assertEquals(180_000L, clamped.media.positionMs)
        // Seeking with no timeline to seek in is not seeking.
        val noTimeline = parsed("12", "\"Speakers\"", "\"canSeek\": true")
        assertFalse(noTimeline.media.canSeek)
        val zeroDuration = parsed(
            "12",
            "\"Speakers\"",
            "\"positionMs\": 0, \"durationMs\": 0, \"canSeek\": true",
        )
        assertNull(zeroDuration.media.durationMs)
        assertFalse(zeroDuration.media.canSeek)
    }

    @Test
    fun `a pairing lockout says exactly what the pc said`() {
        assertEquals(
            "Too many wrong codes. Try again in 30 seconds.",
            agentErrorMessage(
                429,
                """{"error": "Too many wrong codes. Try again in 30 seconds."}""",
            ),
        )
        // With no word from the PC, the phone's own plain message stands.
        assertTrue(agentErrorMessage(429, "").contains("Too many wrong codes"))
        assertTrue(agentErrorMessage(409, "nope").contains("not available"))
    }
}
