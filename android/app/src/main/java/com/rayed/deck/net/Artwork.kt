package com.rayed.deck.net

import java.io.ByteArrayOutputStream
import java.io.InputStream

/**
 * Now-playing artwork, protocol v1: state carries only an id, and the
 * image itself is fetched once when that id changes. Everything here is
 * platform-free — id validation, the fetch decision, the byte cap and
 * the downsampling maths — so it can be unit tested; the thin Android
 * decode lives in ui/ArtworkImage.kt.
 */

/** The agent never sends more than this; the phone never reads more. */
const val MAX_ARTWORK_BYTES = 2_097_152

/** Decoded artwork is capped here; the card it fills is far smaller. */
const val MAX_ARTWORK_DIMENSION = 512

private val ARTWORK_ID_PATTERN = Regex("[0-9a-f]{64}")

/**
 * The artwork id if it is exactly what the protocol promises — a
 * lowercase hex SHA-256, 64 characters — or null. Absent (a v0.2.1
 * agent), null and malformed ids all mean "no artwork", never a URL
 * built out of whatever the PC sent.
 */
fun validArtworkId(raw: String?): String? =
    raw?.takeIf { ARTWORK_ID_PATTERN.matches(it) }

/**
 * Decides when artwork is actually fetched: only when the id in state
 * changes to one that is neither already cached nor known to have
 * failed. Polling the same track every second fetches nothing, and a
 * 404, a network failure or a corrupt image is remembered until the id
 * changes instead of being retried every second. If the track moves on
 * and later comes back, that is a new change and it may fetch again.
 *
 * Not thread-safe by design: the UI asks and reports on the main thread,
 * and only the blocking HTTP call runs elsewhere. A fetch superseded by
 * a newer id reports [cancelled], which never disturbs the newer one.
 */
class ArtworkFetchTracker {

    /** The id of the image the UI is holding, if any. */
    var cachedId: String? = null
        private set

    private var currentId: String? = null
    private var failedId: String? = null
    private var inFlightId: String? = null

    /** The id to fetch now for the id state is reporting, or null. */
    fun request(artworkId: String?): String? {
        if (artworkId != currentId) {
            currentId = artworkId
            // A failure is only remembered for the track it belonged to.
            failedId = null
        }
        if (artworkId == null || artworkId == cachedId ||
            artworkId == failedId || artworkId == inFlightId
        ) {
            return null
        }
        inFlightId = artworkId
        return artworkId
    }

    fun succeeded(artworkId: String) {
        if (inFlightId == artworkId) inFlightId = null
        if (failedId == artworkId) failedId = null
        cachedId = artworkId
    }

    fun failed(artworkId: String) {
        if (inFlightId == artworkId) inFlightId = null
        // A slow failure for a track that has already moved on must not
        // block the track now playing.
        if (currentId == artworkId) failedId = artworkId
    }

    fun cancelled(artworkId: String) {
        if (inFlightId == artworkId) inFlightId = null
    }
}

/**
 * Reads [input] fully, or returns null the moment it grows past
 * [maxBytes]. At most one byte over the cap is ever held, so a broken or
 * hostile response cannot exhaust the phone's memory.
 */
fun readCapped(input: InputStream, maxBytes: Int): ByteArray? {
    val output = ByteArrayOutputStream()
    val buffer = ByteArray(8_192)
    while (true) {
        val remaining = maxBytes + 1 - output.size()
        if (remaining <= 0) return null
        val read = input.read(buffer, 0, minOf(buffer.size, remaining))
        if (read < 0) break
        output.write(buffer, 0, read)
        if (output.size() > maxBytes) return null
    }
    return output.toByteArray()
}

/**
 * The power-of-two BitmapFactory sample size that brings both dimensions
 * to at most [maxDimension]. Rounds the decoded size up when checking,
 * the way a decoder may, so 1025 pixels really does cap at 512 rather
 * than 513. Dimensions a decoder could not read (zero or less) sample
 * by 1; the caller rejects them before decoding.
 */
fun artworkSampleSize(
    width: Int,
    height: Int,
    maxDimension: Int = MAX_ARTWORK_DIMENSION,
): Int {
    var sample = 1
    while (decoded(width, sample) > maxDimension ||
        decoded(height, sample) > maxDimension
    ) {
        sample *= 2
    }
    return sample
}

private fun decoded(dimension: Int, sample: Int): Int =
    if (dimension <= 0) dimension else (dimension + sample - 1) / sample
