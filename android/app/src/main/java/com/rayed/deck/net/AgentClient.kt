package com.rayed.deck.net

import com.rayed.deck.model.DeckState
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** A failure with a message safe to show on the panel. */
class AgentException(message: String, cause: Throwable? = null) : Exception(message, cause) {
    /** HTTP status when the agent answered, so 401 can mean "pair again". */
    var status: Int = 0
        internal set
}

/**
 * Whether this failure means the pairing itself is gone: the agent
 * answered an authenticated request with 401, so the token was revoked
 * or the phone was removed on the PC. A network failure has no status
 * and is never this — a sleeping PC keeps its pairing and the panel
 * keeps retrying.
 */
val AgentException.isRevokedPairing: Boolean get() = status == 401

/**
 * This phone's model as a header value the PC can show next to the
 * pairing: printable ASCII only, trimmed, at most 64 characters, or
 * null when nothing usable is left (the header is then omitted).
 */
fun sanitizeDeviceName(raw: String?): String? =
    raw?.filter { it.code in 32..126 }
        ?.trim()
        ?.take(64)
        ?.trimEnd()
        ?.takeIf { it.isNotEmpty() }

/**
 * The whole network surface: one paired home-LAN agent, protocol v1, plain
 * HTTP (documented in the README; never port-forward the agent).
 * Blocking calls; the UI runs them on an IO dispatcher. No third-party HTTP
 * library and no telemetry; the optional
 * GitHub CI line is a separate, unauthenticated surface (GitHubCi.kt).
 *
 * [deviceName] is the raw phone model; it is sanitised here, at the
 * boundary, and sent only on authenticated requests so the PC can name
 * the pairing it is talking to.
 */
class AgentClient(private val baseUrl: String, deviceName: String?) {

    private val deviceNameHeader: String? = sanitizeDeviceName(deviceName)

    fun pair(code: String, deviceName: String): Pair<String, String> {
        val body = JSONObject()
            .put("code", code)
            .put("deviceName", deviceName)
            .toString()
        return JsonParsing.parsePairResponse(request("POST", "/api/v1/pair", null, body))
    }

    fun state(token: String): DeckState =
        JsonParsing.parseState(request("GET", "/api/v1/state", token, null))

    /** Fixed ids only; the agent rejects anything outside its allowlist. */
    fun action(token: String, actionId: String): String =
        JsonParsing.parseMessage(request("POST", "/api/v1/actions/$actionId", token, null))

    fun setVolume(token: String, level: Int) {
        val body = JSONObject().put("level", level.coerceIn(0, 100)).toString()
        request("POST", "/api/v1/volume", token, body)
    }

    /**
     * Seeks the playing app to one position. Sent once, when the finger
     * lifts; a 409 means the app stopped accepting it, and a 401 is the
     * usual revoked pairing.
     */
    fun seek(token: String, positionMs: Long): String {
        val body = JSONObject().put("positionMs", positionMs.coerceAtLeast(0L)).toString()
        return JsonParsing.parseMessage(request("POST", "/api/v1/media/seek", token, body))
    }

    /**
     * Pins one media session, or hands the choice back to Auto with
     * null. [sessionId] is only ever an opaque id state issued, sent
     * back exactly as issued; a 409 means that session has ended
     * since, and the agent's own message says so.
     */
    fun selectMedia(token: String, sessionId: String?): String =
        JsonParsing.parseMessage(
            request("POST", "/api/v1/media/select", token, mediaSelectBody(sessionId)),
        )

    fun unpair(token: String) {
        request("POST", "/api/v1/unpair", token, null)
    }

    /**
     * The current artwork's raw image bytes, capped at [MAX_ARTWORK_BYTES].
     * Only a validated id ever reaches the URL. A 404 (the track moved on)
     * and an oversized or empty body are ordinary [AgentException]s the
     * caller remembers as "no artwork for this id"; a 401 still means the
     * pairing was revoked.
     */
    fun artwork(token: String, artworkId: String): ByteArray {
        val id = validArtworkId(artworkId)
            ?: throw AgentException("The PC sent an artwork id this phone will not use.")
        val connection = open("GET", "/api/v1/media/artwork/$id", token, null, "image/*")
        try {
            val status = connection.responseCode
            if (status !in 200..299) {
                throw AgentException(defaultMessage(status)).apply { this.status = status }
            }
            val bytes = connection.inputStream.use { readCapped(it, MAX_ARTWORK_BYTES) }
            if (bytes == null || bytes.isEmpty()) {
                throw AgentException("The PC sent artwork this phone will not use.")
            }
            return bytes
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
    }

    private fun request(method: String, path: String, token: String?, body: String?): String {
        val connection = open(method, path, token, body, "application/json")
        try {
            if (body != null) {
                connection.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val status = connection.responseCode
            val stream = if (status in 200..299) connection.inputStream else connection.errorStream
            val text = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            if (status !in 200..299) {
                throw AgentException(agentErrorMessage(status, text))
                    .apply { this.status = status }
            }
            return text
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
    }

    private fun open(
        method: String,
        path: String,
        token: String?,
        body: String?,
        accept: String,
    ): HttpURLConnection = try {
        (URL(baseUrl + path).openConnection() as HttpURLConnection).apply {
            requestMethod = method
            connectTimeout = 3_000
            readTimeout = 3_000
            useCaches = false
            setRequestProperty("Accept", accept)
            if (token != null) {
                setRequestProperty("Authorization", "Bearer $token")
                deviceNameHeader?.let { setRequestProperty("X-Deck-Device-Name", it) }
            }
            if (body != null) {
                doOutput = true
                setRequestProperty("Content-Type", "application/json")
            }
        }
    } catch (e: IOException) {
        throw unreachable(e)
    }

    private fun unreachable(cause: IOException) = AgentException(
        "Can't reach the PC. Check the agent is running and both devices are on the same Wi-Fi.",
        cause,
    )

    private fun defaultMessage(status: Int): String = defaultAgentMessage(status)
}

/**
 * The message an agent failure is shown with. The agent's own error text
 * always wins when it sent one — a pairing lockout, say, arrives as a
 * 429 saying how many seconds to wait, and the pairing screen must say
 * exactly that rather than a vaguer guess of the phone's.
 */
fun agentErrorMessage(status: Int, body: String): String =
    JsonParsing.parseError(body) ?: defaultAgentMessage(status)

private fun defaultAgentMessage(status: Int): String = when (status) {
    401 -> "The PC refused this. The code may be wrong, or the pairing was revoked."
    409 -> "That is not available on the PC right now."
    429 -> "Too many wrong codes. Wait a little, then use a fresh code from the PC."
    else -> "The PC answered with an error ($status)."
}

/**
 * The media-select body: the opaque id to pin, or a real JSON null
 * for Auto — never an absent field or the word "null", either of
 * which the agent would be right to refuse.
 */
fun mediaSelectBody(sessionId: String?): String =
    JSONObject().put("id", sessionId ?: JSONObject.NULL).toString()
