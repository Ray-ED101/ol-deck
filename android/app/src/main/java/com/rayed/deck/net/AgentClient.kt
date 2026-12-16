package com.rayed.deck.net

import com.rayed.deck.data.MAX_PANEL_CONFIG_BYTES
import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.RemotePanelConfig
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.parsePanelConfigRevision
import com.rayed.deck.data.parseRemotePanelConfig
import com.rayed.deck.model.ActionResult
import com.rayed.deck.model.Actions
import com.rayed.deck.model.AppVolumeUpdate
import com.rayed.deck.model.PcAppToggleResult
import com.rayed.deck.model.WindowsControlResult
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.PcApp
import com.rayed.deck.model.PcCommand
import com.rayed.deck.model.WindowsControls
import com.rayed.deck.util.isCommandId
import com.rayed.deck.util.isPcAppId
import com.rayed.deck.util.isTileLogoId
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

    /**
     * Fixed ids only; the agent rejects anything outside its allowlist.
     * An app action toggles on a current agent, and a graceful close
     * waits a bounded moment for the app, so those get a longer read
     * than a media key — a sleeping PC still answers for neither.
     */
    fun action(token: String, actionId: String): ActionResult =
        JsonParsing.parseActionResult(
            request(
                "POST", "/api/v1/actions/$actionId", token, null,
                readTimeoutMs = if (actionId in Actions.appIds) {
                    APP_TOGGLE_TIMEOUT_MS
                } else {
                    DEFAULT_TIMEOUT_MS
                },
            ),
        )

    fun setVolume(token: String, level: Int) {
        val body = JSONObject().put("level", level.coerceIn(0, 100)).toString()
        request("POST", "/api/v1/volume", token, body)
    }

    /**
     * One app's volume or mute, by the opaque session id state
     * issued and nothing else: no app name, no path, nothing the
     * phone could turn into a different app. At least one of the two
     * is always sent (see [appVolumeBody]). A 404 is a session that
     * has ended since the last poll, and the caller refreshes rather
     * than keeping a slider for an app that is gone.
     */
    fun setAppVolume(
        token: String,
        sessionId: String,
        level: Int? = null,
        muted: Boolean? = null,
    ): AppVolumeUpdate {
        val id = JsonParsing.opaqueId(sessionId)
            ?: throw AgentException("That app audio session is not one this phone will use.")
        return JsonParsing.parseAppVolumeUpdate(
            request("POST", "/api/v1/app-volume", token, appVolumeBody(id, level, muted)),
        )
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
     * One PC app opened, or gracefully closed, by opaque id and no
     * body (v0.7.7). A refused or unfinished close is the agent's 409
     * or ok=false, in its own words, with the app still running; never
     * a force-kill from here. An older agent has no such route (404 or
     * 405), which the caller degrades to the open-only launch above.
     */
    fun togglePcApp(token: String, appId: String): PcAppToggleResult {
        if (!isPcAppId(appId)) {
            throw AgentException("That PC app tile is not one this phone will use.")
        }
        return JsonParsing.parsePcAppToggle(
            request(
                "POST", "/api/v1/custom-apps/$appId/toggle", token, null,
                readTimeoutMs = APP_TOGGLE_TIMEOUT_MS,
            ),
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

    /** Display brightness by opaque id; returns the PC's readback. */
    fun setBrightness(token: String, id: String, level: Int): Pair<String, Int> {
        if (!isPcAppId(id)) throw AgentException("That display is not one this phone will use.")
        return JsonParsing.parseBrightnessUpdate(
            request("POST", "/api/v1/brightness", token, brightnessBody(id, level)),
        )
    }

    /**
     * One pinned taskbar app opened, or gracefully closed, by opaque
     * id and no body. A 409 (still running) carries the agent's words
     * through the ordinary error path; never a force-kill from here.
     */
    fun toggleTaskbar(token: String, id: String): Triple<Boolean, Boolean, String> {
        if (!isPcAppId(id)) throw AgentException("That taskbar tile is not one this phone will use.")
        return JsonParsing.parseTaskbarToggle(
            request(
                "POST", "/api/v1/taskbar/$id/toggle", token, null,
                readTimeoutMs = APP_TOGGLE_TIMEOUT_MS,
            ),
        )
    }

    /** A taskbar app's PNG icon, capped and sniffed like a PC app's. */
    fun taskbarIcon(token: String, id: String): ByteArray {
        if (!isPcAppId(id)) throw AgentException("That taskbar tile is not one this phone will use.")
        val bytes = binary(
            "/api/v1/taskbar/$id/icon", token, "image/png", MAX_PC_APP_ICON_BYTES,
            "The PC sent a logo this phone will not use.",
        )
        if (!isPng(bytes)) throw AgentException("The PC sent a logo this phone will not use.")
        return bytes
    }

    /**
     * One of the nine fixed controls; the id is checked before the
     * URL. A VPN dial is the one change Windows can take a while over,
     * so it alone gets a long read — the tile stays pending, and no
     * second tap can start a second dial behind it.
     */
    fun runWindowsControl(token: String, id: String): WindowsControlResult {
        val control = WindowsControls.byId(id)
            ?: throw AgentException("That Windows control is not one this phone will use.")
        return JsonParsing.parseWindowsControlResult(
            request(
                "POST", "/api/v1/windows-control/${control.id}/run", token, null,
                readTimeoutMs = if (control.id == "vpn") {
                    VPN_TOGGLE_TIMEOUT_MS
                } else {
                    APP_TOGGLE_TIMEOUT_MS
                },
            ),
        )
    }

    /** The default output or input, by opaque device id only. */
    fun setAudioDefault(token: String, id: String, kind: String) {
        if (!isPcAppId(id) || (kind != "output" && kind != "input")) {
            throw AgentException("That audio device is not one this phone will use.")
        }
        request("POST", "/api/v1/audio-default", token, audioDefaultBody(id, kind))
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

    /**
     * One tile logo to the PC, so the editor there shows the image the
     * phone picked: PNG bytes only, under the opaque id the layout
     * stores, at most [MAX_TILE_ICON_BYTES]. No file name or path is
     * ever sent; the agent derives its storage from the paired device
     * and this validated id. Best effort at the caller: an older agent's
     * 404, or a full store's 409, leaves the panel exactly as it was.
     */
    fun putTileIcon(token: String, iconId: String, bytes: ByteArray) {
        if (!isTileLogoId(iconId) || bytes.isEmpty() ||
            bytes.size > MAX_TILE_ICON_BYTES || !isPng(bytes)
        ) {
            throw AgentException("That tile logo is not one this phone will send.")
        }
        val connection = open("PUT", "/api/v1/tile-icons/$iconId", token, null, "image/png")
        try {
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "image/png")
            connection.outputStream.use { it.write(bytes) }
            val status = connection.responseCode
            if (status !in 200..299) {
                throw AgentException(defaultMessage(status)).apply { this.status = status }
            }
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
    }

    /**
     * One tile logo the PC holds for this phone — picked in its editor,
     * say — as capped PNG bytes, or a 404 for one it does not have.
     */
    fun tileIcon(token: String, iconId: String): ByteArray {
        if (!isTileLogoId(iconId)) {
            throw AgentException("That tile logo is not one this phone will use.")
        }
        val bytes = binary(
            "/api/v1/tile-icons/$iconId",
            token,
            "image/png",
            MAX_TILE_ICON_BYTES,
            "The PC sent a logo this phone will not use.",
        )
        if (!isPng(bytes)) {
            throw AgentException("The PC sent a logo this phone will not use.")
        }
        return bytes
    }

    /**
     * The PC editor's current draft render request, or null when
     * there is nothing to do (204). Authenticated and capped like the
     * panel config it carries; an older agent's 404 or 405 keeps its
     * status so the caller can stop asking for the session.
     */
    fun editorRenderRequest(token: String): EditorRenderRequest? {
        val (status, body) = requestWithStatus(
            "GET", "/api/v1/editor-render/request", token, null, MAX_PANEL_CONFIG_BYTES,
        )
        if (status == 204) return null
        return parseEditorRenderRequest(body)
            ?: throw AgentException("The PC sent an editor preview this phone will not use.")
    }

    /** One rendered tile PNG, named by its place in the request page. */
    fun putEditorRenderTile(token: String, id: String, index: Int, bytes: ByteArray) {
        if (!isEditorRenderId(id) || index !in 0..63 || bytes.isEmpty() ||
            bytes.size > MAX_RENDER_TILE_BYTES || !isPng(bytes)
        ) {
            throw AgentException("That rendered tile is not one this phone will send.")
        }
        putPng("/api/v1/editor-render/$id/tiles/$index", token, bytes)
    }

    /** The page whole, with phone-measured element bounds. */
    fun completeEditorRender(token: String, id: String, tiles: List<RenderedTileBounds>) {
        if (!isEditorRenderId(id)) {
            throw AgentException("That editor preview is not one this phone will send.")
        }
        val body = editorRenderCompleteBody(tiles)
        if (body.toByteArray(Charsets.UTF_8).size > MAX_RENDER_COMPLETE_BYTES) {
            throw AgentException("That editor preview is too large to send.")
        }
        request("POST", "/api/v1/editor-render/$id/complete", token, body)
    }

    private fun putPng(path: String, token: String, bytes: ByteArray) {
        val connection = open("PUT", path, token, null, "image/png")
        try {
            connection.doOutput = true
            connection.setRequestProperty("Content-Type", "image/png")
            connection.outputStream.use { it.write(bytes) }
            val status = connection.responseCode
            if (status !in 200..299) {
                throw AgentException(defaultMessage(status)).apply { this.status = status }
            }
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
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
        readTimeoutMs: Int = DEFAULT_TIMEOUT_MS,
    ): String = requestWithStatus(method, path, token, body, maxBytes, readTimeoutMs).second

    private fun requestWithStatus(
        method: String,
        path: String,
        token: String?,
        body: String?,
        maxBytes: Int? = null,
        readTimeoutMs: Int = DEFAULT_TIMEOUT_MS,
    ): Pair<Int, String> {
        val connection = open(method, path, token, body, "application/json", readTimeoutMs)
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
            return status to text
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
        readTimeoutMs: Int = DEFAULT_TIMEOUT_MS,
    ): HttpURLConnection = try {
        (URL(baseUrl + path).openConnection() as HttpURLConnection).apply {
            requestMethod = method
            connectTimeout = 3_000
            readTimeout = readTimeoutMs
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

    private companion object {
        const val DEFAULT_TIMEOUT_MS = 3_000

        /** A graceful close's bounded wait, with room to spare. */
        const val APP_TOGGLE_TIMEOUT_MS = 15_000

        /** A VPN dial Windows is still working on is not a dead PC. */
        const val VPN_TOGGLE_TIMEOUT_MS = 60_000
    }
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

/**
 * The app-volume body: the opaque id and the one change being made,
 * a level held to 0..100 or a mute, never an empty change and never
 * a field the caller did not ask for — a drag must not re-send a
 * mute someone changed on the PC, or the other way round.
 */
fun appVolumeBody(sessionId: String, level: Int?, muted: Boolean?): String {
    require(level != null || muted != null) { "an app volume change changes something" }
    return JSONObject()
        .put("id", sessionId)
        .apply {
            level?.let { put("level", it.coerceIn(0, 100)) }
            muted?.let { put("muted", it) }
        }
        .toString()
}

/** The brightness body: opaque id and a level held to 0..100. */
fun brightnessBody(id: String, level: Int): String =
    JSONObject().put("id", id).put("level", level.coerceIn(0, 100)).toString()

/** The audio-default body: opaque id and "output" or "input". */
fun audioDefaultBody(id: String, kind: String): String =
    JSONObject().put("id", id).put("kind", kind).toString()
