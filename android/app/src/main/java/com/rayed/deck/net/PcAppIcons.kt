package com.rayed.deck.net

/**
 * PC app logos, protocol v1: the app list still carries only opaque
 * ids and labels, and a program's real icon is asked for apart, by
 * id, as one bounded PNG. Everything here is platform-free — the
 * byte cap, the PNG check and the fetch decision — so it can be
 * unit tested; the thin Android decode lives in data/TileLogoStore.kt.
 *
 * An older agent has no such route, an app may have no icon, and a
 * program may be gone: all three answer 404, and all three simply
 * keep the generic drawing. Nothing here ever learns a path.
 */

/** The agent never sends more than this; the phone never reads more. */
const val MAX_PC_APP_ICON_BYTES = 256 * 1_024

/** The shared tile-icon sync cap, both ways: 262,144 bytes of PNG. */
const val MAX_TILE_ICON_BYTES = 262_144

/** Decoded logos are capped here; the tile they fill is far smaller. */
const val MAX_LOGO_DIMENSION = 256

/** How long a missing or refused icon is left alone before one retry. */
const val PC_APP_ICON_RETRY_MS = 5 * 60_000L

private val PNG_SIGNATURE = byteArrayOf(
    0x89.toByte(), 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
)

/**
 * Whether [bytes] begin as a PNG at all. Checked before any decoder
 * sees them, so an error page, a JPEG or junk inside the byte cap is
 * refused as "not the promised image" rather than decoded on trust.
 * A right signature and a corrupt body still fail the decode itself.
 */
fun isPng(bytes: ByteArray): Boolean =
    bytes.size > PNG_SIGNATURE.size &&
        PNG_SIGNATURE.withIndex().all { (index, byte) -> bytes[index] == byte }

/**
 * Decides when PC icons are actually fetched: once per app per
 * session, keyed by the opaque id, never on a poll. A 404, a network
 * failure or a corrupt image is remembered and retried at most every
 * [PC_APP_ICON_RETRY_MS], so an agent updated under a running panel
 * is picked up without a request every ten seconds for an icon that
 * is not there. An app removed at the PC is forgotten, cache
 * included, so an id that comes back is asked afresh.
 *
 * Not thread-safe by design: the UI asks and reports on the main
 * thread, and only the blocking HTTP calls run elsewhere.
 */
class PcAppIconTracker {

    private val cached = mutableSetOf<String>()
    private val inFlight = mutableSetOf<String>()
    private val failedAtMs = mutableMapOf<String, Long>()

    /** The ids to fetch now, of the apps the PC is reporting. */
    fun request(appIds: List<String>, nowMs: Long): List<String> {
        val current = appIds.toSet()
        cached.retainAll(current)
        failedAtMs.keys.retainAll(current)
        return appIds.distinct().filter { id ->
            id !in cached && id !in inFlight &&
                failedAtMs[id]?.let { nowMs - it >= PC_APP_ICON_RETRY_MS } != false
        }.also { inFlight += it }
    }

    fun succeeded(appId: String) {
        inFlight -= appId
        failedAtMs -= appId
        cached += appId
    }

    fun failed(appId: String, nowMs: Long) {
        inFlight -= appId
        failedAtMs[appId] = nowMs
    }

    /** A fetch cut short by the panel moving on; nothing is remembered. */
    fun cancelled(appId: String) {
        inFlight -= appId
    }
}
