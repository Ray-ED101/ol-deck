package com.rayed.deck

import com.rayed.deck.net.AgentException
import com.rayed.deck.net.ArtworkFetchTracker
import com.rayed.deck.net.MAX_ARTWORK_BYTES
import com.rayed.deck.net.artworkSampleSize
import com.rayed.deck.net.isRevokedPairing
import com.rayed.deck.net.readCapped
import com.rayed.deck.net.sanitizeDeviceName
import com.rayed.deck.net.validArtworkId
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream

class ArtworkTests {

    private val first = "a".repeat(64)
    private val second = "b".repeat(64)

    @Test
    fun `only a lowercase hex sha256 is an artwork id`() {
        assertEquals(first, validArtworkId(first))
        assertEquals("0123456789abcdef".repeat(4), validArtworkId("0123456789abcdef".repeat(4)))
        listOf(
            null,
            "",
            "A".repeat(64),
            "a".repeat(63),
            "a".repeat(65),
            "g".repeat(64),
            "a".repeat(63) + "/",
            " " + "a".repeat(63),
            "../../etc/passwd",
        ).forEach { assertNull(it, validArtworkId(it)) }
    }

    @Test
    fun `the same track is fetched once however often it polls`() {
        val tracker = ArtworkFetchTracker()
        assertNull(tracker.request(null))
        assertEquals(first, tracker.request(first))
        // Already in flight, then cached: polling asks every second and
        // gets nothing to do either way.
        assertNull(tracker.request(first))
        tracker.succeeded(first)
        assertNull(tracker.request(first))
        assertEquals(first, tracker.cachedId)
        // A new track is a new fetch, and the old cover coming back
        // after it was replaced fetches again.
        assertEquals(second, tracker.request(second))
        tracker.succeeded(second)
        assertNull(tracker.request(second))
        assertEquals(first, tracker.request(first))
    }

    @Test
    fun `a failed cover is not retried until the id changes`() {
        val tracker = ArtworkFetchTracker()
        assertEquals(first, tracker.request(first))
        tracker.failed(first) // 404, network failure or corrupt image
        repeat(10) { assertNull(tracker.request(first)) }
        // The track moves on and later comes back: that is a change, so
        // it may be tried again rather than staying failed forever.
        assertNull(tracker.request(null))
        assertEquals(first, tracker.request(first))
        tracker.failed(first)
        assertEquals(second, tracker.request(second))
        tracker.failed(second)
        assertEquals(first, tracker.request(first))
    }

    @Test
    fun `a superseded fetch never disturbs the track now playing`() {
        val tracker = ArtworkFetchTracker()
        assertEquals(first, tracker.request(first))
        // The track changes mid-fetch; the newer id takes over.
        assertEquals(second, tracker.request(second))
        tracker.cancelled(first)
        assertNull(tracker.request(second)) // still in flight
        tracker.succeeded(second)
        assertEquals(second, tracker.cachedId)
        // A slow failure for an old track does not block the current one.
        val slow = ArtworkFetchTracker()
        assertEquals(first, slow.request(first))
        assertEquals(second, slow.request(second))
        slow.failed(first)
        assertNull(slow.request(second)) // the current fetch, still running
        slow.succeeded(second)
        assertEquals(second, slow.cachedId)
        // And a cover still cached is not fetched again when its track
        // returns after a failed one.
        assertEquals(first, slow.request(first))
        slow.failed(first)
        assertNull(slow.request(second))
    }

    @Test
    fun `artwork bytes are capped at two mebibytes`() {
        assertEquals(2_097_152, MAX_ARTWORK_BYTES)
        val small = ByteArray(1_000) { (it % 251).toByte() }
        assertArrayEquals(small, readCapped(ByteArrayInputStream(small), MAX_ARTWORK_BYTES))
        assertArrayEquals(
            ByteArray(0),
            readCapped(ByteArrayInputStream(ByteArray(0)), MAX_ARTWORK_BYTES),
        )
        val exact = ByteArray(MAX_ARTWORK_BYTES)
        assertEquals(
            MAX_ARTWORK_BYTES,
            readCapped(ByteArrayInputStream(exact), MAX_ARTWORK_BYTES)?.size,
        )
        assertNull(
            readCapped(
                ByteArrayInputStream(ByteArray(MAX_ARTWORK_BYTES + 1)),
                MAX_ARTWORK_BYTES,
            ),
        )
        assertNull(readCapped(ByteArrayInputStream(ByteArray(10)), 4))
    }

    @Test
    fun `sample size caps both dimensions at 512`() {
        assertEquals(1, artworkSampleSize(300, 300))
        assertEquals(1, artworkSampleSize(512, 512))
        assertEquals(2, artworkSampleSize(513, 100))
        assertEquals(2, artworkSampleSize(1024, 1024))
        // 1025 / 2 can decode as 513, so it samples once more.
        assertEquals(4, artworkSampleSize(1025, 1025))
        assertEquals(4, artworkSampleSize(1920, 1080))
        assertEquals(16, artworkSampleSize(8000, 8000))
        // Unreadable bounds are the caller's to reject, not a crash here.
        assertEquals(1, artworkSampleSize(0, 0))
        assertEquals(1, artworkSampleSize(-1, -1))
    }
}

class ProtocolTests {

    @Test
    fun `only a 401 is a revoked pairing`() {
        fun failure(status: Int) = AgentException("x").apply { this.status = status }
        assertTrue(failure(401).isRevokedPairing)
        // No status is a network failure: a sleeping PC keeps its
        // pairing and the panel keeps retrying.
        assertFalse(AgentException("can't reach the PC").isRevokedPairing)
        listOf(0, 200, 404, 409, 429, 500).forEach {
            assertFalse(it.toString(), failure(it).isRevokedPairing)
        }
    }

    @Test
    fun `device name is printable ascii trimmed and capped`() {
        assertEquals("SM-S911B", sanitizeDeviceName("SM-S911B"))
        assertEquals("Pixel 8 Pro", sanitizeDeviceName("  Pixel 8 Pro  "))
        // Controls, non-ASCII and header-splitting characters go.
        assertEquals("PhoneX", sanitizeDeviceName("Phone\r\nX"))
        assertEquals("Galaxy", sanitizeDeviceName("Galaxy\u00e9\t"))
        assertEquals(64, sanitizeDeviceName("a".repeat(100))?.length)
        // A cap that lands on a space leaves no trailing space.
        assertEquals("a".repeat(63), sanitizeDeviceName("a".repeat(63) + " bbbb"))
        assertNull(sanitizeDeviceName(null))
        assertNull(sanitizeDeviceName(""))
        assertNull(sanitizeDeviceName("   "))
        assertNull(sanitizeDeviceName("\u00e9\u0001"))
    }
}
