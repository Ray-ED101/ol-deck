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
 * ranks are here: a later metric joins this list when the agent can
 * report it honestly, and until then the card offers nothing it
 * cannot show.
 */
enum class ProcessSort { CPU, RAM }

/** A stored sort made safe; anything unrecognised is the shipped CPU. */
fun processSortFromStored(stored: String?): ProcessSort =
    ProcessSort.entries.firstOrNull { it.name == stored } ?: ProcessSort.CPU

/**
 * The sorts worth offering for one report. Without rankings (an older
 * agent) there is no RAM option at all, rather than a CPU list
 * re-sorted on the phone pretending to be the PC's top memory.
 */
fun availableProcessSorts(rankings: ProcessRankings?): List<ProcessSort> =
    if (rankings == null) listOf(ProcessSort.CPU) else ProcessSort.entries

/** The chosen sort, held to what this report can really show. */
fun effectiveProcessSort(requested: ProcessSort, rankings: ProcessRankings?): ProcessSort =
    if (requested in availableProcessSorts(rankings)) requested else ProcessSort.CPU

/**
 * The processes for one sort, in the PC's own ranking. CPU falls back
 * to the plain process list every agent sends; RAM exists only when
 * the agent ranked it.
 */
fun processesForSort(
    processes: List<ProcessState>,
    rankings: ProcessRankings?,
    sort: ProcessSort,
): List<ProcessState> = when (effectiveProcessSort(sort, rankings)) {
    ProcessSort.CPU -> rankings?.cpu ?: processes
    ProcessSort.RAM -> rankings?.ram.orEmpty()
}
