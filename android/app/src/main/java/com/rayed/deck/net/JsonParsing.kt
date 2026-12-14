package com.rayed.deck.net

import com.rayed.deck.model.DeckState
import com.rayed.deck.model.DiskState
import com.rayed.deck.model.MediaSelectionMode
import com.rayed.deck.model.MediaSessionState
import com.rayed.deck.model.MediaSessionsState
import com.rayed.deck.model.MediaState
import com.rayed.deck.model.MemoryState
import com.rayed.deck.model.NetworkState
import com.rayed.deck.model.ProcessRankings
import com.rayed.deck.model.PcApp
import com.rayed.deck.model.PcCommand
import com.rayed.deck.model.PcCommandKind
import com.rayed.deck.model.ProcessState
import com.rayed.deck.model.VolumeState
import com.rayed.deck.util.MAX_COMMAND_DETAIL_LENGTH
import com.rayed.deck.util.MAX_COMMAND_LABEL_LENGTH
import com.rayed.deck.util.MAX_PC_APP_LABEL_LENGTH
import com.rayed.deck.util.TILE_ICON_NAMES
import com.rayed.deck.util.cleanTileText
import com.rayed.deck.util.isCommandId
import com.rayed.deck.util.isPcAppId
import com.rayed.deck.util.mediaTimeline
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * Boundary parsing for protocol v1. Required fields must be present and of
 * the right kind; numbers are clamped to sane ranges so a broken or hostile
 * response can never draw nonsense or crash the panel. Anything else throws
 * [AgentException] with a message the user can act on.
 */
object JsonParsing {

    fun parseState(body: String): DeckState {
        val root = jsonObject(body)
        return try {
            val memory = root.getJSONObject("memory")
            val network = root.getJSONObject("network")
            val volume = root.getJSONObject("volume")
            val media = root.getJSONObject("media")
            // Absent on an older agent. Only a real duration with a
            // position inside it survives; seeking needs that timeline
            // as well as the PC's word that the app accepts it.
            val timeline = mediaTimeline(
                media.nullableLong("positionMs"),
                media.nullableLong("durationMs"),
            )
            DeckState(
                hostName = root.getString("hostName"),
                uptimeSeconds = root.getLong("uptimeSeconds").coerceAtLeast(0L),
                cpuPercent = root.getDouble("cpuPercent").finite().coerceIn(0.0, 100.0),
                cpuHistory = doubles(root.getJSONArray("cpuHistory"))
                    .map { it.coerceIn(0.0, 100.0) },
                memory = MemoryState(
                    totalBytes = memory.getLong("totalBytes").coerceAtLeast(0L),
                    usedBytes = memory.getLong("usedBytes").coerceAtLeast(0L),
                ),
                network = NetworkState(
                    downBytesPerSecond = network.getDouble("downBytesPerSecond")
                        .finite().coerceAtLeast(0.0),
                    upBytesPerSecond = network.getDouble("upBytesPerSecond")
                        .finite().coerceAtLeast(0.0),
                    historyDownBytesPerSecond =
                        doubles(network.getJSONArray("historyDownBytesPerSecond"))
                            .map { it.coerceAtLeast(0.0) },
                    // Absent on an older agent, null when the PC has no
                    // measurement; anything but a sane number is no ping.
                    pingMs = network.nullableInt("pingMs")?.takeIf { it in 0..60_000 },
                ),
                disks = objects(root.getJSONArray("disks")) { disk ->
                    DiskState(
                        name = disk.getString("name"),
                        label = disk.optString("label"),
                        totalBytes = disk.getLong("totalBytes").coerceAtLeast(0L),
                        freeBytes = disk.getLong("freeBytes").coerceAtLeast(0L),
                    )
                },
                processes = objects(root.getJSONArray("processes")) { process ->
                    ProcessState(
                        name = process.getString("name"),
                        cpuPercent = process.getDouble("cpuPercent")
                            .finite().coerceIn(0.0, 100.0),
                        memoryBytes = process.getLong("memoryBytes").coerceAtLeast(0L),
                    )
                },
                volume = VolumeState(
                    available = volume.getBoolean("available"),
                    level = volume.getInt("level").coerceIn(0, 100),
                    muted = volume.getBoolean("muted"),
                    deviceName = volume.cleanString("deviceName"),
                ),
                media = MediaState(
                    available = media.getBoolean("available"),
                    title = media.nullableString("title"),
                    artist = media.nullableString("artist"),
                    isPlaying = media.getBoolean("isPlaying"),
                    // Absent on a v0.2.1 agent, and anything that is not
                    // a lowercase hex SHA-256 is no artwork at all.
                    artworkId = validArtworkId(media.nullableString("artworkId")),
                    positionMs = timeline?.positionMs,
                    durationMs = timeline?.durationMs,
                    canSeek = timeline != null && media.opt("canSeek") == true,
                ),
                actions = objects(root.getJSONArray("actions")) { action ->
                    action.getString("id") to action.getBoolean("available")
                }.toMap(),
                // Appended by a newer agent; absent or malformed is
                // simply an older agent, never a broken panel.
                processRankings = parseProcessRankings(root.opt("processRankings")),
                // Appended by a v0.3.4 agent; absent, null or not a
                // selection this panel understands is simply the card
                // every older agent gets.
                mediaSessions = parseMediaSessions(root.opt("mediaSessions")),
            )
        } catch (e: JSONException) {
            throw AgentException("The PC sent an unexpected response. Is the agent up to date?", e)
        }
    }

    fun parsePairResponse(body: String): Pair<String, String> {
        val root = jsonObject(body)
        return try {
            val token = root.getString("token")
            if (token.isBlank()) throw JSONException("empty token")
            token to root.getString("hostName")
        } catch (e: JSONException) {
            throw AgentException("Pairing reply was incomplete. Try again.", e)
        }
    }

    /**
     * The programs chosen at the PC: opaque 32-hex ids and bounded
     * labels, at most the agent's own twenty-four. An entry in any
     * other shape costs only itself; a body that is not the list at
     * all is an agent this phone does not understand. An empty list
     * is ordinary — a PC where nobody chose an app yet.
     */
    fun parsePcApps(body: String): List<PcApp> {
        val array = jsonObject(body).opt("apps") as? JSONArray
            ?: throw AgentException("The PC sent an unexpected PC app list.")
        val apps = mutableListOf<PcApp>()
        for (index in 0 until array.length()) {
            if (apps.size >= MAX_PC_APPS) break
            val item = array.opt(index) as? JSONObject ?: continue
            val id = (item.opt("id") as? String)?.takeIf(::isPcAppId) ?: continue
            val label = cleanTileText(
                item.opt("label") as? String,
                MAX_PC_APP_LABEL_LENGTH,
            ) ?: continue
            if (apps.none { it.id == id }) apps += PcApp(id, label)
        }
        return apps
    }

    private const val MAX_PC_APPS = 24

    /**
     * The commands set up on the PC: opaque 32-hex ids, bounded labels,
     * a kind this panel knows ("builtin" or "hotkey", never guessed at),
     * at most forty. A display detail or icon name in any other shape
     * is dropped to the plain tile rather than costing the command; an
     * entry whose id, label or kind is not one costs only itself, and
     * duplicates keep the first. A body that is not the list at all is
     * an agent this phone does not understand, and an empty list is
     * ordinary — a PC where nobody set a command up yet. Nothing here
     * can carry shell text, a path or a key sequence: the only strings
     * kept are the id, the label, the detail and a known icon name.
     */
    fun parseCommands(body: String): List<PcCommand> {
        val array = jsonObject(body).opt("commands") as? JSONArray
            ?: throw AgentException("The PC sent an unexpected command list.")
        val commands = mutableListOf<PcCommand>()
        for (index in 0 until array.length()) {
            if (commands.size >= MAX_COMMANDS) break
            val item = array.opt(index) as? JSONObject ?: continue
            val id = (item.opt("id") as? String)?.takeIf(::isCommandId) ?: continue
            val label = cleanTileText(
                item.opt("label") as? String,
                MAX_COMMAND_LABEL_LENGTH,
            ) ?: continue
            val kind = when (item.opt("kind")) {
                "builtin" -> PcCommandKind.BUILTIN
                "hotkey" -> PcCommandKind.HOTKEY
                else -> continue
            }
            if (commands.none { it.id == id }) {
                commands += PcCommand(
                    id = id,
                    label = label,
                    kind = kind,
                    detail = cleanTileText(
                        item.opt("detail") as? String,
                        MAX_COMMAND_DETAIL_LENGTH,
                    ),
                    icon = (item.opt("icon") as? String)?.takeIf { it in TILE_ICON_NAMES },
                )
            }
        }
        return commands
    }

    private const val MAX_COMMANDS = 40

    fun parseMessage(body: String): String = try {
        JSONObject(body).optString("message")
    } catch (_: JSONException) {
        ""
    }

    /**
     * The agent's own failure text, or null when the body carries
     * none: {"error": "..."} as ever, or the message of a refused
     * {"ok": false, ...} answer (a media session that has just ended,
     * say), so the panel says what the PC said either way.
     */
    fun parseError(body: String): String? = try {
        val root = JSONObject(body)
        root.optString("error").takeIf { it.isNotBlank() }
            ?: if (root.opt("ok") == false) {
                root.optString("message").takeIf { it.isNotBlank() }
            } else {
                null
            }
    } catch (_: JSONException) {
        null
    }

    /**
     * The optional per-metric rankings, all or nothing: both lists
     * must be real arrays of real process reports, or there are no
     * rankings and the card keeps to the plain process list. Metrics
     * this panel does not know are ignored, so a later agent can add
     * one without breaking this phone. Lists are bounded; the card
     * shows a handful either way.
     */
    private fun parseProcessRankings(raw: Any?): ProcessRankings? {
        val rankings = raw as? JSONObject ?: return null
        val cpu = parseRankedProcesses(rankings.opt("cpu")) ?: return null
        val ram = parseRankedProcesses(rankings.opt("ram")) ?: return null
        return ProcessRankings(cpu, ram)
    }

    private fun parseRankedProcesses(raw: Any?): List<ProcessState>? {
        val array = raw as? JSONArray ?: return null
        val processes = mutableListOf<ProcessState>()
        for (index in 0 until minOf(array.length(), MAX_RANKED_PROCESSES)) {
            val process = array.opt(index) as? JSONObject ?: return null
            val name = process.opt("name") as? String ?: return null
            val cpu = (process.opt("cpuPercent") as? Number)?.toDouble() ?: return null
            val memory = (process.opt("memoryBytes") as? Number)?.toLong() ?: return null
            if (name.isBlank() || !cpu.isFinite()) return null
            processes += ProcessState(
                name = name,
                cpuPercent = cpu.coerceIn(0.0, 100.0),
                memoryBytes = memory.coerceAtLeast(0L),
            )
        }
        return processes
    }

    /** More than the card can show; past this a ranking is not one. */
    private const val MAX_RANKED_PROCESSES = 12

    /**
     * The optional media sessions. The selection itself is all or
     * nothing: a report that is not an object, a mode that is neither
     * "auto" nor "pinned" (never guessed at as Auto), or sessions
     * that are not an array are no sessions at all, and the card keeps
     * to the plain media field. Inside the array one bad entry costs
     * only itself, though — a session the panel cannot name or send
     * back is dropped, duplicates with it, rather than one odd app
     * taking the choice away from the rest. Display strings are
     * cleaned and bounded like the output device's name; an id is
     * kept exactly as issued, because it is opaque, and only its
     * shape is checked. [MediaSessionsState.selectedId] survives only
     * when it names a session that survived, so the picker can never
     * check a ghost; the mode stays as reported either way, so a pin
     * whose session has ended can still be switched back to Auto.
     */
    private fun parseMediaSessions(raw: Any?): MediaSessionsState? {
        val report = raw as? JSONObject ?: return null
        val mode = when (report.opt("mode")) {
            "auto" -> MediaSelectionMode.AUTO
            "pinned" -> MediaSelectionMode.PINNED
            else -> return null
        }
        val array = report.opt("sessions") as? JSONArray ?: return null
        val sessions = mutableListOf<MediaSessionState>()
        for (index in 0 until minOf(array.length(), MAX_MEDIA_SESSIONS)) {
            val session = array.opt(index) as? JSONObject ?: continue
            val id = mediaSessionId(session.opt("id")) ?: continue
            val appName = session.cleanString("appName") ?: continue
            val isPlaying = session.opt("isPlaying") as? Boolean ?: continue
            if (sessions.any { it.id == id }) continue
            sessions += MediaSessionState(
                id = id,
                appName = appName,
                title = session.cleanString("title"),
                artist = session.cleanString("artist"),
                isPlaying = isPlaying,
            )
        }
        return MediaSessionsState(
            mode = mode,
            selectedId = mediaSessionId(report.opt("selectedId"))
                ?.takeIf { selected -> sessions.any { it.id == selected } },
            sessions = sessions,
        )
    }

    /**
     * An opaque session id in a shape worth sending back: a real
     * string, not blank, no controls, bounded. It is never trimmed or
     * rewritten; only an id the agent issued, exactly as issued, can
     * ever go back to it.
     */
    private fun mediaSessionId(raw: Any?): String? =
        (raw as? String)?.takeIf {
            it.isNotBlank() &&
                it.length <= MAX_MEDIA_SESSION_ID_LENGTH &&
                it.none { character -> character.isISOControl() }
        }

    /** More sources than a desk has; past this the rest are not read. */
    private const val MAX_MEDIA_SESSIONS = 16

    private const val MAX_MEDIA_SESSION_ID_LENGTH = 512

    private fun jsonObject(body: String): JSONObject = try {
        JSONObject(body)
    } catch (e: JSONException) {
        throw AgentException("The PC did not answer like an ol. deck agent.", e)
    }

    private fun Double.finite(): Double = if (isFinite()) this else 0.0

    private fun JSONObject.nullableString(key: String): String? =
        if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }

    /** A display name the PC sent: a real string, no controls, bounded. */
    private fun JSONObject.cleanString(key: String): String? =
        (opt(key) as? String)
            ?.filter { !it.isISOControl() }
            ?.trim()
            ?.take(120)
            ?.trimEnd()
            ?.takeIf { it.isNotEmpty() }

    /** Numbers only: absent, null and strings are all "not reported". */
    private fun JSONObject.nullableLong(key: String): Long? =
        (opt(key) as? Number)?.takeIf { it.toDouble().isFinite() }?.toLong()

    private fun JSONObject.nullableInt(key: String): Int? =
        (opt(key) as? Number)?.takeIf { it.toDouble().isFinite() }?.toInt()

    private fun doubles(array: JSONArray): List<Double> =
        (0 until array.length()).map { array.getDouble(it).finite() }

    private fun <T> objects(array: JSONArray, parse: (JSONObject) -> T): List<T> =
        (0 until array.length()).map { parse(array.getJSONObject(it)) }
}
