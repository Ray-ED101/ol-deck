package com.rayed.deck.model

// Protocol v1 shapes, mirroring the agent's Dtos.cs. The phone only ever
// displays these and sends fixed action ids and opaque ids the agent
// issued back; it never sends shell text, paths or key sequences.
// Fields an older agent does not send are null or false here, never
// invented, so a new panel keeps working against an old agent.

data class MemoryState(val totalBytes: Long, val usedBytes: Long)

data class NetworkState(
    val downBytesPerSecond: Double,
    val upBytesPerSecond: Double,
    val historyDownBytesPerSecond: List<Double>,
    /** The PC's measured ping, or null when it has none or is too old. */
    val pingMs: Int? = null,
)

data class DiskState(
    val name: String,
    val label: String,
    val totalBytes: Long,
    val freeBytes: Long,
)

data class ProcessState(val name: String, val cpuPercent: Double, val memoryBytes: Long)

/**
 * The agent's true top processes per metric, when it is new enough to
 * rank them: [ram] is grouped and ranked by memory on the PC, never
 * the CPU list re-sorted on the phone and passed off as top memory.
 * Absent or malformed rankings are null whole (net/JsonParsing.kt), and
 * a metric a later agent adds is simply ignored until the panel can
 * show it honestly.
 */
data class ProcessRankings(val cpu: List<ProcessState>, val ram: List<ProcessState>)

/** [deviceName] is the PC's real output device, when the agent reports one. */
data class VolumeState(
    val available: Boolean,
    val level: Int,
    val muted: Boolean,
    val deviceName: String? = null,
)

/**
 * Title/artist are null when nothing is playing; the UI says so honestly.
 * [artworkId] is a validated lowercase hex SHA-256 naming the current
 * artwork, or null when there is none or the agent is too old to send it;
 * the image itself is fetched separately, only when the id changes.
 *
 * [positionMs] and [durationMs] are the timeline the PC reported, already
 * sanitised at the boundary (a real duration, a position inside it), or
 * null when the playing app reports no timeline or the agent predates it.
 * [canSeek] is true only when the PC says the app accepts seeking and a
 * timeline exists to seek within.
 */
data class MediaState(
    val available: Boolean,
    val title: String?,
    val artist: String?,
    val isPlaying: Boolean,
    val artworkId: String?,
    val positionMs: Long? = null,
    val durationMs: Long? = null,
    val canSeek: Boolean = false,
)

/** How the PC chose the session [MediaState] describes. */
enum class MediaSelectionMode { AUTO, PINNED }

/**
 * One media session the PC can show. [id] is opaque: the phone only
 * ever sends back an id the agent issued here, never one it made up,
 * and never tries to read an app or a command out of it. [appName] is
 * the PC's display name for the app; title and artist are null when
 * the app reports none.
 */
data class MediaSessionState(
    val id: String,
    val appName: String,
    val title: String?,
    val artist: String?,
    val isPlaying: Boolean,
)

/**
 * Every media session on the PC and which one the card is showing,
 * appended by a v0.3.4 agent. [selectedId] is null when no listed
 * session is the selected one; the plain media field is the selected
 * session either way, in the shape every agent has always sent.
 */
data class MediaSessionsState(
    val mode: MediaSelectionMode,
    val selectedId: String?,
    val sessions: List<MediaSessionState>,
)

data class DeckState(
    val hostName: String,
    val uptimeSeconds: Long,
    val cpuPercent: Double,
    val cpuHistory: List<Double>,
    val memory: MemoryState,
    val network: NetworkState,
    val disks: List<DiskState>,
    val processes: List<ProcessState>,
    val volume: VolumeState,
    val media: MediaState,
    /** Fixed action id -> whether the PC can run it right now. */
    val actions: Map<String, Boolean>,
    /** Per-metric process rankings, or null from an older agent. */
    val processRankings: ProcessRankings? = null,
    /** The PC's media sessions, or null from an older agent. */
    val mediaSessions: MediaSessionsState? = null,
) {
    fun isAvailable(actionId: String): Boolean = actions[actionId] == true
}

/**
 * One program chosen at the PC, as the phone may see it: an opaque id
 * and a label. Never a path or an argument, and a launch names the id
 * and nothing else.
 */
data class PcApp(val id: String, val label: String)

/** Whether a command was built into Windows or set up as a hotkey. */
enum class PcCommandKind { BUILTIN, HOTKEY }

/**
 * One command set up on the PC, as the phone may see it: an opaque id,
 * a label, whether it is a built-in Windows shortcut or a custom
 * hotkey stored agent-side, a display detail such as "Win+Shift+S",
 * and a drawn-icon name. Never shell text, a path, an argument or a
 * key sequence the phone could replay; running one names the id and
 * nothing else.
 */
data class PcCommand(
    val id: String,
    val label: String,
    val kind: PcCommandKind,
    val detail: String? = null,
    val icon: String? = null,
)

data class Pairing(val baseUrl: String, val token: String, val hostName: String)

/** A fixed agent action as shown on the panel. Ids are the agent's allowlist. */
data class DeckAction(val id: String, val title: String, val subtitle: String)

object Actions {
    const val CHROME = "chrome"
    const val BRAVE = "brave"
    const val EDGE = "edge"
    const val VSCODE = "vscode"
    const val FILES = "files"
    const val PREMIERE = "premiere"
    const val PHOTOSHOP = "photoshop"
    const val NOTEPAD = "notepad"
    const val CALCULATOR = "calculator"
    const val TASK_MANAGER = "task-manager"
    const val SETTINGS = "settings"
    const val MUTE_VOLUME = "mute-volume"
    const val LOCK_PC = "lock-pc"
    const val SLEEP_PC = "sleep-pc"
    const val DISPLAY_OFF = "display-off"
    const val MEDIA_PREVIOUS = "media-previous"
    const val MEDIA_PLAY_PAUSE = "media-play-pause"
    const val MEDIA_NEXT = "media-next"

    /**
     * Every fixed action a tile can run, in the order the editor's add
     * sheet lists them; where a tile sits is the layout's business
     * (util/PanelLayout.kt).
     * Nothing the agent cannot do, and no shutdown or restart. An older
     * agent simply never reports the newer ids, so those tiles read as
     * not on the PC until it is updated.
     */
    val catalogue = listOf(
        DeckAction(CHROME, "Chrome", "Open browser"),
        DeckAction(BRAVE, "Brave", "Open browser"),
        DeckAction(EDGE, "Edge", "Open browser"),
        DeckAction(VSCODE, "VS Code", "Start coding"),
        DeckAction(FILES, "Files", "File Explorer"),
        DeckAction(PREMIERE, "Premiere", "Edit video"),
        DeckAction(PHOTOSHOP, "Photoshop", "Edit photos"),
        DeckAction(NOTEPAD, "Notepad", "Quick notes"),
        DeckAction(CALCULATOR, "Calculator", "Do the maths"),
        DeckAction(TASK_MANAGER, "Task Manager", "Processes on the PC"),
        DeckAction(SETTINGS, "Settings", "Windows settings"),
        DeckAction(MUTE_VOLUME, "Mute", "Toggle PC sound"),
        DeckAction(LOCK_PC, "Lock PC", "Secure Windows"),
        DeckAction(SLEEP_PC, "Sleep PC", "Put Windows to sleep"),
        DeckAction(DISPLAY_OFF, "Display Off", "Turn the screens off"),
    )

    /** The eight tiles the panel shipped with; also the layout reset. */
    val defaultControlIds = listOf(
        CHROME, VSCODE, FILES, PREMIERE, TASK_MANAGER, SETTINGS, MUTE_VOLUME, LOCK_PC,
    )

    /** The four Home shortcuts the panel shipped with; also the layout reset. */
    val defaultHomeShortcutIds = listOf(CHROME, VSCODE, FILES, LOCK_PC)

    /** Controls worth a confirmation before anything is sent. */
    val confirmedIds = setOf(LOCK_PC, SLEEP_PC, DISPLAY_OFF)
}
