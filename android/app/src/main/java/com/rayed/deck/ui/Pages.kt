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
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckState
import com.rayed.deck.util.Format
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.roundToInt

private val Gap = Arrangement.spacedBy(10.dp)

/** (action id, display title) -> run it on the PC and report back. */
typealias RunAction = (String, String) -> Unit

@Composable
fun HomePage(state: DeckState, runAction: RunAction, setVolume: (Int) -> Unit) {
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Row(Modifier.weight(1.12f), horizontalArrangement = Gap) {
            ClockCard(state, Modifier.weight(1.25f).fillMaxHeight())
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("CPU")
                Spacer(Modifier.height(4.dp))
                BigPercent(Format.percent(state.cpuPercent))
                Spacer(Modifier.height(8.dp))
                MeterBar((state.cpuPercent / 100.0).toFloat(), DeckBlue)
            }
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Memory")
                Spacer(Modifier.height(4.dp))
                BigPercent(
                    Format.percent(
                        if (state.memory.totalBytes > 0) {
                            state.memory.usedBytes * 100.0 / state.memory.totalBytes
                        } else {
                            0.0
                        },
                    ),
                )
                Spacer(Modifier.height(8.dp))
                MeterBar(
                    Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
                    DeckGreen,
                )
                Spacer(Modifier.height(5.dp))
                SubText(
                    "${Format.bytes(state.memory.usedBytes)} of " +
                        Format.bytes(state.memory.totalBytes),
                )
            }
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
                Spacer(Modifier.height(7.dp))
                Actions.homeShortcuts.chunked(2).forEach { pair ->
                    Row(horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                        pair.forEach { action ->
                            ShortcutButton(
                                action.title,
                                enabled = state.isAvailable(action.id),
                                modifier = Modifier.weight(1f),
                            ) { runAction(action.id, action.title) }
                        }
                    }
                    Spacer(Modifier.height(7.dp))
                }
            }
            VolumeCard(state, setVolume, Modifier.weight(1.15f).fillMaxHeight())
        }
    }
}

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
    }
}

@Composable
private fun MediaCard(state: DeckState, runAction: RunAction, modifier: Modifier) {
    DeckCard(modifier) {
        Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            Box(
                Modifier
                    .size(62.dp)
                    .clip(RoundedCornerShape(14.dp))
                    .background(
                        Brush.linearGradient(
                            listOf(DeckBlue, Color(0xFF5E5CE6), DeckPink),
                        ),
                    ),
            )
            Spacer(Modifier.width(14.dp))
            Column(Modifier.weight(1f)) {
                CardLabel("Now playing")
                val title = when {
                    !state.media.available -> "Unavailable on this PC"
                    state.media.title == null -> "Nothing playing"
                    else -> state.media.title
                }
                Text(
                    title,
                    color = Color.White,
                    fontSize = 16.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                SubText(state.media.artist ?: "Media keys still work")
                Spacer(Modifier.height(7.dp))
                Row(
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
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
private fun VolumeCard(state: DeckState, setVolume: (Int) -> Unit, modifier: Modifier) {
    var dragging by remember { mutableStateOf(false) }
    var level by remember { mutableFloatStateOf(state.volume.level.toFloat()) }
    LaunchedEffect(state.volume.level) {
        if (!dragging) level = state.volume.level.toFloat()
    }
    DeckCard(modifier) {
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            CardLabel("Volume")
            Text(
                if (state.volume.available) "${level.roundToInt()}%" else "—",
                color = Color.White,
                fontSize = 15.sp,
                fontWeight = FontWeight.Bold,
            )
        }
        SubText(
            when {
                !state.volume.available -> "No output device"
                state.volume.muted -> "Muted on the PC"
                else -> "PC speakers"
            },
        )
        Spacer(Modifier.weight(1f))
        Slider(
            value = level,
            onValueChange = {
                dragging = true
                level = it
            },
            onValueChangeFinished = {
                dragging = false
                setVolume(level.roundToInt())
            },
            valueRange = 0f..100f,
            enabled = state.volume.available,
            colors = SliderDefaults.colors(
                thumbColor = Color.White,
                activeTrackColor = DeckBlue,
                inactiveTrackColor = Color(0x26FFFFFF),
                disabledThumbColor = TextMuted,
                disabledActiveTrackColor = TextMuted,
                disabledInactiveTrackColor = Color(0x1AFFFFFF),
            ),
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
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Memory")
                Spacer(Modifier.height(4.dp))
                Text(
                    Format.bytes(state.memory.usedBytes),
                    color = Color.White,
                    fontSize = 28.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                )
                Spacer(Modifier.height(8.dp))
                MeterBar(
                    Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
                    DeckGreen,
                )
                Spacer(Modifier.height(5.dp))
                SubText(
                    "${Format.bytes(state.memory.totalBytes - state.memory.usedBytes)} available",
                )
            }
        }
        Row(Modifier.weight(1f), horizontalArrangement = Gap) {
            DeckCard(Modifier.weight(1.15f).fillMaxHeight()) {
                CardLabel("Storage")
                Spacer(Modifier.height(6.dp))
                if (state.disks.isEmpty()) SubText("No fixed drives reported")
                state.disks.take(3).forEach { disk ->
                    Row(
                        Modifier.fillMaxWidth(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            listOf(disk.name, disk.label).filter { it.isNotBlank() }
                                .joinToString(" "),
                            color = TextSoft,
                            fontSize = 12.sp,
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
                    Spacer(Modifier.height(3.dp))
                    MeterBar(
                        Format.fraction(disk.totalBytes - disk.freeBytes, disk.totalBytes),
                        DeckBlue,
                    )
                    Spacer(Modifier.height(7.dp))
                }
            }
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
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Top processes")
                Spacer(Modifier.height(6.dp))
                if (state.processes.isEmpty()) SubText("Nothing reported yet")
                state.processes.take(5).forEach { process ->
                    Row(
                        Modifier.fillMaxWidth().padding(vertical = 2.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                    ) {
                        Text(
                            process.name,
                            color = TextSoft,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f),
                        )
                        Text(
                            "${Format.percent(process.cpuPercent)}% · " +
                                Format.bytes(process.memoryBytes),
                            color = TextMuted,
                            fontSize = 11.sp,
                            maxLines = 1,
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun ControlsPage(state: DeckState, runAction: RunAction) {
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Actions.controls.chunked(4).forEach { row ->
            Row(Modifier.weight(1f), horizontalArrangement = Gap) {
                row.forEach { action ->
                    val enabled = state.isAvailable(action.id)
                    Column(
                        Modifier
                            .weight(1f)
                            .fillMaxHeight()
                            .alpha(if (enabled) 1f else 0.35f)
                            .clip(RoundedCornerShape(18.dp))
                            .background(CardFill)
                            .border(1.dp, CardBorder, RoundedCornerShape(18.dp))
                            .clickable(enabled = enabled) { runAction(action.id, action.title) }
                            .padding(14.dp),
                    ) {
                        Box(
                            Modifier
                                .size(38.dp)
                                .clip(RoundedCornerShape(11.dp))
                                .background(Color(0x2E2997FF)),
                            contentAlignment = Alignment.Center,
                        ) {
                            Text(
                                action.letter,
                                color = Color(0xFF64B5FF),
                                fontSize = 17.sp,
                                fontWeight = FontWeight.ExtraBold,
                            )
                        }
                        Spacer(Modifier.weight(1f))
                        Text(
                            action.title,
                            color = Color.White,
                            fontSize = 15.sp,
                            fontWeight = FontWeight.Bold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                        SubText(if (enabled) action.subtitle else "Not on this PC")
                    }
                }
            }
        }
    }
}
