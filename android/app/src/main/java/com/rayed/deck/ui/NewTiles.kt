package com.rayed.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.WindowsControls
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.effectiveSliderOrientation
import com.rayed.deck.util.windowsControlDisplay
import kotlin.math.roundToInt

// The v0.7.5 tiles, made live in v0.7.7. Everything here names only an opaque id the agent
// issued or one of nine fixed control ids; unavailable is said plainly
// and no level, running state or toggle is ever invented.

/** One small selector chip, e.g. a volume card's output. */
@Composable
fun SelectorChip(label: String, enabled: Boolean = true, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .clip(RoundedCornerShape(8.dp))
            .background(tokens.text.copy(alpha = 0.08f))
            .border(1.dp, tokens.cardBorder, RoundedCornerShape(8.dp))
            .clickable(enabled = enabled && LocalElementEdit.current == null, onClick = onClick)
            .padding(horizontal = 10.dp, vertical = 8.dp),
    ) {
        Text(
            label,
            color = if (enabled) tokens.textSoft else tokens.textMuted,
            fontSize = 10.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

/**
 * A bounded choice list with the current one marked and, where the PC
 * can be asked again, a Refresh that re-polls state rather than
 * trusting a list from before a device was plugged in.
 */
@Composable
fun ChoicePicker(
    title: String,
    labels: List<String>,
    current: Int,
    enabled: List<Boolean> = labels.map { true },
    onRefresh: (() -> Unit)? = null,
    onDismiss: () -> Unit,
    onPick: (Int) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = tokens.dialog,
        shape = RoundedCornerShape(12.dp),
        title = { Text(title, color = Color.White, fontWeight = FontWeight.Bold) },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                if (labels.isEmpty()) UnavailableText("Nothing reported by the PC.")
                labels.forEachIndexed { index, label ->
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .clip(RoundedCornerShape(10.dp))
                            .background(
                                if (index == current) tokens.accent.copy(alpha = 0.2f)
                                else Color.Transparent,
                            )
                            .clickable(enabled = enabled.getOrElse(index) { true }) {
                                onPick(index)
                            }
                            .padding(horizontal = 12.dp, vertical = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            if (index == current) "✓  $label" else label,
                            color = if (enabled.getOrElse(index) { true }) {
                                Color.White
                            } else {
                                TextMuted
                            },
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
                }
            }
        },
        confirmButton = {
            if (onRefresh != null) {
                TextButton(onClick = onRefresh) {
                    Text("Refresh", color = tokens.accent, fontWeight = FontWeight.Bold)
                }
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) { Text("Cancel", color = TextSoft) }
        },
    )
}

/**
 * Display brightness, live like the volume slider (v0.7.7). No
 * display named in the config is the first controllable one. The
 * selector chip is there whenever a display is reported, one or
 * many (v0.7.8): it used to need two, so a single-display PC saw
 * it only in the editor, whose sample always carried two, and at
 * the minimum tile height the 48dp slider clipped it off the card
 * besides. A short tile now gives the slider strip less room
 * instead of losing the chip. Every level the finger passes through
 * goes to the panel's one coalescer for that display — one request
 * in flight, stale levels never queued — and the level it ends on is
 * always sent last. The panel owns the pending level by display id
 * and hands it back in the state shown here, so duplicate tiles move
 * together, a stale poll cannot snap one back inside the grace, the
 * PC's readback wins, a refusal reverts, and a change made on the PC
 * or the monitor is followed as soon as no finger or grace is in the
 * way. This card keeps only the finger's own float while it is down.
 * A display Windows cannot control says so; there is no gamma trick
 * behind this.
 */
@Composable
fun BrightnessCard(
    tile: PanelTile,
    state: DeckState,
    context: TileContext,
    modifier: Modifier,
) {
    val tokens = LocalDeckTokens.current
    val displays = state.displays
    var selectedId by remember(tile.id) { mutableStateOf(tile.config.displayId) }
    val display = displays?.firstOrNull { it.id == selectedId }
        ?: displays?.firstOrNull { it.available && it.brightness != null }
        ?: displays?.firstOrNull()
    val usable = display != null && display.available && display.brightness != null
    var level by remember(tile.id) { mutableFloatStateOf((display?.brightness ?: 0).toFloat()) }
    // The last level handed to the sender for this display, so float
    // wiggles inside one percent do not resend it; a selector change
    // is a different display and forgets it whole.
    var lastRequested by remember(tile.id, display?.id) { mutableStateOf<Int?>(null) }
    // This card's own finger, named by the display it landed on, so a
    // lift always releases the drag it started even if a poll changed
    // the list underneath. The panel counts the drags per display.
    var interactingId by remember { mutableStateOf<String?>(null) }
    val interacting = interactingId != null
    val currentDisplayId by rememberUpdatedState(display?.id)
    val reportShared by rememberUpdatedState(context.onBrightnessInteracting)
    val reportInteracting by rememberUpdatedState { down: Boolean ->
        if (down && interactingId == null) {
            interactingId = currentDisplayId
            interactingId?.let { reportShared(it, true) }
        } else if (!down && interactingId != null) {
            val id = interactingId
            interactingId = null
            id?.let { reportShared(it, false) }
        }
    }
    var pickerOpen by remember { mutableStateOf(false) }
    // Polling never fights the finger: the state shown here already
    // carries the panel's pending level inside its grace, so following
    // it whenever no finger is down is the whole rule.
    LaunchedEffect(display?.id, display?.brightness, interacting) {
        if (!interacting) {
            level = (display?.brightness ?: 0).toFloat()
            lastRequested = null
        }
    }
    DisposableEffect(Unit) {
        onDispose { reportInteracting(false) }
    }
    val small = (LocalTileFrame.current?.height ?: 160.dp) < 145.dp
    val onLevelChange: (Float) -> Unit = { changed ->
        level = changed
        val requested = changed.roundToInt()
        // Live while dragging; the sender coalesces.
        if (requested != lastRequested) {
            lastRequested = requested
            display?.let { context.setBrightness(it.id, requested, false) }
        }
    }
    val onLevelFinished: (Float) -> Unit = { finalLevel ->
        // Always offer the final level, even if it was already sent
        // mid-drag; the coalescer drops it only if it is the level
        // already in flight.
        level = finalLevel
        val requested = finalLevel.roundToInt()
        lastRequested = requested
        display?.let { context.setBrightness(it.id, requested, true) }
    }
    // The volume card's watcher, both orientations: the pager is
    // switched off before touch slop, for the finger's whole stay.
    val watcher = Modifier.pointerInput(usable, display?.id) {
        if (!usable) return@pointerInput
        awaitPointerEventScope {
            while (true) {
                val event = awaitPointerEvent(PointerEventPass.Initial)
                reportInteracting(event.changes.any { it.pressed })
            }
        }
    }
    val detail = when {
        displays == null -> "Update the PC agent for brightness"
        display == null -> "No display reported"
        !usable -> "${display.name} · brightness unavailable"
        else -> tile.config.subtitleOverride ?: "${display.name} · ${display.kind}"
    }
    DeckCard(modifier) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            MovableElement("title") {
                CardLabel(tile.config.titleOverride ?: "Brightness")
            }
            MovableElement("value") {
                Text(
                    if (usable) "${level.roundToInt()}%" else "—",
                    color = tokens.text,
                    fontSize = 15.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                )
            }
        }
        if (effectiveSliderOrientation(tile.kind, tile.config.sliderOrientation) ==
            SliderOrientation.VERTICAL
        ) {
            Spacer(Modifier.height(6.dp))
            Row(Modifier.weight(1f).fillMaxWidth()) {
                MovableElement("slider", Modifier.width(52.dp).fillMaxHeight()) {
                    VerticalVolumeSlider(
                        value = level,
                        enabled = usable,
                        muted = false,
                        onValueChange = onLevelChange,
                        onValueChangeFinished = onLevelFinished,
                        modifier = Modifier.fillMaxSize().then(watcher),
                        description = "Display brightness",
                    )
                }
                Spacer(Modifier.width(10.dp))
                Column(
                    Modifier.weight(1f).fillMaxHeight(),
                    verticalArrangement = Arrangement.Center,
                ) {
                    MovableElement("detail", Modifier.fillMaxWidth()) {
                        SubText(detail)
                    }
                    if (!displays.isNullOrEmpty()) {
                        Spacer(Modifier.height(8.dp))
                        MovableElement("selector") {
                            SelectorChip("Display: ${display?.name ?: "—"}") {
                                pickerOpen = true
                            }
                        }
                    }
                }
            }
        } else {
            Spacer(Modifier.weight(1f))
            MovableElement("detail", Modifier.fillMaxWidth()) { SubText(detail) }
            Spacer(Modifier.height(4.dp))
            MovableElement("slider", Modifier.fillMaxWidth()) {
                VolumeSlider(
                    value = level,
                    enabled = usable,
                    muted = false,
                    onValueChange = onLevelChange,
                    onValueChangeFinished = onLevelFinished,
                    description = "Display brightness",
                    modifier = watcher,
                    sliderHeight = if (small) 30.dp else 48.dp,
                )
            }
            if (!displays.isNullOrEmpty()) {
                MovableElement("selector") {
                    SelectorChip("Display: ${display?.name ?: "—"}") { pickerOpen = true }
                }
            }
        }
    }
    if (pickerOpen && displays != null) {
        ChoicePicker(
            title = "Display",
            labels = displays.map {
                if (it.available && it.brightness != null) it.name
                else "${it.name} · unavailable"
            },
            current = displays.indexOfFirst { it.id == display?.id },
            enabled = displays.map { it.available && it.brightness != null },
            onRefresh = context.refreshStateNow,
            onDismiss = { pickerOpen = false },
            onPick = {
                selectedId = displays[it].id
                pickerOpen = false
            },
        )
    }
}

/**
 * One pinned taskbar app: highlighted while the PC says it is running,
 * normal while closed, one tap to toggle. Closing is graceful on the
 * PC (never a force-kill); if it stays open the agent's words show.
 * Legacy since v0.7.7 — every app shortcut toggles now, so no editor
 * offers a new one, but a saved tile keeps working whole.
 */
@Composable
fun TaskbarTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val id = tile.config.taskbarId.orEmpty()
    val current = context.state.taskbarApps?.firstOrNull { it.id == id }
    val title = tile.config.titleOverride ?: current?.label
        ?: tile.config.taskbarLabel ?: "Taskbar app"
    val (subtitle, enabled) = when {
        context.state.taskbarApps == null -> "Update the PC agent" to false
        current == null -> "Not on the taskbar" to false
        current.running -> (tile.config.subtitleOverride ?: "Running · tap to close") to true
        else -> (tile.config.subtitleOverride ?: "Closed · tap to open") to true
    }
    LaunchTile(
        title = title,
        subtitle = subtitle,
        icon = tile.config.icon
            ?.let { name -> DeckIcon.entries.firstOrNull { it.name == name } }
            ?: DeckIcon.BROWSER_WINDOW,
        logo = tile.config.logoId?.let { context.customLogos[it] }
            ?: context.taskbarIcons[id],
        iconThemed = tile.config.iconThemed,
        enabled = enabled,
        pending = id in context.pendingTaskbar,
        highlighted = false,
        running = current?.running == true,
        modifier = modifier,
        onDisabledClick = if (enabled) null else {
            { context.showFeedback("$title: $subtitle.") }
        },
    ) { context.toggleTaskbar(id, title) }
}

/**
 * One fixed Windows control: a real toggle highlighted while on, an
 * action labelled as what it does, or an honest unavailable with the
 * PC's reason (util/ControlDisplay.kt decides, pure and tested). A
 * tap on a dimmed tile says why in words rather than sending anything.
 */
@Composable
fun WindowsControlTile(tile: PanelTile, context: TileContext, modifier: Modifier) {
    val control = WindowsControls.byId(tile.config.controlId)
    if (control == null) {
        DeckCard(modifier) { UnavailableText("Windows control unavailable") }
        return
    }
    val display = windowsControlDisplay(
        control,
        context.state.windowsControls,
        context.state.windowsControlsCurrent,
        tile.config.subtitleOverride,
    )
    val title = tile.config.titleOverride ?: control.title
    LaunchTile(
        title = title,
        subtitle = display.subtitle,
        icon = tile.config.icon
            ?.let { name -> DeckIcon.entries.firstOrNull { it.name == name } }
            ?: windowsControlIcon(control.id),
        logo = tile.config.logoId?.let { context.customLogos[it] },
        iconThemed = tile.config.iconThemed,
        enabled = display.enabled,
        pending = control.id in context.pendingWindows,
        highlighted = false,
        running = display.active,
        // The mode or state is the point of the tile, short or not.
        alwaysSubtitle = true,
        modifier = modifier,
        onDisabledClick = if (display.enabled) null else {
            { context.showFeedback("$title: ${display.subtitle}.") }
        },
    ) { context.runWindowsControl(control.id, title) }
}

fun windowsControlIcon(id: String): DeckIcon = when (id) {
    "location" -> DeckIcon.COMPASS
    "night-light" -> DeckIcon.MOON
    "all-settings" -> DeckIcon.GEAR
    "network" -> DeckIcon.ACTIVITY
    "connect" -> DeckIcon.LAYERS
    "project" -> DeckIcon.DESKTOP
    "vpn" -> DeckIcon.LOCK
    "focus-assist" -> DeckIcon.CHECK
    "screen-snip" -> DeckIcon.CAMERA
    else -> DeckIcon.GEAR
}
