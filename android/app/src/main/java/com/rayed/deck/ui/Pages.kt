package com.rayed.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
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
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckState
import com.rayed.deck.util.Format
import com.rayed.deck.util.memoryLevel
import com.rayed.deck.util.memoryPercent
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.roundToInt

private val Gap = Arrangement.spacedBy(10.dp)

/** (action id, display title) -> run it on the PC and report back. */
typealias RunAction = (String, String) -> Unit

// The grid is the approved one, unchanged. Inside each card the content
// is spread over the height it is actually given — weighted spacers,
// weighted rows, charts that take the leftover space — instead of
// sitting in the top half at sizes measured off one phone.

@Composable
fun HomePage(
    state: DeckState,
    runAction: RunAction,
    setVolume: (Int) -> Unit,
    volumeInteracting: Boolean,
    onVolumeInteracting: (Boolean) -> Unit,
) {
    var confirmLock by remember { mutableStateOf(false) }
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Row(Modifier.weight(1.12f), horizontalArrangement = Gap) {
            ClockCard(state, Modifier.weight(1.25f).fillMaxHeight())
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("CPU")
                Spacer(Modifier.height(4.dp))
                BigPercent(Format.percent(state.cpuPercent))
                // No meter bar: the big number is the exact level, and a
                // bar under it only repeated it in the top half of the
                // card. The real history, on the same fixed 0-100 scale
                // as System, shows the level and where it has been.
                Sparkline(
                    state.cpuHistory,
                    DeckBlue,
                    Modifier.fillMaxWidth().weight(1f).padding(vertical = 4.dp),
                    maxValue = 100.0,
                )
                SubText(
                    if (state.cpuHistory.size >= 2) {
                        "Last ${state.cpuHistory.size} seconds"
                    } else {
                        "Collecting history"
                    },
                )
            }
            HomeMemoryCard(state, Modifier.weight(1f).fillMaxHeight())
            DeckCard(Modifier.weight(1.15f).fillMaxHeight()) {
                CardLabel("Network")
                Sparkline(
                    state.network.historyDownBytesPerSecond,
                    DeckBlue,
                    Modifier.fillMaxWidth().weight(1f).padding(vertical = 4.dp),
                )
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text(
                        "↓ ${Format.megabitsPerSecond(state.network.downBytesPerSecond)} Mb/s",
                        color = TextSoft,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 1,
                    )
                    Text(
                        "↑ ${Format.megabitsPerSecond(state.network.upBytesPerSecond)}",
                        color = TextMuted,
                        fontSize = 12.sp,
                        maxLines = 1,
                    )
                }
            }
        }
        Row(Modifier.weight(0.95f), horizontalArrangement = Gap) {
            MediaCard(state, runAction, Modifier.weight(2.25f).fillMaxHeight())
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Shortcuts")
                Spacer(Modifier.height(8.dp))
                Actions.homeShortcuts.chunked(2).forEachIndexed { index, pair ->
                    if (index > 0) Spacer(Modifier.height(7.dp))
                    Row(
                        Modifier.weight(1f),
                        horizontalArrangement = Arrangement.spacedBy(7.dp),
                    ) {
                        pair.forEach { action ->
                            ShortcutButton(
                                action.title,
                                enabled = state.isAvailable(action.id),
                                modifier = Modifier.weight(1f).fillMaxHeight(),
                            ) {
                                if (action.id == Actions.LOCK_PC) {
                                    confirmLock = true
                                } else {
                                    runAction(action.id, action.title)
                                }
                            }
                        }
                    }
                }
            }
            VolumeCard(
                state,
                setVolume,
                volumeInteracting,
                onVolumeInteracting,
                Modifier.weight(1.15f).fillMaxHeight(),
            )
        }
    }
    if (confirmLock) {
        LockPcDialog(
            onDismiss = { confirmLock = false },
            onConfirm = {
                confirmLock = false
                runAction(Actions.LOCK_PC, "Lock PC")
            },
        )
    }
}

@Composable
private fun HomeMemoryCard(state: DeckState, modifier: Modifier) {
    val percent = memoryPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = memoryColor(memoryLevel(percent))
    DeckCard(modifier) {
        CardLabel("Memory")
        Spacer(Modifier.weight(0.5f))
        BigPercent(Format.percent(percent), color)
        Spacer(Modifier.weight(1f))
        MeterBar(
            Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
            color,
            barHeight = 8.dp,
        )
        Spacer(Modifier.height(7.dp))
        Text(
            "${Format.bytes(state.memory.usedBytes)} of " +
                Format.bytes(state.memory.totalBytes),
            color = TextSoft,
            fontSize = 12.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        SubText("${Format.bytes(availableBytes(state))} available")
    }
}

private fun availableBytes(state: DeckState): Long =
    (state.memory.totalBytes - state.memory.usedBytes).coerceAtLeast(0L)

@Composable
private fun ClockCard(state: DeckState, modifier: Modifier) {
    var now by remember { mutableStateOf(Date()) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(1_000)
            now = Date()
        }
    }
    val time = remember(now) { SimpleDateFormat("h:mm", Locale.getDefault()).format(now) }
    val amPm = remember(now) { SimpleDateFormat("a", Locale.getDefault()).format(now) }
    val date = remember(now) {
        SimpleDateFormat("EEEE, d MMMM", Locale.getDefault()).format(now)
    }
    DeckCard(modifier) {
        CardLabel(state.hostName.ifBlank { "PC" })
        // The time and date sit in the middle of the card, not under
        // the label with the bottom half left over.
        Spacer(Modifier.weight(1f))
        Row(verticalAlignment = Alignment.Bottom) {
            Text(time, color = Color.White, fontSize = 42.sp, fontWeight = FontWeight.Bold)
            Text(
                " $amPm",
                color = TextMuted,
                fontSize = 14.sp,
                fontWeight = FontWeight.Bold,
                modifier = Modifier.padding(bottom = 7.dp),
            )
        }
        Text(
            date,
            color = TextSoft,
            fontSize = 13.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
        SubText("PC uptime ${Format.uptime(state.uptimeSeconds)}")
        Spacer(Modifier.weight(1f))
    }
}

@Composable
private fun MediaCard(state: DeckState, runAction: RunAction, modifier: Modifier) {
    DeckCard(modifier) {
        Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            // As tall as the card allows, so the artwork earns its width
            // on any phone instead of leaving the right side dead.
            Box(
                Modifier
                    .fillMaxHeight()
                    .aspectRatio(1f)
                    .clip(RoundedCornerShape(16.dp))
                    .background(
                        Brush.linearGradient(
                            listOf(DeckBlue, Color(0xFF5E5CE6), DeckPink),
                        ),
                    ),
                contentAlignment = Alignment.Center,
            ) {
                DeckIconImage(
                    DeckIcon.MUSIC,
                    Color.White.copy(alpha = 0.92f),
                    Modifier.fillMaxSize(0.46f),
                )
            }
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Now playing")
                Spacer(Modifier.height(3.dp))
                val title = when {
                    !state.media.available -> "Unavailable on this PC"
                    state.media.title == null -> "Nothing playing"
                    else -> state.media.title
                }
                Text(
                    title,
                    color = Color.White,
                    fontSize = 17.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Text(
                    state.media.artist ?: if (state.media.available) {
                        "Media keys still work"
                    } else {
                        "The PC is not reporting media"
                    },
                    color = TextMuted,
                    fontSize = 12.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                Spacer(Modifier.weight(1f))
                // Spread over the text column rather than huddled at its
                // left edge, so nothing playing still fills the card.
                Row(
                    Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceEvenly,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    MediaButton(
                        MediaGlyph.PREVIOUS,
                        primary = false,
                        enabled = state.isAvailable(Actions.MEDIA_PREVIOUS),
                    ) { runAction(Actions.MEDIA_PREVIOUS, "Previous") }
                    MediaButton(
                        if (state.media.isPlaying) MediaGlyph.PAUSE else MediaGlyph.PLAY,
                        primary = true,
                        enabled = state.isAvailable(Actions.MEDIA_PLAY_PAUSE),
                    ) { runAction(Actions.MEDIA_PLAY_PAUSE, "Play / pause") }
                    MediaButton(
                        MediaGlyph.NEXT,
                        primary = false,
                        enabled = state.isAvailable(Actions.MEDIA_NEXT),
                    ) { runAction(Actions.MEDIA_NEXT, "Next") }
                }
            }
        }
    }
}

@Composable
private fun VolumeCard(
    state: DeckState,
    setVolume: (Int) -> Unit,
    interacting: Boolean,
    onInteracting: (Boolean) -> Unit,
    modifier: Modifier,
) {
    var level by remember { mutableFloatStateOf(state.volume.level.toFloat()) }
    // The last level handed to the sender, so float wiggles inside one
    // percent do not resend it, and the level a finished drag is waiting
    // for the PC to report back.
    var lastRequested by remember { mutableStateOf<Int?>(null) }
    var awaiting by remember { mutableStateOf<Int?>(null) }
    val reportInteracting by rememberUpdatedState(onInteracting)

    // Polling never fights the finger: while it is on the slider the local
    // level wins, and just after a drag a stale poll cannot snap the slider
    // back before the PC reports the new level.
    LaunchedEffect(state.volume.level, interacting, awaiting) {
        if (interacting) return@LaunchedEffect
        val expected = awaiting
        if (expected == null || state.volume.level == expected) {
            level = state.volume.level.toFloat()
            lastRequested = null
            awaiting = null
        }
    }
    LaunchedEffect(awaiting) {
        if (awaiting != null) {
            // If the PC never reports it (changed on the PC, send failed),
            // stop waiting and let polling take over again.
            delay(3_000)
            awaiting = null
        }
    }
    DisposableEffect(Unit) {
        onDispose { reportInteracting(false) }
    }

    val muted = state.volume.available && state.volume.muted
    DeckCard(modifier) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            CardLabel("Volume")
            Text(
                when {
                    !state.volume.available -> "\u2014"
                    muted -> "Muted · ${level.roundToInt()}%"
                    else -> "${level.roundToInt()}%"
                },
                color = if (muted) DeckPink else Color.White,
                fontSize = 15.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
        }
        Spacer(Modifier.weight(1f))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(
                Modifier
                    .size(32.dp)
                    .clip(RoundedCornerShape(10.dp))
                    .background(
                        if (muted) DeckPink.copy(alpha = 0.18f) else Color(0x2E2997FF),
                    ),
                contentAlignment = Alignment.Center,
            ) {
                DeckIconImage(
                    if (muted) DeckIcon.SPEAKER_MUTED else DeckIcon.SPEAKER,
                    when {
                        !state.volume.available -> TextMuted
                        muted -> DeckPink
                        else -> Color(0xFF64B5FF)
                    },
                    Modifier.size(20.dp),
                )
            }
            Spacer(Modifier.width(10.dp))
            Text(
                when {
                    !state.volume.available -> "No output device"
                    muted -> "Muted on the PC"
                    else -> "PC speakers"
                },
                color = TextSoft,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        Spacer(Modifier.weight(1f))
        VolumeSlider(
            value = level,
            enabled = state.volume.available,
            muted = muted,
            onValueChange = { changed ->
                level = changed
                awaiting = null
                // Live while dragging; the sender coalesces and throttles.
                val requested = changed.roundToInt()
                if (requested != lastRequested) {
                    lastRequested = requested
                    setVolume(requested)
                }
            },
            onValueChangeFinished = { finalLevel ->
                // Always offer the final level, even if it was already sent
                // mid-drag; the coalescer drops it only if it is the level
                // already in flight.
                level = finalLevel
                val requested = finalLevel.roundToInt()
                lastRequested = requested
                awaiting = requested
                setVolume(requested)
            },
            // Swipe-versus-slider, unchanged from v0.2: this only watches
            // touches in the initial pass and consumes nothing, and it
            // sits outside the slider's own pointer input, so it reports
            // the finger down before the slider or the pager see any
            // movement. That disables the pager's user scrolling for
            // exactly as long as the finger stays on the slider, so the
            // pager cannot claim the horizontal drag once it passes
            // touch slop.
            modifier = Modifier.pointerInput(state.volume.available) {
                if (!state.volume.available) return@pointerInput
                awaitPointerEventScope {
                    while (true) {
                        val event = awaitPointerEvent(PointerEventPass.Initial)
                        reportInteracting(event.changes.any { it.pressed })
                    }
                }
            },
        )
    }
}

@Composable
fun SystemPage(state: DeckState) {
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Row(Modifier.weight(1.1f), horizontalArrangement = Gap) {
            DeckCard(Modifier.weight(2f).fillMaxHeight()) {
                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                    CardLabel("CPU history")
                    Text(
                        "${Format.percent(state.cpuPercent)}%",
                        color = Color.White,
                        fontSize = 18.sp,
                        fontWeight = FontWeight.Bold,
                    )
                }
                Sparkline(
                    state.cpuHistory,
                    DeckBlue,
                    Modifier.fillMaxWidth().weight(1f).padding(vertical = 5.dp),
                    maxValue = 100.0,
                )
                SubText("Last ${state.cpuHistory.size} seconds")
            }
            SystemMemoryCard(state, Modifier.weight(1f).fillMaxHeight())
        }
        Row(Modifier.weight(1f), horizontalArrangement = Gap) {
            StorageCard(state, Modifier.weight(1.15f).fillMaxHeight())
            DeckCard(Modifier.weight(0.85f).fillMaxHeight()) {
                CardLabel("Network")
                Spacer(Modifier.height(4.dp))
                Text(
                    Format.megabitsPerSecond(state.network.downBytesPerSecond),
                    color = Color.White,
                    fontSize = 30.sp,
                    fontWeight = FontWeight.Bold,
                )
                SubText(
                    "Mb/s down · ${Format.megabitsPerSecond(state.network.upBytesPerSecond)} up",
                )
                Sparkline(
                    state.network.historyDownBytesPerSecond,
                    DeckGreen,
                    Modifier.fillMaxWidth().weight(1f).padding(top = 5.dp),
                )
            }
            ProcessesCard(state, Modifier.weight(1f).fillMaxHeight())
        }
    }
}

@Composable
private fun SystemMemoryCard(state: DeckState, modifier: Modifier) {
    val percent = memoryPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = memoryColor(memoryLevel(percent))
    DeckCard(modifier) {
        CardLabel("Memory")
        Spacer(Modifier.weight(0.5f))
        BigPercent(Format.percent(percent), color)
        Text(
            "${Format.bytes(state.memory.usedBytes)} used",
            color = TextSoft,
            fontSize = 13.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
        )
        Spacer(Modifier.weight(1f))
        MeterBar(
            Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
            color,
            barHeight = 9.dp,
        )
        Spacer(Modifier.height(7.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            Text(
                "${Format.bytes(availableBytes(state))} available",
                color = TextMuted,
                fontSize = 11.sp,
                maxLines = 1,
            )
            Text(
                "${Format.bytes(state.memory.totalBytes)} total",
                color = TextMuted,
                fontSize = 11.sp,
                maxLines = 1,
            )
        }
    }
}

@Composable
private fun StorageCard(state: DeckState, modifier: Modifier) {
    val disks = state.disks.take(3)
    DeckCard(modifier) {
        CardLabel("Storage")
        if (disks.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                SubText("No fixed drives reported")
            }
        }
        disks.forEach { disk ->
            // Each drive owns an equal share of the card, centred in it,
            // so two drives spread out instead of ending halfway down.
            Column(
                Modifier.weight(1f).fillMaxWidth(),
                verticalArrangement = Arrangement.Center,
            ) {
                Row(
                    Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Text(
                        listOf(disk.name, disk.label).filter { it.isNotBlank() }
                            .joinToString(" "),
                        color = TextSoft,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.weight(1f),
                    )
                    Text(
                        "${Format.bytes(disk.freeBytes)} free",
                        color = TextMuted,
                        fontSize = 11.sp,
                        maxLines = 1,
                    )
                }
                Spacer(Modifier.height(5.dp))
                MeterBar(
                    Format.fraction(disk.totalBytes - disk.freeBytes, disk.totalBytes),
                    DeckBlue,
                    barHeight = 8.dp,
                )
                // The protocol already carries the real total; with three
                // drives the extra line would crowd a short phone, so it
                // is the one thing that gives way.
                if (disks.size <= 2) {
                    Spacer(Modifier.height(4.dp))
                    SubText(
                        "${Format.bytes((disk.totalBytes - disk.freeBytes).coerceAtLeast(0L))} " +
                            "used of ${Format.bytes(disk.totalBytes)}",
                    )
                }
            }
        }
    }
}

@Composable
private fun ProcessesCard(state: DeckState, modifier: Modifier) {
    val processes = state.processes.take(5)
    DeckCard(modifier) {
        CardLabel("Top processes")
        if (processes.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                SubText("Nothing reported yet")
            }
        }
        processes.forEach { process ->
            // Weighted rows use the whole card whether the PC reports
            // five processes or two.
            Row(
                Modifier.weight(1f).fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    process.name,
                    color = TextSoft,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                Text(
                    "${Format.percent(process.cpuPercent)}% · " +
                        Format.bytes(process.memoryBytes),
                    color = TextMuted,
                    fontSize = 12.sp,
                    maxLines = 1,
                )
            }
        }
    }
}

@Composable
fun ControlsPage(state: DeckState, runAction: RunAction) {
    var confirmLock by remember { mutableStateOf(false) }
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Actions.controls.chunked(4).forEach { row ->
            Row(Modifier.weight(1f), horizontalArrangement = Gap) {
                row.forEach { action ->
                    val enabled = state.isAvailable(action.id)
                    val mutedTile = action.id == Actions.MUTE_VOLUME &&
                        enabled && state.volume.available && state.volume.muted
                    Column(
                        Modifier
                            .weight(1f)
                            .fillMaxHeight()
                            .alpha(if (enabled) 1f else 0.35f)
                            .clip(RoundedCornerShape(18.dp))
                            .background(if (mutedTile) Color(0xFF221319) else CardFill)
                            .border(
                                1.dp,
                                if (mutedTile) DeckPink.copy(alpha = 0.65f) else CardBorder,
                                RoundedCornerShape(18.dp),
                            )
                            .clickable(enabled = enabled) {
                                if (action.id == Actions.LOCK_PC) {
                                    confirmLock = true
                                } else {
                                    runAction(
                                        action.id,
                                        if (mutedTile) "Unmute" else action.title,
                                    )
                                }
                            }
                            .padding(12.dp),
                        horizontalAlignment = Alignment.CenterHorizontally,
                        verticalArrangement = Arrangement.Center,
                    ) {
                        Box(
                            Modifier
                                .size(56.dp)
                                .clip(RoundedCornerShape(17.dp))
                                .background(
                                    if (mutedTile) {
                                        DeckPink.copy(alpha = 0.18f)
                                    } else {
                                        Color(0x2E2997FF)
                                    },
                                ),
                            contentAlignment = Alignment.Center,
                        ) {
                            DeckIconImage(
                                controlIcon(action.id, mutedTile),
                                if (mutedTile) DeckPink else Color(0xFF64B5FF),
                                Modifier.size(33.dp),
                            )
                        }
                        Spacer(Modifier.height(9.dp))
                        Text(
                            if (mutedTile) "Unmute" else action.title,
                            color = Color.White,
                            fontSize = 15.sp,
                            fontWeight = FontWeight.Bold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        SubText(
                            when {
                                !enabled -> "Not on this PC"
                                mutedTile -> "PC sound is off"
                                else -> action.subtitle
                            },
                        )
                    }
                }
            }
        }
    }
    if (confirmLock) {
        LockPcDialog(
            onDismiss = { confirmLock = false },
            onConfirm = {
                confirmLock = false
                runAction(Actions.LOCK_PC, "Lock PC")
            },
        )
    }
}

/** Generic drawings for the fixed actions; no product's logo anywhere. */
private fun controlIcon(actionId: String, muted: Boolean): DeckIcon = when (actionId) {
    Actions.CHROME -> DeckIcon.BROWSER
    Actions.VSCODE -> DeckIcon.CODE
    Actions.FILES -> DeckIcon.FOLDER
    Actions.PREMIERE -> DeckIcon.FILM
    Actions.TASK_MANAGER -> DeckIcon.ACTIVITY
    Actions.SETTINGS -> DeckIcon.GEAR
    Actions.MUTE_VOLUME -> if (muted) DeckIcon.SPEAKER_MUTED else DeckIcon.SPEAKER
    Actions.LOCK_PC -> DeckIcon.LOCK
    else -> DeckIcon.GEAR
}

/**
 * Locking is the one control worth a second thought, from either page.
 * A dialog is its own window over the landscape panel, so it neither
 * fights the pager nor changes the orientation; only confirming sends
 * the agent's existing fixed action.
 */
@Composable
private fun LockPcDialog(onDismiss: () -> Unit, onConfirm: () -> Unit) {
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = Color(0xFF16161C),
        title = { Text("Lock the PC?", color = Color.White, fontWeight = FontWeight.Bold) },
        text = {
            Text(
                "Windows locks straight away. You will need to sign in " +
                    "on the PC to use it again.",
                color = TextMuted,
            )
        },
        confirmButton = {
            TextButton(onClick = onConfirm) {
                Text("Lock PC", color = DeckBlue, fontWeight = FontWeight.Bold)
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("Cancel", color = TextSoft)
            }
        },
    )
}
