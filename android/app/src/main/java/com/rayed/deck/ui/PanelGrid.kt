package com.rayed.deck.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.key
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.PcApp
import com.rayed.deck.model.PcCommand
import com.rayed.deck.net.CiRun
import com.rayed.deck.net.GitHubRepo
import com.rayed.deck.util.Format
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.LAYOUT_COLUMNS
import com.rayed.deck.util.LAYOUT_ROWS
import com.rayed.deck.util.NoteLine
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.PhoneBattery
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.noteLines
import com.rayed.deck.util.tileTitle
import com.rayed.deck.util.usedPercent
import com.rayed.deck.util.usageLevel

/**
 * A saved layout on screen, and every tile it can contain.
 *
 * The grid is pitch-based: one 10dp seam is part of each cell's pitch,
 * so neighbouring tiles always share the shipped gap and a tile grown
 * by a cell grows by exactly one pitch. The editor (ui/LayoutEditor.kt)
 * places the same tiles through the same metrics, which is what makes
 * it WYSIWYG rather than a diagram of the panel.
 */

val GRID_GAP = 10.dp

class GridMetrics(val width: Dp, val height: Dp) {
    val pitchX: Dp = (width + GRID_GAP) / LAYOUT_COLUMNS
    val pitchY: Dp = (height + GRID_GAP) / LAYOUT_ROWS
    fun left(rect: GridRect): Dp = pitchX * rect.column
    fun top(rect: GridRect): Dp = pitchY * rect.row
    fun tileWidth(rect: GridRect): Dp = pitchX * rect.width - GRID_GAP
    fun tileHeight(rect: GridRect): Dp = pitchY * rect.height - GRID_GAP
}

fun Modifier.gridRect(metrics: GridMetrics, rect: GridRect): Modifier = this
    .offset(x = metrics.left(rect), y = metrics.top(rect))
    .size(width = metrics.tileWidth(rect), height = metrics.tileHeight(rect))

@Composable
fun GridBox(
    modifier: Modifier = Modifier,
    content: @Composable BoxScope.(GridMetrics) -> Unit,
) {
    BoxWithConstraints(modifier) {
        val metrics = GridMetrics(maxWidth, maxHeight)
        Box(Modifier.fillMaxSize()) { content(metrics) }
    }
}

/** What the PC last said about its chosen programs. */
sealed interface PcAppsState {
    data object Loading : PcAppsState

    /** An agent with no such route: tiles are not on offer, not empty. */
    data object Unsupported : PcAppsState

    /** The PC could not be asked; nothing is claimed about its apps. */
    data object Unavailable : PcAppsState

    data class Ready(val apps: List<PcApp>) : PcAppsState
}

/** What the PC last said about the commands set up there. */
sealed interface CommandsState {
    data object Loading : CommandsState

    /** An agent with no such route: tiles are not on offer, not empty. */
    data object Unsupported : CommandsState

    /** The PC could not be asked; nothing is claimed about its commands. */
    data object Unavailable : CommandsState

    data class Ready(val commands: List<PcCommand>) : CommandsState
}

/**
 * Everything a tile may need, owned by the panel and handed down
 * whole. The editor copies it with the logos picked since it opened,
 * over the report it froze.
 */
data class TileContext(
    val state: DeckState,
    val artwork: ImageBitmap?,
    val settings: PanelSettings,
    val ciRepo: GitHubRepo?,
    val ciRun: CiRun?,
    val receivedAtMs: Long,
    val battery: PhoneBattery?,
    val pcApps: PcAppsState,
    val commands: CommandsState,
    /** The PC's extracted icons, by opaque app id. */
    val pcAppIcons: Map<String, ImageBitmap> = emptyMap(),
    /** Logos picked on the phone, by the id a layout stores. */
    val customLogos: Map<String, ImageBitmap> = emptyMap(),
    val processSort: ProcessSort,
    val onProcessSortChange: (ProcessSort) -> Unit,
    val runAction: RunAction,
    val launchPcApp: (PcApp) -> Unit,
    /** One command by opaque id, with the tile's name for a blank answer. */
    val runCommand: (String, String) -> Unit,
    /** A disabled tile's reason, in the panel's feedback pill. */
    val showFeedback: (String) -> Unit,
    val setVolume: (Int, Boolean) -> Unit,
    val onSeek: (Long, () -> Unit) -> Unit,
    // A drag starting or ending on one card, reported on the change
    // only: duplicates each hold their own finger, and the panel
    // counts the drags rather than trusting one shared boolean a
    // second card could clear from under the first.
    val onVolumeInteracting: (Boolean) -> Unit,
    val onSeekInteracting: (Boolean) -> Unit,
    val pendingActions: Set<String>,
    val pendingPcApps: Set<String>,
    val pendingCommands: Set<String>,
    val onConfirmRequest: (String) -> Unit,
    val mediaGraceEpoch: Int,
    val mediaSwitchPending: Boolean,
    val onMediaSwitchRequest: () -> Unit,
)

@Composable
fun PanelGrid(layout: PageLayout, context: TileContext, modifier: Modifier = Modifier) {
    GridBox(modifier) { metrics ->
        layout.tiles.forEach { tile ->
            // Keyed by instance, so a card's own remembered state — a
            // volume drag, a seek grace, a clock — follows that tile
            // through an edit or a sync and never lands on a duplicate
            // of the same kind that took its place in the list.
            key(tile.id) {
                TileContent(
                    tile,
                    context,
                    metrics.tileWidth(tile.rect),
                    metrics.tileHeight(tile.rect),
                    Modifier.gridRect(metrics, tile.rect),
                )
            }
        }
    }
}

/**
 * One tile at the size the grid gave it. The measured size decides the
 * adaptive cuts — artwork, CI, a device name, process rows — so a card
 * made small loses its quietest lines on any phone, not at a span that
 * only meant something on one.
 */
@Composable
fun TileContent(
    tile: PanelTile,
    context: TileContext,
    width: Dp,
    height: Dp,
    modifier: Modifier,
) {
    val state = context.state
    // Renamed text from the PC editor; which line a subtitle is on
    // each card is documented in ui/Pages.kt and below.
    val title = tile.config.titleOverride
    val subtitle = tile.config.subtitleOverride
    when (tile.kind) {
        TileKind.CLOCK -> ClockCard(
            state, context.settings, context.ciRepo, context.ciRun, modifier,
            compact = height < 150.dp || width < 190.dp,
            titleOverride = title,
            subtitleOverride = subtitle,
        )
        TileKind.CPU -> CpuCard(state, modifier, title, subtitle)
        TileKind.MEMORY -> HomeMemoryCard(state, modifier, title, subtitle)
        TileKind.NETWORK -> NetworkCard(state, modifier, title, subtitle)
        TileKind.MEDIA -> MediaCard(
            state,
            context.artwork,
            context.receivedAtMs,
            context.runAction,
            context.onSeek,
            context.onSeekInteracting,
            context.pendingActions,
            context.mediaGraceEpoch,
            context.mediaSwitchPending,
            context.onMediaSwitchRequest,
            modifier,
            showArtwork = width >= 310.dp,
            titleOverride = title,
            subtitleOverride = subtitle,
        )
        TileKind.SHORTCUTS -> ShortcutsCard(
            state,
            tile.config.shortcutIds,
            tile.config.shortcutLabels,
            title,
            subtitle,
            context.runAction,
            context.pendingActions,
            context.onConfirmRequest,
            modifier,
        )
        TileKind.VOLUME -> VolumeCard(
            state,
            context.runAction,
            context.setVolume,
            context.onVolumeInteracting,
            context.pendingActions,
            modifier,
            compact = height < 130.dp || width < 180.dp,
            titleOverride = title,
            subtitleOverride = subtitle,
        )
        TileKind.CPU_HISTORY -> CpuHistoryCard(state, modifier, title, subtitle)
        TileKind.SYSTEM_MEMORY -> SystemMemoryCard(state, modifier, title, subtitle)
        TileKind.STORAGE -> StorageCard(
            state,
            modifier,
            driveCount = when {
                height < 125.dp -> 2
                height > 200.dp -> 4
                else -> 3
            },
            titleOverride = title,
            subtitleOverride = subtitle,
        )
        TileKind.SYSTEM_NETWORK -> SystemNetworkCard(state, modifier, title, subtitle)
        TileKind.PROCESSES -> ProcessesCard(
            state,
            context.processSort,
            context.onProcessSortChange,
            modifier,
            rowCount = when {
                height < 125.dp -> 3
                height > 200.dp -> 6
                else -> 5
            },
            showSecondary = width >= 220.dp,
            titleOverride = title,
            subtitleOverride = subtitle,
        )
        TileKind.ACTION -> ActionTile(tile, context, modifier)
        TileKind.STAT -> StatTile(tile, context, modifier)
        TileKind.NOTE -> NoteTile(tile, modifier)
        TileKind.PC_APP -> PcAppTile(tile, context, modifier)
        TileKind.COMMAND -> CommandTile(tile, context, modifier)
    }
}

@Composable
private fun ActionTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val action = Actions.catalogue.firstOrNull { it.id == tile.config.actionId }
    if (action == null) {
        // Validation keeps this out of a saved layout; a tile that
        // somehow arrives says so rather than running anything.
        DeckCard(modifier) { CardLabel("Action unavailable") }
        return
    }
    val state = context.state
    val enabled = state.isAvailable(action.id)
    val muted = action.id == Actions.MUTE_VOLUME &&
        enabled && state.volume.available && state.volume.muted
    val label = tile.config.label
    // Precedence: the editor's title, then the tile's own label, then
    // the catalogue. A renamed mute tile keeps its name; the honest
    // states below still win over a renamed subtitle.
    val renamed = tile.config.titleOverride ?: label
    LaunchTile(
        title = if (muted && renamed == null) "Unmute" else renamed ?: action.title,
        subtitle = when {
            !enabled -> "Not on this PC"
            muted -> "PC sound is off"
            else -> tile.config.subtitleOverride ?: action.subtitle
        },
        icon = tile.config.icon
            ?.let { name -> DeckIcon.entries.firstOrNull { it.name == name } }
            ?: controlIcon(action.id, muted),
        logo = tile.config.logoId?.let { context.customLogos[it] },
        enabled = enabled,
        pending = action.id in context.pendingActions,
        highlighted = muted,
        modifier = modifier,
    ) {
        if (action.id in Actions.confirmedIds) {
            context.onConfirmRequest(action.id)
        } else {
            context.runAction(action.id, renamed ?: action.title)
        }
    }
}

@Composable
private fun PcAppTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val appId = tile.config.appId.orEmpty()
    val savedLabel = tile.config.appLabel ?: "PC app"
    val current = (context.pcApps as? PcAppsState.Ready)?.apps
        ?.firstOrNull { it.id == appId }
    val (subtitle, enabled) = when (context.pcApps) {
        PcAppsState.Loading -> "Asking the PC…" to false
        PcAppsState.Unsupported -> "Update the PC agent" to false
        PcAppsState.Unavailable -> "PC apps unavailable" to false
        is PcAppsState.Ready ->
            if (current == null) {
                "Removed on the PC" to false
            } else {
                (tile.config.subtitleOverride ?: "Open on the PC") to true
            }
    }
    LaunchTile(
        // The editor's title wins, then the PC's current label; the
        // saved one names a tile whose app is gone, so the editor can
        // still remove it. A renamed subtitle replaces only "Open on
        // the PC", never a removed or unavailable state.
        title = tile.config.titleOverride ?: current?.label ?: savedLabel,
        subtitle = subtitle,
        icon = DeckIcon.BROWSER_WINDOW,
        // The user's own logo wins, then the program's real one,
        // then the generic drawing an older agent leaves it with.
        logo = tile.config.logoId?.let { context.customLogos[it] }
            ?: context.pcAppIcons[appId],
        enabled = enabled,
        pending = appId in context.pendingPcApps,
        highlighted = false,
        modifier = modifier,
    ) {
        current?.let(context.launchPcApp)
    }
}

/**
 * One command set up on the PC, run the moment it is tapped: these are
 * shortcuts, so there is no confirmation to sit between the finger and
 * a screenshot. The tile wears the label and detail saved with it —
 * the editor's renamed text over both — and the PC's current list only
 * says whether it may run. An older agent, a PC that could not be
 * asked and a command removed there stay visible, dimmed and honest,
 * and a tap on one says why in words instead of sending anything or
 * pretending it worked; a renamed subtitle never replaces that state.
 */
@Composable
private fun CommandTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val commandId = tile.config.commandId.orEmpty()
    val current = (context.commands as? CommandsState.Ready)?.commands
        ?.firstOrNull { it.id == commandId }
    val (subtitle, unavailable) = when (context.commands) {
        CommandsState.Loading ->
            "Asking the PC…" to "Still asking the PC about its commands."
        CommandsState.Unsupported -> "Update the PC agent" to
            "Command tiles need a newer PC agent. Update ol-DeckAgent on the PC."
        CommandsState.Unavailable -> "Commands unavailable" to
            "The PC could not be asked about its commands just now."
        is CommandsState.Ready ->
            if (current == null) {
                "Removed on the PC" to "That command was removed on the PC."
            } else {
                (tile.config.subtitleOverride ?: tile.config.commandDetail
                    ?: "Command") to null
            }
    }
    val title = tile.config.titleOverride ?: tile.config.commandLabel ?: "Command"
    LaunchTile(
        title = title,
        subtitle = subtitle,
        // The drawing saved with the tile, then the one the PC lists
        // for it now, then a plain keyboard.
        icon = (tile.config.icon ?: current?.icon)
            ?.let { name -> DeckIcon.entries.firstOrNull { it.name == name } }
            ?: DeckIcon.KEYBOARD,
        logo = tile.config.logoId?.let { context.customLogos[it] },
        enabled = unavailable == null,
        pending = commandId in context.pendingCommands,
        highlighted = false,
        modifier = modifier,
        onDisabledClick = unavailable?.let { reason -> { context.showFeedback(reason) } },
    ) {
        current?.let { context.runCommand(it.id, title) }
    }
}

@Composable
private fun NoteTile(tile: PanelTile, modifier: Modifier) {
    DeckCard(
        modifier.semantics {
            contentDescription = "Note. ${tile.config.note.orEmpty()}"
        },
    ) {
        CardLabel(tile.config.titleOverride ?: "Note")
        Spacer(Modifier.height(7.dp))
        NoteText(
            tile.config.note.orEmpty(),
            color = Color.White,
            fontSize = 15.sp,
            lineHeight = 20.sp,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.weight(1f),
        )
        // The note is the note; a renamed subtitle is a small line
        // under it, not a replacement for the words themselves.
        tile.config.subtitleOverride?.let { SubText(it) }
    }
}

/**
 * A note's lines (util/NoteText.kt): a line that began "- " wears a
 * real bullet in its own column, so text that wraps hangs under the
 * words and never under the marker, and every other line — blank
 * ones included — sits exactly as written. The area is the one the
 * card gave it and the lines are clipped to it, so a long note on a
 * small tile ends at the card's edge, visibly cut, rather than
 * painting over the subtitle or the tile below; a bigger tile or a
 * smaller text size simply shows more of the same lines.
 */
@Composable
private fun NoteText(
    raw: String,
    color: Color,
    fontSize: TextUnit,
    lineHeight: TextUnit,
    fontWeight: FontWeight? = null,
    modifier: Modifier = Modifier,
) {
    // The marker column grows with the text it marks, the chosen text
    // size and the phone's own font scale included.
    val markerWidth = with(LocalDensity.current) { fontSize.toDp() }
    Column(modifier.clipToBounds()) {
        noteLines(raw).forEach { line ->
            when (line) {
                is NoteLine.Bullet -> Row {
                    Text(
                        "•",
                        color = color,
                        fontSize = fontSize,
                        fontWeight = fontWeight,
                        lineHeight = lineHeight,
                        modifier = Modifier.width(markerWidth),
                    )
                    Text(
                        // A bullet with nothing after it still holds
                        // its line, like the blank line it was typed as.
                        line.text.ifEmpty { " " },
                        color = color,
                        fontSize = fontSize,
                        fontWeight = fontWeight,
                        lineHeight = lineHeight,
                        modifier = Modifier.weight(1f),
                    )
                }
                is NoteLine.Ordinary -> Text(
                    line.text.ifEmpty { " " },
                    color = color,
                    fontSize = fontSize,
                    fontWeight = fontWeight,
                    lineHeight = lineHeight,
                )
            }
        }
    }
}

/** One measured number, in a style its metric can honestly wear. */
@Composable
private fun StatTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val tokens = LocalDeckTokens.current
    val state = context.state
    val metric = tile.config.stat ?: StatMetric.CPU
    val style = tile.config.style ?: StatStyle.NUMBER
    val drive = state.disks.firstOrNull { it.name == tile.config.drive }
    var fraction: Float? = null
    var history: List<Double>? = null
    var historyMax: Double? = null
    var colour = tokens.accent
    // A metric the PC is not reporting says so; a renamed subtitle
    // replaces a real detail line, never that.
    var unavailable = false
    val (value, detail) = when (metric) {
        StatMetric.CPU -> {
            fraction = (state.cpuPercent / 100.0).toFloat()
            // A meter is one current level, so it wears that level's
            // colour; a graph keeps the accent as its normal colour
            // and colours only the stressed pieces of its history.
            if (style == StatStyle.METER) {
                colour = tokens.usageColor(usageLevel(state.cpuPercent), tokens.accent)
            }
            history = state.cpuHistory
            historyMax = 100.0
            "${Format.percent(state.cpuPercent)}%" to "Processor"
        }
        StatMetric.MEMORY -> {
            val percent = usedPercent(state.memory.usedBytes, state.memory.totalBytes)
            fraction = Format.fraction(state.memory.usedBytes, state.memory.totalBytes)
            colour = tokens.usageColor(usageLevel(percent), DeckGreen)
            "${Format.percent(percent)}%" to
                "${Format.bytes(state.memory.usedBytes)} of ${Format.bytes(state.memory.totalBytes)}"
        }
        StatMetric.NETWORK -> {
            history = state.network.historyDownBytesPerSecond
            Format.megabitsPerSecond(state.network.downBytesPerSecond) to
                "Mb/s down · ${Format.megabitsPerSecond(state.network.upBytesPerSecond)} up"
        }
        StatMetric.PING -> state.network.pingMs?.let { "$it ms" to "To 1.1.1.1" }
            ?: run {
                unavailable = true
                "—" to "No measurement"
            }
        StatMetric.BATTERY -> context.battery?.let {
            fraction = it.percent / 100f
            "${it.percent}%" to if (it.charging) "Charging" else "This phone"
        } ?: run {
            unavailable = true
            "—" to "Not reported"
        }
        StatMetric.UPTIME -> Format.uptime(state.uptimeSeconds) to state.hostName
        StatMetric.DRIVE -> drive?.let {
            val used = (it.totalBytes - it.freeBytes).coerceAtLeast(0L)
            val percent = usedPercent(used, it.totalBytes)
            fraction = Format.fraction(used, it.totalBytes)
            colour = tokens.usageColor(usageLevel(percent), tokens.accent)
            "${Format.percent(percent)}%" to "${Format.bytes(it.freeBytes)} free"
        } ?: run {
            unavailable = true
            "—" to "Drive not reported"
        }
    }
    DeckCard(
        modifier.semantics {
            contentDescription = "${tileTitle(tile)} $value. $detail"
        },
    ) {
        CardLabel(tileTitle(tile))
        Spacer(Modifier.height(4.dp))
        Text(
            value,
            color = Color.White,
            fontSize = 30.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        when {
            style == StatStyle.GRAPH && history != null -> Sparkline(
                history.orEmpty(),
                colour,
                Modifier.fillMaxWidth().weight(1f).padding(vertical = 4.dp),
                maxValue = historyMax,
                gridlines = historyMax != null,
                usageStress = metric == StatMetric.CPU,
            )
            style == StatStyle.METER && fraction != null -> {
                Spacer(Modifier.weight(1f))
                MeterBar(fraction ?: 0f, colour, barHeight = 8.dp)
                Spacer(Modifier.height(7.dp))
            }
            else -> Spacer(Modifier.weight(1f))
        }
        SubText(if (unavailable) detail else tile.config.subtitleOverride ?: detail)
    }
}

/**
 * A tile's shell while the PC is away: its name and a logo the phone
 * already holds, no invented numbers.
 */
@Composable
fun TileShell(tile: PanelTile, modifier: Modifier, logo: ImageBitmap? = null) {
    DeckCard(modifier) {
        CardLabel(tileTitle(tile))
        Spacer(Modifier.height(6.dp))
        if (logo != null) {
            Image(
                logo,
                contentDescription = null,
                contentScale = ContentScale.Fit,
                modifier = Modifier.size(42.dp),
            )
            Spacer(Modifier.height(6.dp))
        }
        if (tile.kind == TileKind.NOTE) {
            // A note needs no PC, so its shell is the note itself,
            // bullets and all, in the shell's quieter text.
            NoteText(
                tile.config.note.orEmpty(),
                color = TextMuted,
                fontSize = 11.sp,
                lineHeight = 15.sp,
                modifier = Modifier.weight(1f),
            )
        } else {
            SubText("PC disconnected")
        }
    }
}
