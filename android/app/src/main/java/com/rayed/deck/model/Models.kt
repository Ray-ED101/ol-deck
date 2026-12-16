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

data class ProcessState(
    val name: String,
    val cpuPercent: Double,
    val memoryBytes: Long,
    /** The PC's GPU use for this app, or null when it reports none. */
    val gpuPercent: Double? = null,
    /**
     * This app's real network rates, only when the PC can measure
     * them per process (an admin agent's ETW); null otherwise,
     * never a guessed share of the whole connection.
     */
    val networkDownBytesPerSecond: Double? = null,
    val networkUpBytesPerSecond: Double? = null,
)

/**
 * The agent's true top processes per metric, when it is new enough to
 * rank them: [ram] is grouped and ranked by memory on the PC, never
 * the CPU list re-sorted on the phone and passed off as top memory.
 * Absent or malformed rankings are null whole (net/JsonParsing.kt), and
 * a metric a later agent adds is simply ignored until the panel can
 * show it honestly. [gpu] is the same idea from a v0.7 agent, and
 * null — not an empty list — when the PC cannot rank GPU use, so the
 * card can tell "no such measurement" from "nothing using it".
 */
data class ProcessRankings(
    val cpu: List<ProcessState>,
    val ram: List<ProcessState>,
    val gpu: List<ProcessState>? = null,
    /**
     * The network ranking, or null when the PC cannot rank per-app
     * network use — a non-admin or older agent included. The phone
     * offers no Network sort without it, exactly like GPU.
     */
    val network: List<ProcessState>? = null,
)

/**
 * The PC's graphics adapter, appended by a v0.7 agent. [available] is
 * the PC's own word that it has GPU data; [utilizationPercent] and
 * every name and memory figure are still nullable on their own,
 * because a driver can report a level without an engine name, or a
 * dedicated total without a shared one, and the panel shows only
 * what arrived rather than filling the gaps in. [history] is the
 * real recent utilisation, bounded at the boundary.
 */
data class GpuState(
    val available: Boolean,
    val adapterName: String? = null,
    val utilizationPercent: Double? = null,
    val history: List<Double> = emptyList(),
    val engineName: String? = null,
    val dedicatedUsedBytes: Long? = null,
    val dedicatedTotalBytes: Long? = null,
    val sharedUsedBytes: Long? = null,
    val sharedTotalBytes: Long? = null,
    /** A trustworthy temperature in Celsius, or null — never a guess. */
    val temperatureCelsius: Double? = null,
)

/**
 * One app's audio session on the PC's output device. [id] is opaque:
 * the phone only ever sends back an id the agent issued here, with a
 * level or a mute and nothing else. [active] is whether the PC says
 * the app is making sound now; a quiet session keeps its slider.
 */
data class AppAudioSession(
    val id: String,
    val name: String,
    val level: Int,
    val muted: Boolean,
    val active: Boolean,
)

/**
 * Per-app audio on the PC, appended by a v0.7 agent. [available] is
 * false when the PC has no output device to mix; an available mixer
 * with no sessions is simply a quiet PC.
 */
data class AppAudioState(
    val available: Boolean,
    val deviceName: String? = null,
    val sessions: List<AppAudioSession> = emptyList(),
)

/** What the PC says one app's volume is now, after a change it took. */
data class AppVolumeUpdate(val id: String, val level: Int, val muted: Boolean)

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

/** One display; [id] is opaque 32-hex, brightness null when unreadable. */
data class DisplayState(
    val id: String,
    val name: String,
    val brightness: Int?,
    val available: Boolean,
    val kind: String,
)

/** One pinned taskbar app, by opaque id only; no path ever reaches here. */
data class TaskbarAppState(val id: String, val label: String, val running: Boolean)

/**
 * One PC-approved custom app and whether it is running (v0.7.7).
 * [running] is null only when the PC cannot read it reliably; the
 * tile then carries no highlight rather than a guessed one.
 */
data class PcAppRunningState(val id: String, val label: String, val running: Boolean?)

/**
 * One fixed Windows control; [active] null unless reliably readable,
 * and [detail] the PC's short honest label where one is needed — a
 * VPN connection's name, "Priority only", "Device off", "No Wi-Fi".
 */
data class WindowsControlState(
    val id: String,
    val available: Boolean,
    val active: Boolean?,
    val detail: String? = null,
)

data class AudioDeviceState(val id: String, val name: String, val current: Boolean)

/**
 * The PC's screen recording, appended by a v0.7.8 agent: the opaque
 * id of the built-in start/stop recording command, and whether a
 * recording is really running. [active] is null when the PC cannot
 * tell — never inferred from our own tap — and only a true ever
 * highlights the matching command tile.
 */
data class ScreenRecordingState(val commandId: String, val active: Boolean?)

data class AudioDevicesState(
    val outputs: List<AudioDeviceState>,
    val inputs: List<AudioDeviceState>,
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
    /** The PC's GPU, or null from an older agent. */
    val gpu: GpuState? = null,
    /** Per-app audio on the PC, or null from an older agent. */
    val appAudio: AppAudioState? = null,
    /**
     * The CPU's temperature in Celsius, only when the PC has a source
     * worth trusting; null from an older agent or a PC without one, and
     * the cards then show no temperature at all rather than a bogus one.
     */
    val cpuTemperatureCelsius: Double? = null,
    /** v0.7.5 additions; null from an older agent, never invented. */
    val displays: List<DisplayState>? = null,
    val taskbarApps: List<TaskbarAppState>? = null,
    val windowsControls: List<WindowsControlState>? = null,
    val audioDevices: AudioDevicesState? = null,
    /**
     * v0.7.7: the PC-approved custom apps with running state, or null
     * when an older agent sends none or enumeration failed whole.
     */
    val pcApps: List<PcAppRunningState>? = null,
    /**
     * Fixed action id -> running, for the actions that launch an app.
     * A null value (or no entry, from an older agent) is "not reliably
     * readable", never a guessed false.
     */
    val actionRunning: Map<String, Boolean?> = emptyMap(),
    /**
     * Whether [windowsControls] came from an agent new enough to send
     * the v0.7.7 detail field. An older agent's controls opened
     * Settings pages, so its toggles must never be offered as toggles.
     */
    val windowsControlsCurrent: Boolean = false,
    /** The real processor name Windows gives, or null (older agent too). */
    val cpuName: String? = null,
    /** Screen recording as the PC reads it, or null from an older agent. */
    val screenRecording: ScreenRecordingState? = null,
    /**
     * Whether the agent is running as administrator, or null from
     * an older agent that never said. The agent ships as two full
     * programs and the user runs either; the phone only reports
     * which one answered, and never guesses.
     */
    val agentAdmin: Boolean? = null,
) {
    fun isAvailable(actionId: String): Boolean = actions[actionId] == true
}

/**
 * One program chosen at the PC, as the phone may see it: an opaque id
 * and a label. Never a path or an argument, and a launch names the id
 * and nothing else.
 */
data class PcApp(val id: String, val label: String)

/**
 * The PC's answer to a fixed action: whether it took it, its own
 * words, and — for an app action on a current agent — the running
 * state it read back. Null is a non-app, an older agent, or a state
 * it cannot read reliably.
 */
data class ActionResult(val ok: Boolean, val message: String, val running: Boolean?)

/** The PC's answer to a custom-app toggle, running read back after it. */
data class PcAppToggleResult(
    val ok: Boolean,
    val id: String,
    val running: Boolean?,
    val message: String,
)

/** The PC's answer to a Windows control, active read back after it. */
data class WindowsControlResult(val ok: Boolean, val message: String, val active: Boolean?)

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

    /**
     * The fixed actions that truly launch an app: a current agent
     * toggles these (tap closed opens, tap running closes gracefully)
     * and reports their running state. Mute, lock, sleep, display-off
     * and media are not apps and keep their shipped behaviour.
     */
    val appIds = setOf(
        CHROME, BRAVE, EDGE, VSCODE, FILES, PREMIERE, PHOTOSHOP,
        NOTEPAD, CALCULATOR, TASK_MANAGER, SETTINGS,
    )
}

/**
 * The nine fixed Windows controls. Location, Night light, VPN and
 * Focus assist are real toggles on a current agent when Windows
 * allows them; Network is a toggle in name only until a safe route
 * exists, so the PC reports it unavailable rather than risking the
 * connection carrying ol-deck; All settings, Connect, Project and
 * Screen snip are actions, not on/off, and are labelled as what they
 * really do.
 */
data class WindowsControl(
    val id: String,
    val title: String,
    val subtitle: String,
    val toggle: Boolean,
)

object WindowsControls {
    val catalogue = listOf(
        WindowsControl("location", "Location", "Location services", true),
        WindowsControl("night-light", "Night light", "Warmer display", true),
        WindowsControl("all-settings", "All settings", "Opens Settings", false),
        WindowsControl("network", "Network", "Network connection", true),
        WindowsControl("connect", "Connect", "Win+K · opens Connect", false),
        WindowsControl("project", "Project", "Win+P · opens Project", false),
        WindowsControl("vpn", "VPN", "Windows VPN", true),
        WindowsControl("focus-assist", "Focus assist", "Quieter notifications", true),
        WindowsControl("screen-snip", "Screen snip", "Win+Shift+S", false),
    )

    fun byId(id: String?): WindowsControl? = catalogue.firstOrNull { it.id == id }
}
