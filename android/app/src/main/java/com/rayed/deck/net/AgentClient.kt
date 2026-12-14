package com.rayed.deck.net

import com.rayed.deck.data.MAX_PANEL_CONFIG_BYTES
import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.RemotePanelConfig
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.parsePanelConfigRevision
import com.rayed.deck.data.parseRemotePanelConfig
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.PcApp
import com.rayed.deck.model.PcCommand
import com.rayed.deck.util.isCommandId
import com.rayed.deck.util.isPcAppId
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

    /**
     * The programs chosen at the PC. An older agent has no such route
     * and answers 404, which is how the panel knows PC app tiles are
     * not on offer rather than none being chosen.
     */
    fun pcApps(token: String): List<PcApp> =
        JsonParsing.parsePcApps(request("GET", "/api/v1/custom-apps", token, null))

    /**
     * Opens one PC app. The opaque id is the whole request — no body,
     * so there is nowhere for a path, an argument or a command to go —
     * and only an id in the shape the agent issues ever reaches a URL.
     * A 404 is an app removed at the PC, a 409 one that is gone, needs
     * administrator rights or would not start; both carry the agent's
     * own words.
     */
    fun launchPcApp(token: String, appId: String): String {
        if (!isPcAppId(appId)) {
            throw AgentException("That PC app tile is not one this phone will use.")
        }
        return JsonParsing.parseMessage(
            request("POST", "/api/v1/custom-apps/$appId/launch", token, null),
        )
    }

    /**
     * The commands set up on the PC — built-in Windows shortcuts and
     * custom hotkeys, chosen and stored there. An older agent has no
     * such route and answers 404, which is how the panel knows command
     * tiles are not on offer rather than none being set up.
     */
    fun commands(token: String): List<PcCommand> =
        JsonParsing.parseCommands(request("GET", "/api/v1/commands", token, null))

    /**
     * Runs one PC command. The opaque id is the whole request — no
     * body, so there is nowhere for shell text, a path, an argument or
     * a key sequence to go — and only an id in the shape the agent
     * issues ever reaches a URL. A 404 is a command removed at the PC
     * (or an agent too old for the route), a 409 one that would not
     * run; both carry the agent's own words where it sent any.
     */
    fun runCommand(token: String, commandId: String): String {
        if (!isCommandId(commandId)) {
            throw AgentException("That command tile is not one this phone will use.")
        }
        return JsonParsing.parseMessage(
            request("POST", "/api/v1/commands/$commandId/run", token, null),
        )
    }

    /**
     * The synced config document and any pending editor save
     * (data/PanelConfig.kt), capped at [MAX_PANEL_CONFIG_BYTES] like
     * every other body this route carries. An older agent has no such
     * route and answers 404 or 405, which is how the panel knows
     * editor sync is simply off; an answer that is not that shape, or
     * past the cap, is an ordinary failure the next check may outlive.
     */
    fun panelConfig(token: String): RemotePanelConfig =
        parseRemotePanelConfig(
            request("GET", "/api/v1/panel-config", token, null, MAX_PANEL_CONFIG_BYTES),
        ) ?: throw AgentException("The PC sent a panel config this phone will not use.")

    /**
     * Uploads the phone's document against the revision it was based
     * on, and returns the agent's new revision. A 409 is a stale base
     * or a pending editor save, a 400 a document the agent refused;
     * both keep their status for the sync decision. A document past
     * the shared cap is never sent at all.
     */
    fun uploadPanelConfig(token: String, baseRevision: Long, config: PanelConfig): Long {
        val body = JSONObject()
            .put("baseRevision", baseRevision)
            .put("config", encodePanelConfig(config))
            .toString()
        if (body.toByteArray(Charsets.UTF_8).size > MAX_PANEL_CONFIG_BYTES) {
            throw AgentException("This panel config is too large to sync.")
                .apply { status = 400 }
        }
        return parsePanelConfigRevision(
            request("PUT", "/api/v1/panel-config", token, body, MAX_PANEL_CONFIG_BYTES),
        ) ?: throw AgentException("The PC did not say which revision it saved.")
    }

    /** A pending editor save, applied on the phone, is the synced one now. */
    fun ackPanelConfig(token: String, revision: Long) {
        val body = JSONObject().put("revision", revision).toString()
        request("POST", "/api/v1/panel-config/ack", token, body, MAX_PANEL_CONFIG_BYTES)
    }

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
        return binary(
            "/api/v1/media/artwork/$id",
            token,
            "image/*",
            MAX_ARTWORK_BYTES,
            "The PC sent artwork this phone will not use.",
        )
    }

    /**
     * One PC app's real logo, as the agent extracted it: a PNG of at
     * most [MAX_PC_APP_ICON_BYTES], asked for by the opaque id alone.
     * A 404 is an older agent, an app with no icon or one removed at
     * the PC, and a 400 an id the agent will not take; either way the
     * tile keeps its generic drawing. The PNG signature is checked
     * here, before any decoder sees the bytes, and a 401 still means
     * the pairing was revoked.
     */
    fun pcAppIcon(token: String, appId: String): ByteArray {
        if (!isPcAppId(appId)) {
            throw AgentException("That PC app tile is not one this phone will use.")
        }
        val bytes = binary(
            "/api/v1/custom-apps/$appId/icon",
            token,
            "image/png",
            MAX_PC_APP_ICON_BYTES,
            "The PC sent a logo this phone will not use.",
        )
        if (!isPng(bytes)) {
            throw AgentException("The PC sent a logo this phone will not use.")
        }
        return bytes
    }

    /** One capped binary body; oversized and empty are both refused. */
    private fun binary(
        path: String,
        token: String,
        accept: String,
        maxBytes: Int,
        refused: String,
    ): ByteArray {
        val connection = open("GET", path, token, null, accept)
        try {
            val status = connection.responseCode
            if (status !in 200..299) {
                throw AgentException(defaultMessage(status)).apply { this.status = status }
            }
            val bytes = connection.inputStream.use { readCapped(it, maxBytes) }
            if (bytes == null || bytes.isEmpty()) throw AgentException(refused)
            return bytes
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
    }

    private fun request(
        method: String,
        path: String,
        token: String?,
        body: String?,
        maxBytes: Int? = null,
    ): String {
        val connection = open(method, path, token, body, "application/json")
        try {
            if (body != null) {
                connection.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val status = connection.responseCode
            val stream = if (status in 200..299) connection.inputStream else connection.errorStream
            // A capped route reads at most one byte past its cap, so a
            // broken or hostile answer is refused, never held whole.
            val text = if (maxBytes == null) {
                stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            } else {
                if (stream == null) {
                    ""
                } else {
                    val bytes = stream.use { readCapped(it, maxBytes) }
                        ?: throw AgentException("The PC sent more than this phone will read.")
                            .apply { this.status = status }
                    String(bytes, Charsets.UTF_8)
                }
            }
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
