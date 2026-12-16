package com.rayed.deck.util

import com.rayed.deck.model.ProcessRankings
import com.rayed.deck.model.ProcessState
import java.util.Locale
import kotlin.math.roundToInt

/**
 * How top processes read on the panel. Display only: grouping processes
 * by app is the agent's job, and nothing here changes what was reported.
 */

/**
 * One decimal under 10%, a whole number at or above it, so a quiet app
 * reads "0.4%" instead of a misleading "0%" and a busy one stays short.
 *
 * The choice is made on the rounded value, the same rule as the usage
 * colours: 9.96% rounds to 10 and reads "10%", never "10.0%".
 */
fun formatProcessCpu(percent: Double): String {
    val clamped = if (percent.isFinite()) percent.coerceIn(0.0, 100.0) else 0.0
    val oneDecimal = (clamped * 10.0).roundToInt() / 10.0
    return if (oneDecimal < 10.0) {
        String.format(Locale.US, "%.1f%%", oneDecimal)
    } else {
        "${clamped.roundToInt()}%"
    }
}

/**
 * Process names the panel knows, keyed by the lowercased Windows process
 * name without ".exe". Only names that are certainly that app; anything
 * not listed keeps its own name.
 */
private val FRIENDLY_NAMES = mapOf(
    "chrome" to "Chrome",
    "brave" to "Brave",
    "msedge" to "Edge",
    "firefox" to "Firefox",
    "opera" to "Opera",
    "vivaldi" to "Vivaldi",
    "explorer" to "Explorer",
    "taskmgr" to "Task Manager",
    "systemsettings" to "Settings",
    "windowsterminal" to "Terminal",
    "wt" to "Terminal",
    "powershell" to "PowerShell",
    "pwsh" to "PowerShell",
    "cmd" to "Command Prompt",
    "notepad" to "Notepad",
    "mspaint" to "Paint",
    "dwm" to "Desktop Window Manager",
    "svchost" to "Service Host",
    "runtimebroker" to "Runtime Broker",
    "searchhost" to "Windows Search",
    "startmenuexperiencehost" to "Start Menu",
    "code" to "VS Code",
    "devenv" to "Visual Studio",
    "idea64" to "IntelliJ IDEA",
    "studio64" to "Android Studio",
    "pycharm64" to "PyCharm",
    "python" to "Python",
    "pythonw" to "Python",
    "node" to "Node.js",
    "java" to "Java",
    "javaw" to "Java",
    "whatsapp" to "WhatsApp",
    "whatsapp.root" to "WhatsApp",
    "discord" to "Discord",
    "spotify" to "Spotify",
    "telegram" to "Telegram",
    "slack" to "Slack",
    "zoom" to "Zoom",
    "ms-teams" to "Teams",
    "teams" to "Teams",
    "steam" to "Steam",
    "epicgameslauncher" to "Epic Games",
    "obs64" to "OBS Studio",
    "obs32" to "OBS Studio",
    "adobe premiere pro" to "Premiere Pro",
    "photoshop" to "Photoshop",
    "illustrator" to "Illustrator",
    "afterfx" to "After Effects",
    "capcut" to "CapCut",
    "figma" to "Figma",
    "notion" to "Notion",
    "winword" to "Word",
    "excel" to "Excel",
    "powerpnt" to "PowerPoint",
    "outlook" to "Outlook",
    "onenote" to "OneNote",
    "vlc" to "VLC",
    "qbittorrent" to "qBittorrent",
)

/**
 * A process name as a person would say it: a known app by its real name,
 * and anything else exactly as reported, with only a trailing ".exe"
 * taken off. Unknown names are never recased, respaced or truncated
 * here, so they stay recognisable.
 */
fun friendlyProcessName(raw: String): String {
    val trimmed = raw.trim()
    val name = if (trimmed.endsWith(".exe", ignoreCase = true)) {
        trimmed.dropLast(4).trimEnd()
    } else {
        trimmed
    }
    if (name.isEmpty()) return trimmed
    return FRIENDLY_NAMES[name.lowercase(Locale.US)] ?: name
}

/**
 * What the top-processes card can rank by. Only metrics the PC really
 * ranks are here: GPU joined when a v0.7 agent could report it
 * honestly, and the card still offers nothing a given report cannot
 * show. The stored name is the whole persistence, so a sort saved by
 * an older panel reads exactly as it did.
 */
enum class ProcessSort { CPU, RAM, GPU, NETWORK }

/** A sort chip's short name; the card's header has rows to protect. */
fun processSortLabel(sort: ProcessSort): String = when (sort) {
    ProcessSort.NETWORK -> "NET"
    else -> sort.name
}

/**
 * One app's network rates, in the connection's own unit: both
 * directions where the PC measured them, an honest dash for a
 * direction it did not, and one dash whole when it measured neither.
 */
fun formatProcessNetwork(
    downBytesPerSecond: Double?,
    upBytesPerSecond: Double?,
    unit: NetworkRateUnit = NetworkRateUnit.MEGABITS,
): String {
    if (downBytesPerSecond == null && upBytesPerSecond == null) return "—"
    fun rate(value: Double?): String =
        value?.let { Format.networkRate(it, unit) } ?: "—"
    return "↓${rate(downBytesPerSecond)} ↑${rate(upBytesPerSecond)} ${unit.label}"
}

/** A stored sort made safe; anything unrecognised is the shipped CPU. */
fun processSortFromStored(stored: String?): ProcessSort =
    ProcessSort.entries.firstOrNull { it.name == stored } ?: ProcessSort.CPU

/**
 * The sorts worth offering for one report. Without rankings (an older
 * agent) there is no RAM option at all, rather than a CPU list
 * re-sorted on the phone pretending to be the PC's top memory.
 */
fun availableProcessSorts(rankings: ProcessRankings?): List<ProcessSort> {
    if (rankings == null) return listOf(ProcessSort.CPU)
    // Null is a PC that cannot rank that metric — GPU without a
    // driver reading, network without an admin agent's ETW; an
    // empty list is one that can, with nothing using it, and keeps
    // its option. Each stands on its own report.
    return listOf(ProcessSort.CPU, ProcessSort.RAM) +
        listOfNotNull(
            ProcessSort.GPU.takeIf { rankings.gpu != null },
            ProcessSort.NETWORK.takeIf { rankings.network != null },
        )
}

/**
 * The chosen sort, held to what this report can really show. Only
 * the showing falls back: the stored choice is the caller's and is
 * never rewritten here, so a GPU choice whose ranking vanishes for
 * a poll — or until the agent is updated again — is still the
 * choice when the ranking comes back.
 */
fun effectiveProcessSort(requested: ProcessSort, rankings: ProcessRankings?): ProcessSort =
    if (requested in availableProcessSorts(rankings)) requested else ProcessSort.CPU

/**
 * The processes for one sort, in the PC's own ranking. CPU falls back
 * to the plain process list every agent sends; RAM and GPU exist
 * only when the agent ranked them.
 */
fun processesForSort(
    processes: List<ProcessState>,
    rankings: ProcessRankings?,
    sort: ProcessSort,
): List<ProcessState> = when (effectiveProcessSort(sort, rankings)) {
    ProcessSort.CPU -> rankings?.cpu ?: processes
    ProcessSort.RAM -> rankings?.ram.orEmpty()
    ProcessSort.GPU -> rankings?.gpu.orEmpty()
    ProcessSort.NETWORK -> rankings?.network.orEmpty()
}
