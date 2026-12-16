package com.rayed.deck

import com.rayed.deck.net.AgentAddress
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.VolumeCoalescer
import com.rayed.deck.net.isValidPairingCode
import com.rayed.deck.net.normalizeAddress
import com.rayed.deck.net.parseHostPort
import com.rayed.deck.net.prefillAddress
import com.rayed.deck.util.Format
import com.rayed.deck.util.NetworkRateUnit
import com.rayed.deck.util.formatProcessNetwork
import com.rayed.deck.util.networkRateUnitFromStored
import com.rayed.deck.util.isValidFirstName
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class AddressTests {

    @Test
    fun `bare address gets the agent port`() {
        assertEquals("http://192.168.0.10:8767", normalizeAddress("192.168.0.10"))
        assertEquals("http://192.168.0.10:8767", normalizeAddress(" 192.168.0.10 "))
        assertEquals("http://rayed-pc:8767", normalizeAddress("rayed-pc"))
    }

    @Test
    fun `explicit port and http prefix are kept`() {
        assertEquals("http://192.168.0.10:8767", normalizeAddress("192.168.0.10:8767"))
        assertEquals(
            "http://192.168.0.10:8767",
            normalizeAddress("http://192.168.0.10:8767/"),
        )
        assertEquals("http://10.0.0.2:9000", normalizeAddress("10.0.0.2:9000"))
    }

    @Test
    fun `paths credentials queries and bad hosts are rejected`() {
        listOf(
            "",
            "https://192.168.0.10:8767",
            "192.168.0.10:8767/api",
            "user@192.168.0.10",
            "192.168.0.10?x=1",
            "192.168.0.999",
            "192.168.0",
            "192.168..10",
            "192.168.0.10:0",
            "192.168.0.10:70000",
            "192.168.0.10:abc",
            "a b",
        ).forEach { assertNull(it, normalizeAddress(it)) }
    }

    @Test
    fun `pairing code is exactly six digits`() {
        assertTrue(isValidPairingCode("123456"))
        assertFalse(isValidPairingCode("12345"))
        assertFalse(isValidPairingCode("1234567"))
        assertFalse(isValidPairingCode("12a456"))
        assertFalse(isValidPairingCode(""))
    }
}

class FormatTests {

    @Test
    fun bytes() {
        assertEquals("512 B", Format.bytes(512))
        assertEquals("1.0 KB", Format.bytes(1024))
        assertEquals("9.8 GB", Format.bytes((9.8 * 1024 * 1024 * 1024).toLong()))
        assertEquals("182 GB", Format.bytes(182L * 1024 * 1024 * 1024))
    }

    @Test
    fun `network rate is megabits`() {
        assertEquals("48.0", Format.megabitsPerSecond(6_000_000.0))
        assertEquals("0.80", Format.megabitsPerSecond(100_000.0))
        assertEquals("800", Format.megabitsPerSecond(100_000_000.0))
        assertEquals("0.00", Format.megabitsPerSecond(-5.0))
    }

    @Test
    fun `network rate unit defaults to megabits and converts decimal megabytes`() {
        // Existing installs have nothing stored and keep Mb/s.
        assertEquals(NetworkRateUnit.MEGABITS, networkRateUnitFromStored(null))
        assertEquals(NetworkRateUnit.MEGABITS, networkRateUnitFromStored("nope"))
        // The stored name is the whole persistence, both ways.
        NetworkRateUnit.entries.forEach {
            assertEquals(it, networkRateUnitFromStored(it.name))
        }
        assertEquals("Mb/s", NetworkRateUnit.MEGABITS.label)
        assertEquals("MB/s", NetworkRateUnit.MEGABYTES.label)
        // 6,000,000 B/s: 48.0 Mb/s, 6.00 MB/s (decimal, never MiB).
        assertEquals("48.0", Format.networkRate(6_000_000.0, NetworkRateUnit.MEGABITS))
        assertEquals("6.00", Format.networkRate(6_000_000.0, NetworkRateUnit.MEGABYTES))
        assertEquals("100", Format.networkRate(100_000_000.0, NetworkRateUnit.MEGABYTES))
        assertEquals("0.00", Format.networkRate(-5.0, NetworkRateUnit.MEGABYTES))
        // Per-app rates follow the same choice, label included.
        assertEquals(
            "↓6.00 ↑0.25 MB/s",
            formatProcessNetwork(6_000_000.0, 250_000.0, NetworkRateUnit.MEGABYTES),
        )
        assertEquals(
            "↓48.0 ↑2.00 Mb/s",
            formatProcessNetwork(6_000_000.0, 250_000.0, NetworkRateUnit.MEGABITS),
        )
    }

    @Test
    fun uptime() {
        assertEquals("0m", Format.uptime(0))
        assertEquals("42m", Format.uptime(42 * 60))
        assertEquals("6h 24m", Format.uptime(6 * 3600 + 24 * 60))
        assertEquals("2d 3h", Format.uptime(2 * 86400 + 3 * 3600))
    }

    @Test
    fun `percent and fraction clamp`() {
        assertEquals("34", Format.percent(34.4))
        assertEquals("100", Format.percent(140.0))
        assertEquals("0", Format.percent(-2.0))
        assertEquals(0f, Format.fraction(5, 0))
        assertEquals(1f, Format.fraction(20, 10))
        assertEquals(0.5f, Format.fraction(5, 10))
    }
}

class JsonParsingTests {

    private val state = """
        {
          "hostName": "RAYED-PC",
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
          "media": {"available": true, "title": null, "artist": null, "isPlaying": false},
          "actions": [{"id": "chrome", "available": true},
                      {"id": "premiere", "available": false}]
        }
    """.trimIndent()

    @Test
    fun `full state parses with honest empty media`() {
        val parsed = JsonParsing.parseState(state)
        assertEquals("RAYED-PC", parsed.hostName)
        assertEquals(34.5, parsed.cpuPercent, 0.001)
        assertEquals(3, parsed.cpuHistory.size)
        assertEquals("C:", parsed.disks.single().name)
        assertEquals("chrome", parsed.processes.single().name)
        assertEquals(64, parsed.volume.level)
        assertNull(parsed.media.title)
        // A v0.2.1 agent sends no artworkId at all.
        assertNull(parsed.media.artworkId)
        assertTrue(parsed.isAvailable("chrome"))
        assertFalse(parsed.isAvailable("premiere"))
        assertFalse(parsed.isAvailable("not-a-real-action"))
    }

    @Test
    fun `out of range numbers are clamped not drawn`() {
        val parsed = JsonParsing.parseState(
            state
                .replace("\"cpuPercent\": 34.5", "\"cpuPercent\": 400.0")
                .replace("\"level\": 64", "\"level\": 900"),
        )
        assertEquals(100.0, parsed.cpuPercent, 0.001)
        assertEquals(100, parsed.volume.level)
    }

    @Test
    fun `artwork id is kept only when it is a lowercase sha256`() {
        val id = "0123456789abcdef".repeat(4)
        fun withArtwork(value: String) = JsonParsing.parseState(
            state.replace(
                "\"isPlaying\": false}",
                "\"isPlaying\": true, \"artworkId\": $value}",
            ),
        ).media.artworkId
        assertEquals(id, withArtwork("\"$id\""))
        assertNull(withArtwork("null"))
        // Uppercase, short, non-hex, a path and a number are all simply
        // no artwork, never something a URL gets built out of.
        assertNull(withArtwork("\"${id.uppercase()}\""))
        assertNull(withArtwork("\"abc\""))
        assertNull(withArtwork("\"${"g".repeat(64)}\""))
        assertNull(withArtwork("\"../../etc\""))
        assertNull(withArtwork("123"))
    }

    @Test
    fun `broken responses fail with a usable message`() {
        listOf("not json", "{}", """{"hostName": 1}""").forEach { body ->
            try {
                JsonParsing.parseState(body)
                fail("expected AgentException for: $body")
            } catch (e: AgentException) {
                assertTrue(e.message.orEmpty().isNotBlank())
            }
        }
    }

    @Test
    fun `pair and error shapes`() {
        val (token, host) =
            JsonParsing.parsePairResponse("""{"token":"abc","hostName":"RAYED-PC"}""")
        assertEquals("abc", token)
        assertEquals("RAYED-PC", host)
        assertEquals("Wrong code", JsonParsing.parseError("""{"error":"Wrong code"}"""))
        assertNull(JsonParsing.parseError("nope"))
        assertEquals("Chrome opened", JsonParsing.parseMessage("""{"ok":true,"message":"Chrome opened"}"""))
        assertEquals("", JsonParsing.parseMessage("{}"))
    }
}

class HostPortTests {

    @Test
    fun `separate ip and port boxes`() {
        assertEquals(AgentAddress("192.168.0.10", 8767), parseHostPort("192.168.0.10", "8767"))
        assertEquals(AgentAddress("192.168.0.10", 8767), parseHostPort(" 192.168.0.10 ", " 8767 "))
        assertEquals(AgentAddress("desk-pc", 9000), parseHostPort("desk-pc", "9000"))
        assertEquals(AgentAddress("10.0.0.2", 1), parseHostPort("10.0.0.2", "1"))
        assertEquals(AgentAddress("10.0.0.2", 65535), parseHostPort("10.0.0.2", "65535"))
        assertEquals("http://192.168.0.10:8767", parseHostPort("192.168.0.10", "8767")?.baseUrl)
    }

    @Test
    fun `host box holds only a host`() {
        listOf(
            "",
            "http://192.168.0.10",
            "192.168.0.10:8767",
            "192.168.0.10/api",
            "user@192.168.0.10",
            "192.168.0.10?x=1",
            "192.168.0.999",
            "192.168.0",
            "a b",
        ).forEach { assertNull(it, parseHostPort(it, "8767")) }
    }

    @Test
    fun `port must be a real port`() {
        listOf("", "0", "65536", "70000", "abc", "-1", "87 67", "8767.0")
            .forEach { assertNull(it, parseHostPort("192.168.0.10", it)) }
    }

    @Test
    fun `prefill is the last address, or the v0_1 pairing`() {
        // After unpairing: the last IP and port, not blank boxes.
        assertEquals(
            AgentAddress("192.168.0.10", 9000),
            prefillAddress("192.168.0.10", 9000, null),
        )
        // A v0.1 install stored only the combined address.
        assertEquals(
            AgentAddress("192.168.0.10", 8767),
            prefillAddress(null, 0, "http://192.168.0.10:8767"),
        )
        // The last address wins, and unusable stored values fall back.
        assertEquals(
            AgentAddress("10.0.0.2", 9000),
            prefillAddress("10.0.0.2", 9000, "http://192.168.0.10:8767"),
        )
        assertEquals(
            AgentAddress("192.168.0.10", 8767),
            prefillAddress("not a host", 0, "http://192.168.0.10:8767"),
        )
        assertNull(prefillAddress(null, 0, null))
        assertNull(prefillAddress(null, 0, "https://192.168.0.10:8767"))
    }
}

class FirstNameTests {

    @Test
    fun `real names pass as typed`() {
        listOf(
            "Alex",
            "  Alex  ",
            "Mary Jane",
            "Mary  Jane",
            "Anne-Marie",
            "O'Brien",
            "Zo\u00eb",
            "\u0141ukasz",
            "a".repeat(30),
        ).forEach { assertTrue(it, isValidFirstName(it)) }
    }

    @Test
    fun `blank overlong and control characters are rejected`() {
        listOf(
            "",
            "   ",
            "123",
            "---",
            "a".repeat(31),
            // Over the limit as typed, even though its inner spacing is wide.
            "a".repeat(28) + "  b",
            "A\tB",
            "A\nB",
        ).forEach { assertFalse(it, isValidFirstName(it)) }
    }
}

class VolumeCoalescerTests {

    @Test
    fun `first level sends at once and a flood keeps only the newest`() {
        val coalescer = VolumeCoalescer()
        assertEquals(10, coalescer.offer(10))
        assertNull(coalescer.offer(20))
        assertNull(coalescer.offer(30))
        assertNull(coalescer.offer(42))
        // Stale levels are never sent; the newest pending one is next.
        assertEquals(42, coalescer.complete(10))
        assertNull(coalescer.complete(42))
    }

    @Test
    fun `the final level is always sent last`() {
        val coalescer = VolumeCoalescer()
        assertEquals(50, coalescer.offer(50))
        assertNull(coalescer.offer(80))
        assertNull(coalescer.offer(65))
        assertEquals(65, coalescer.complete(50))
        assertNull(coalescer.complete(65))
        // Idle again, so the next drag sends immediately.
        assertEquals(66, coalescer.offer(66))
    }

    @Test
    fun `dragging back to the level in flight needs no follow up`() {
        val coalescer = VolumeCoalescer()
        assertEquals(40, coalescer.offer(40))
        assertNull(coalescer.offer(70))
        assertNull(coalescer.offer(40))
        assertNull(coalescer.complete(40))
    }

    @Test
    fun `levels are clamped`() {
        val coalescer = VolumeCoalescer()
        assertEquals(100, coalescer.offer(140))
        assertNull(coalescer.offer(-5))
        assertEquals(0, coalescer.complete(100))
    }
}
