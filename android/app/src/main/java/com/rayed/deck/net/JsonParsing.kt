package com.rayed.deck.net

import com.rayed.deck.model.ActionResult
import com.rayed.deck.model.AppAudioSession
import com.rayed.deck.model.PcAppRunningState
import com.rayed.deck.model.PcAppToggleResult
import com.rayed.deck.model.WindowsControlResult
import com.rayed.deck.model.WindowsControlState
import com.rayed.deck.model.TaskbarAppState
import com.rayed.deck.model.DisplayState
import com.rayed.deck.model.AudioDevicesState
import com.rayed.deck.model.AudioDeviceState
import com.rayed.deck.model.AppAudioState
import com.rayed.deck.model.AppVolumeUpdate
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.GpuState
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
import com.rayed.deck.model.ScreenRecordingState
import com.rayed.deck.model.VolumeState
import com.rayed.deck.util.MAX_COMMAND_DETAIL_LENGTH
import com.rayed.deck.util.MAX_COMMAND_LABEL_LENGTH
import com.rayed.deck.util.MAX_PC_APP_LABEL_LENGTH
import com.rayed.deck.util.TILE_ICON_NAMES
import com.rayed.deck.util.cleanTileText
import com.rayed.deck.util.isCommandId
import com.rayed.deck.model.WindowsControls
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
            // Availability as ever; running is v0.7.7's, a real
            // boolean or null, never read out of anything else.
            val actionReports = objects(root.getJSONArray("actions")) { action ->
                Triple(
                    action.getString("id"),
                    action.getBoolean("available"),
                    action.opt("running") as? Boolean,
                )
            }
            val windows = parseWindowsControls(root.opt("windowsControls"))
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
                        gpuPercent = process.percentOrNull("gpuPercent"),
                        networkDownBytesPerSecond =
                            process.rateOrNull("networkDownBytesPerSecond"),
                        networkUpBytesPerSecond =
                            process.rateOrNull("networkUpBytesPerSecond"),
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
                actions = actionReports.associate { it.first to it.second },
                // Appended by a newer agent; absent or malformed is
                // simply an older agent, never a broken panel.
                processRankings = parseProcessRankings(root.opt("processRankings")),
                // Appended by a v0.3.4 agent; absent, null or not a
                // selection this panel understands is simply the card
                // every older agent gets.
                mediaSessions = parseMediaSessions(root.opt("mediaSessions")),
                // Appended by a v0.7 agent; absent, null or not a
                // report this panel understands is an unavailable
                // card, never a crash and never invented numbers.
                gpu = parseGpu(root.opt("gpu")),
                appAudio = parseAppAudio(root.opt("appAudio")),
                cpuTemperatureCelsius = root.temperatureOrNull("cpuTemperatureCelsius"),
                displays = parseDisplays(root.opt("displays")),
                taskbarApps = parseTaskbarApps(root.opt("taskbarApps")),
                windowsControls = windows.first,
                audioDevices = parseAudioDevices(root.opt("audioDevices")),
                pcApps = parsePcAppStates(root.opt("pcApps")),
                actionRunning = actionReports.associate { it.first to it.third },
                windowsControlsCurrent = windows.second,
                cpuName = root.cleanString("cpuName"),
                screenRecording = parseScreenRecording(root.opt("screenRecording")),
                // A real boolean or nothing: an older agent's mode is
                // unknown, never read as non-admin.
                agentAdmin = root.opt("agentAdmin") as? Boolean,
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

    // v0.7.5 state: each block absent/null/malformed is null whole
    // (an older agent), one bad entry costs only itself, ids must be
    // the opaque 32-hex the agent issues, and every list is capped.

    private fun parseDisplays(raw: Any?): List<DisplayState>? {
        val array = raw as? JSONArray ?: return null
        val out = mutableListOf<DisplayState>()
        for (i in 0 until minOf(array.length(), 8)) {
            val item = array.opt(i) as? JSONObject ?: continue
            val id = (item.opt("id") as? String)?.takeIf(::isPcAppId) ?: continue
            val name = item.cleanString("name") ?: continue
            val available = item.opt("available") as? Boolean ?: continue
            val kind = (item.opt("kind") as? String)
                ?.takeIf { it == "internal" || it == "external" } ?: continue
            if (out.any { it.id == id }) continue
            out += DisplayState(
                id, name,
                item.nullableInt("brightness")?.takeIf { it in 0..100 },
                available, kind,
            )
        }
        return out
    }

    /**
     * Screen recording: an opaque command id in exactly the shape
     * the agent issues, and a real boolean or null. Anything else is
     * no report at all, so no tile can highlight on a guess.
     */
    private fun parseScreenRecording(raw: Any?): ScreenRecordingState? {
        val item = raw as? JSONObject ?: return null
        val commandId = (item.opt("commandId") as? String)
            ?.takeIf(::isCommandId) ?: return null
        return ScreenRecordingState(commandId, item.opt("active") as? Boolean)
    }

    private fun parseTaskbarApps(raw: Any?): List<TaskbarAppState>? {
        val array = raw as? JSONArray ?: return null
        val out = mutableListOf<TaskbarAppState>()
        for (i in 0 until minOf(array.length(), 48)) {
            val item = array.opt(i) as? JSONObject ?: continue
            val id = (item.opt("id") as? String)?.takeIf(::isPcAppId) ?: continue
            val label = cleanTileText(item.opt("label") as? String, MAX_PC_APP_LABEL_LENGTH)
                ?: continue
            val running = item.opt("running") as? Boolean ?: continue
            if (out.any { it.id == id }) continue
            out += TaskbarAppState(id, label, running)
        }
        return out
    }

    /**
     * The fixed controls and whether they came from a current agent.
     * The detail field is v0.7.7's — an older agent never sent it, and
     * its "controls" opened Settings pages — so one valid entry
     * carrying the field, null included, is what marks the report
     * current. Detail is a short display label, cleaned and bounded
     * like every other name the PC sends.
     */
    private fun parseWindowsControls(
        raw: Any?,
    ): Pair<List<WindowsControlState>?, Boolean> {
        val array = raw as? JSONArray ?: return null to false
        val out = mutableListOf<WindowsControlState>()
        var current = false
        for (i in 0 until minOf(array.length(), 16)) {
            val item = array.opt(i) as? JSONObject ?: continue
            val control = WindowsControls.byId(item.opt("id") as? String) ?: continue
            val available = item.opt("available") as? Boolean ?: continue
            if (out.any { it.id == control.id }) continue
            if (item.has("detail")) current = true
            out += WindowsControlState(
                control.id,
                available,
                item.opt("active") as? Boolean,
                item.cleanString("detail"),
            )
        }
        return out to current
    }

    /**
     * The PC-approved custom apps with running state: absent, null or
     * not an array is an older agent or a failed enumeration, whole.
     * One bad entry costs only itself; running is a real boolean or
     * null, and the cap is the agent's own twenty-four.
     */
    private fun parsePcAppStates(raw: Any?): List<PcAppRunningState>? {
        val array = raw as? JSONArray ?: return null
        val out = mutableListOf<PcAppRunningState>()
        for (i in 0 until array.length()) {
            if (out.size >= MAX_PC_APPS) break
            val item = array.opt(i) as? JSONObject ?: continue
            val id = (item.opt("id") as? String)?.takeIf(::isPcAppId) ?: continue
            val label = cleanTileText(item.opt("label") as? String, MAX_PC_APP_LABEL_LENGTH)
                ?: continue
            if (out.any { it.id == id }) continue
            out += PcAppRunningState(id, label, item.opt("running") as? Boolean)
        }
        return out
    }

    private fun parseAudioDevices(raw: Any?): AudioDevicesState? {
        val root = raw as? JSONObject ?: return null
        fun devices(key: String): List<AudioDeviceState>? {
            val array = root.opt(key) as? JSONArray ?: return null
            val out = mutableListOf<AudioDeviceState>()
            for (i in 0 until minOf(array.length(), 32)) {
                val item = array.opt(i) as? JSONObject ?: continue
                val id = (item.opt("id") as? String)?.takeIf(::isPcAppId) ?: continue
                val name = item.cleanString("name") ?: continue
                val current = item.opt("current") as? Boolean ?: continue
                if (out.any { it.id == id }) continue
                out += AudioDeviceState(id, name, current)
            }
            return out
        }
        return AudioDevicesState(devices("outputs") ?: return null, devices("inputs") ?: return null)
    }

    /** A brightness readback {ok,id,level}, whole or refused. */
    fun parseBrightnessUpdate(body: String): Pair<String, Int> {
        val root = jsonObject(body)
        val id = (root.opt("id") as? String)?.takeIf(::isPcAppId)
        val level = root.nullableInt("level")?.takeIf { it in 0..100 }
        if (root.opt("ok") != true || id == null || level == null) {
            throw AgentException("The PC sent a brightness answer this phone will not use.")
        }
        return id to level
    }

    /** A taskbar toggle answer; ok=false still carries the PC's words. */
    fun parseTaskbarToggle(body: String): Triple<Boolean, Boolean, String> {
        val root = jsonObject(body)
        val ok = root.opt("ok") as? Boolean
        val running = root.opt("running") as? Boolean
        if (ok == null || running == null || (root.opt("id") as? String)?.let(::isPcAppId) != true) {
            throw AgentException("The PC sent a taskbar answer this phone will not use.")
        }
        return Triple(ok, running, root.optString("message"))
    }

    /**
     * A fixed action's answer {ok, message, running}. An older agent
     * sends no running (null here, like a non-app), and an answer
     * with no ok at all is the plain message it always was; ok=false
     * on a 200 is a refusal in the PC's own words, still carrying the
     * running state it read back.
     */
    fun parseActionResult(body: String): ActionResult {
        // A body that is not JSON at all was a blank message before
        // v0.7.7, and stays one rather than becoming a new failure.
        val root = try {
            JSONObject(body)
        } catch (_: JSONException) {
            return ActionResult(ok = true, message = "", running = null)
        }
        return ActionResult(
            ok = root.opt("ok") as? Boolean ?: true,
            message = root.optString("message"),
            running = root.opt("running") as? Boolean,
        )
    }

    /**
     * A custom-app toggle answer {ok, id, running, message}, whole or
     * refused: the id must be the opaque shape the agent issues, and
     * running a real boolean or null. ok=false is a graceful close
     * that did not finish, in the PC's words.
     */
    fun parsePcAppToggle(body: String): PcAppToggleResult {
        val root = jsonObject(body)
        val ok = root.opt("ok") as? Boolean
        val id = (root.opt("id") as? String)?.takeIf(::isPcAppId)
        if (ok == null || id == null) {
            throw AgentException("The PC sent a PC app answer this phone will not use.")
        }
        return PcAppToggleResult(
            ok,
            id,
            root.opt("running") as? Boolean,
            root.optString("message"),
        )
    }

    /**
     * A Windows control's answer {ok, message, active}: active is the
     * state read back after the change, null for a plain action or an
     * older agent, and ok=false a change that did not take.
     */
    fun parseWindowsControlResult(body: String): WindowsControlResult {
        val root = try {
            JSONObject(body)
        } catch (_: JSONException) {
            return WindowsControlResult(ok = true, message = "", active = null)
        }
        return WindowsControlResult(
            ok = root.opt("ok") as? Boolean ?: true,
            message = root.optString("message"),
            active = root.opt("active") as? Boolean,
        )
    }

    /**
     * The optional per-metric rankings, all or nothing: both lists
     * must be real arrays of real process reports, or there are no
     * rankings and the card keeps to the plain process list. GPU is
     * held apart:
     * absent or null is a PC that cannot rank it, and a malformed
     * GPU list costs only that option, never the CPU and RAM
     * rankings beside it. Metrics this panel does not know are
     * ignored, so a later agent can add one without breaking this
     * phone. Lists are bounded; the card shows a handful either way.
     */
    private fun parseProcessRankings(raw: Any?): ProcessRankings? {
        val rankings = raw as? JSONObject ?: return null
        val cpu = parseRankedProcesses(rankings.opt("cpu")) ?: return null
        val ram = parseRankedProcesses(rankings.opt("ram")) ?: return null
        return ProcessRankings(
            cpu,
            ram,
            parseRankedProcesses(rankings.opt("gpu")),
            // Admin ETW only, and tolerant either way: absent, null
            // or malformed is simply no network ranking to offer.
            parseRankedProcesses(rankings.opt("network")),
        )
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
                gpuPercent = process.percentOrNull("gpuPercent"),
                networkDownBytesPerSecond =
                    process.rateOrNull("networkDownBytesPerSecond"),
                networkUpBytesPerSecond =
                    process.rateOrNull("networkUpBytesPerSecond"),
            )
        }
        return processes
    }

    /** More than the card can show; past this a ranking is not one. */
    private const val MAX_RANKED_PROCESSES = 12

    /**
     * The optional GPU report. The block itself is all or nothing:
     * not an object, an availability that is not a boolean, or a
     * history that is not an array of finite numbers are no GPU at
     * all, and the card says the PC is not reporting one. Inside a
     * real block each nullable figure stands on its own, because a
     * driver really can report a level without an engine name or a
     * dedicated total without a shared one: a name is cleaned and
     * bounded like the output device's, a percentage must be a
     * finite number and is held to 0..100, and a memory pair
     * survives only at sane sizes with the used part inside the
     * total, so a broken figure costs its line and never draws a
     * bar past its own whole. History keeps its newest
     * [MAX_GPU_HISTORY] points; more than that is not a desk panel's
     * recent past.
     */
    private fun parseGpu(raw: Any?): GpuState? {
        val gpu = raw as? JSONObject ?: return null
        val available = gpu.opt("available") as? Boolean ?: return null
        val array = gpu.opt("history") as? JSONArray ?: return null
        val history = mutableListOf<Double>()
        for (index in maxOf(0, array.length() - MAX_GPU_HISTORY) until array.length()) {
            val point = (array.opt(index) as? Number)?.toDouble() ?: return null
            if (!point.isFinite()) return null
            history += point.coerceIn(0.0, 100.0)
        }
        val dedicated = gpu.memoryPair("dedicatedUsedBytes", "dedicatedTotalBytes")
        val shared = gpu.memoryPair("sharedUsedBytes", "sharedTotalBytes")
        return GpuState(
            available = available,
            adapterName = gpu.cleanString("adapterName"),
            utilizationPercent = gpu.percentOrNull("utilizationPercent"),
            history = history,
            engineName = gpu.cleanString("engineName"),
            dedicatedUsedBytes = dedicated.first,
            dedicatedTotalBytes = dedicated.second,
            sharedUsedBytes = shared.first,
            sharedTotalBytes = shared.second,
            temperatureCelsius = gpu.temperatureOrNull("temperatureCelsius"),
        )
    }

    /** One used/total pair, each sane alone and the used inside the total. */
    private fun JSONObject.memoryPair(usedKey: String, totalKey: String): Pair<Long?, Long?> {
        val used = nullableLong(usedKey)?.takeIf { it in 0L..MAX_GPU_BYTES }
        val total = nullableLong(totalKey)?.takeIf { it in 1L..MAX_GPU_BYTES }
        return if (used != null && total != null && used > total) {
            null to null
        } else {
            used to total
        }
    }

    /** Two minutes of one-second polls; the graph reads no further back. */
    private const val MAX_GPU_HISTORY = 120

    /** A pebibyte: past this a graphics memory figure is not one. */
    private const val MAX_GPU_BYTES = 1L shl 50

    /**
     * The optional per-app audio. Not an object, an availability
     * that is not a boolean, or sessions that are not an array are
     * no mixer at all, and the card says so. Inside the array one
     * bad entry costs only itself, duplicates with it, rather than
     * one odd app taking every slider away: a session needs an
     * opaque id in a shape worth sending back, a bounded name, a
     * numeric level held to 0..100 and real muted and active
     * booleans. At most [MAX_APP_AUDIO_SESSIONS] are read; the card
     * scrolls, but a mixer is not a phone book.
     */
    private fun parseAppAudio(raw: Any?): AppAudioState? {
        val audio = raw as? JSONObject ?: return null
        val available = audio.opt("available") as? Boolean ?: return null
        val array = audio.opt("sessions") as? JSONArray ?: return null
        val sessions = mutableListOf<AppAudioSession>()
        for (index in 0 until minOf(array.length(), MAX_APP_AUDIO_SESSIONS)) {
            val session = array.opt(index) as? JSONObject ?: continue
            val id = opaqueId(session.opt("id")) ?: continue
            val name = session.cleanString("name") ?: continue
            val level = session.nullableInt("level") ?: continue
            val muted = session.opt("muted") as? Boolean ?: continue
            val active = session.opt("active") as? Boolean ?: continue
            if (sessions.any { it.id == id }) continue
            sessions += AppAudioSession(
                id = id,
                name = name,
                level = level.coerceIn(0, 100),
                muted = muted,
                active = active,
            )
        }
        return AppAudioState(
            available = available,
            deviceName = audio.cleanString("deviceName"),
            sessions = sessions,
        )
    }

    private const val MAX_APP_AUDIO_SESSIONS = 64

    /**
     * What the PC says one app's volume is after a change it took:
     * its own ok, the opaque id, a level inside 0..100 and a real
     * mute boolean. Anything else is an answer this phone will not
     * dress up as a success.
     */
    fun parseAppVolumeUpdate(body: String): AppVolumeUpdate {
        val root = jsonObject(body)
        val id = opaqueId(root.opt("id"))
        val level = root.nullableInt("level")
        val muted = root.opt("muted") as? Boolean
        if (root.opt("ok") != true || id == null || level == null || muted == null) {
            throw AgentException("The PC sent an app volume answer this phone will not use.")
        }
        return AppVolumeUpdate(id, level.coerceIn(0, 100), muted)
    }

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
            val id = opaqueId(session.opt("id")) ?: continue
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
            selectedId = opaqueId(report.opt("selectedId"))
                ?.takeIf { selected -> sessions.any { it.id == selected } },
            sessions = sessions,
        )
    }

    /**
     * An opaque session id — a media session's or an app audio
     * session's — in a shape worth sending back: a real
     * string, not blank, no controls, bounded. It is never trimmed or
     * rewritten; only an id the agent issued, exactly as issued, can
     * ever go back to it.
     */
    internal fun opaqueId(raw: Any?): String? =
        (raw as? String)?.takeIf {
            it.isNotBlank() &&
                it.length <= MAX_OPAQUE_ID_LENGTH &&
                it.none { character -> character.isISOControl() }
        }

    /** More sources than a desk has; past this the rest are not read. */
    private const val MAX_MEDIA_SESSIONS = 16

    private const val MAX_OPAQUE_ID_LENGTH = 512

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

    /**
     * A reported temperature: a finite number inside 0..125 C, the
     * sanity both sides apply, or null. Outside that it is not a
     * temperature a desk panel will show, whatever sent it.
     */
    private fun JSONObject.temperatureOrNull(key: String): Double? =
        (opt(key) as? Number)?.toDouble()
            ?.takeIf { it.isFinite() && it in 0.0..125.0 }

    /** A per-app network rate: a finite, sane number of bytes a second. */
    private fun JSONObject.rateOrNull(key: String): Double? =
        (opt(key) as? Number)?.toDouble()
            ?.takeIf { it.isFinite() && it in 0.0..1_000_000_000_000.0 }

    /** A reported percentage: a finite number, held to the scale it is on. */
    private fun JSONObject.percentOrNull(key: String): Double? =
        (opt(key) as? Number)?.toDouble()
            ?.takeIf { it.isFinite() }
            ?.coerceIn(0.0, 100.0)

    private fun doubles(array: JSONArray): List<Double> =
        (0 until array.length()).map { array.getDouble(it).finite() }

    private fun <T> objects(array: JSONArray, parse: (JSONObject) -> T): List<T> =
        (0 until array.length()).map { parse(array.getJSONObject(it)) }
}
