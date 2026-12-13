package com.rayed.deck.model

// Protocol v1 shapes, mirroring the agent's Dtos.cs. The phone only ever
// displays these and sends fixed action ids back; it never sends commands.

data class MemoryState(val totalBytes: Long, val usedBytes: Long)

data class NetworkState(
    val downBytesPerSecond: Double,
    val upBytesPerSecond: Double,
    val historyDownBytesPerSecond: List<Double>,
)

data class DiskState(
    val name: String,
    val label: String,
    val totalBytes: Long,
    val freeBytes: Long,
)

data class ProcessState(val name: String, val cpuPercent: Double, val memoryBytes: Long)

data class VolumeState(val available: Boolean, val level: Int, val muted: Boolean)

/** Title/artist are null when nothing is playing; the UI says so honestly. */
data class MediaState(
    val available: Boolean,
    val title: String?,
    val artist: String?,
    val isPlaying: Boolean,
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
) {
    fun isAvailable(actionId: String): Boolean = actions[actionId] == true
}

data class Pairing(val baseUrl: String, val token: String, val hostName: String)

/** A fixed agent action as shown on the panel. Ids are the agent's allowlist. */
data class DeckAction(val id: String, val title: String, val subtitle: String, val letter: String)

object Actions {
    const val CHROME = "chrome"
    const val VSCODE = "vscode"
    const val FILES = "files"
    const val LOCK_PC = "lock-pc"
    const val MEDIA_PREVIOUS = "media-previous"
    const val MEDIA_PLAY_PAUSE = "media-play-pause"
    const val MEDIA_NEXT = "media-next"

    /** The four Home shortcuts from the approved mockup. */
    val homeShortcuts = listOf(
        DeckAction(CHROME, "Chrome", "Open browser", "C"),
        DeckAction(VSCODE, "VS Code", "Start coding", "V"),
        DeckAction(FILES, "Files", "File Explorer", "F"),
        DeckAction(LOCK_PC, "Lock PC", "Secure Windows", "L"),
    )

    /** Every real v0.1 control, and nothing the agent cannot do. */
    val controls = listOf(
        DeckAction(CHROME, "Chrome", "Open browser", "C"),
        DeckAction(VSCODE, "VS Code", "Start coding", "V"),
        DeckAction(FILES, "Files", "File Explorer", "F"),
        DeckAction("premiere", "Premiere", "Edit video", "P"),
        DeckAction("task-manager", "Task Manager", "Processes on the PC", "T"),
        DeckAction("settings", "Settings", "Windows settings", "S"),
        DeckAction("mute-volume", "Mute", "Toggle PC sound", "M"),
        DeckAction(LOCK_PC, "Lock PC", "Secure Windows", "L"),
    )
}
