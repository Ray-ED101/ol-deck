package com.rayed.deck.ui

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.DisplayState
import com.rayed.deck.util.MIXER_CHANNEL_GAP_DP
import com.rayed.deck.util.MIXER_ROW_DP
import com.rayed.deck.util.MIXER_ROW_GAP_DP
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.displayChannels
import com.rayed.deck.util.effectiveSliderOrientation
import com.rayed.deck.util.mixerPage
import com.rayed.deck.util.mixerPreferredChannel
import com.rayed.deck.util.mixerRowsPerPage
import kotlin.math.roundToInt

/**
 * Every display's brightness on one card (v0.7.8), on the app
 * mixer's terms: whole named sliders, a button strip for the rest,
 * no scrolling in the slider area, and a finger anywhere on the
 * card holding the panel pager still. Levels go through the panel's
 * one coalescer per display — the same live, latest-wins sender the
 * single brightness tile uses — so duplicates and the single tile
 * move together, a stale poll cannot snap one back inside its
 * grace, and the PC's readback wins. A display Windows cannot
 * control keeps its slider, disabled and said so; there is no
 * gamma trick behind this, and an older agent or no display at all
 * is a plain message, never invented screens. Each tile pages on
 * its own.
 */
@Composable
fun BrightnessMixerCard(
    tile: PanelTile,
    state: DeckState,
    context: TileContext,
    modifier: Modifier,
) {
    val tokens = LocalDeckTokens.current
    val displays = state.displays
    var touching by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(context.onMixerInteracting)
    val reportTouching by rememberUpdatedState { value: Boolean ->
        if (touching != value) {
            touching = value
            reportShared(value)
        }
    }
    DisposableEffect(Unit) { onDispose { reportTouching(false) } }
    var requestedPage by remember(tile.id) { mutableIntStateOf(0) }
    DeckCard(
        modifier.pointerInput(Unit) {
            awaitPointerEventScope {
                while (true) {
                    val event = awaitPointerEvent(PointerEventPass.Initial)
                    reportTouching(event.changes.any { it.pressed })
                }
            }
        },
    ) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            MovableElement("title", Modifier.weight(1f)) {
                CardLabel(tile.config.titleOverride ?: "Brightness mixer")
            }
            MovableElement("detail") {
                Text(
                    tile.config.subtitleOverride ?: when {
                        displays == null -> "Update agent"
                        displays.isEmpty() -> "No displays"
                        else -> {
                            val unavailable = displays.count {
                                !it.available || it.brightness == null
                            }
                            "${displays.size} " +
                                (if (displays.size == 1) "display" else "displays") +
                                if (unavailable > 0) " · $unavailable unavailable" else ""
                        }
                    },
                    color = tokens.textMuted,
                    fontSize = 10.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.widthIn(max = 170.dp),
                )
            }
        }
        Spacer(Modifier.height(6.dp))
        BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
            when {
                displays == null -> MixerMessage("Update the PC agent for brightness")
                displays.isEmpty() -> MixerMessage("No display reported")
                effectiveSliderOrientation(tile.kind, tile.config.sliderOrientation) ==
                    SliderOrientation.HORIZONTAL -> {
                    val page = mixerPage(
                        total = displays.size,
                        perPage = mixerRowsPerPage(displays.size, maxHeight.value, pinned = 0),
                        requested = requestedPage,
                    )
                    Column(Modifier.fillMaxSize()) {
                        displays.subList(page.start, page.endExclusive)
                            .forEachIndexed { slot, display ->
                                if (slot > 0) Spacer(Modifier.height(MIXER_ROW_GAP_DP.dp))
                                key(display.id) {
                                    SlotElement(
                                        if (slot < 8) "display${slot + 1}" else null,
                                        Modifier.fillMaxWidth(),
                                    ) {
                                        DisplayBrightnessRow(display, context)
                                    }
                                }
                            }
                        if (page.pageCount > 1) {
                            Spacer(Modifier.height(5.dp))
                            MixerPagingStrip(
                                page, "Previous displays", "Next displays",
                            ) { requestedPage = it }
                        }
                    }
                }
                else -> {
                    val channels = displayChannels(
                        maxWidth.value,
                        mixerPreferredChannel(LocalTileFrame.current?.scale ?: 1f),
                    )
                    val page = mixerPage(
                        total = displays.size,
                        perPage = channels.appsPerPage,
                        requested = requestedPage,
                    )
                    Column(Modifier.fillMaxSize()) {
                        Row(
                            Modifier.weight(1f).fillMaxWidth(),
                            horizontalArrangement = Arrangement.spacedBy(MIXER_CHANNEL_GAP_DP.dp),
                        ) {
                            displays.subList(page.start, page.endExclusive)
                                .forEachIndexed { slot, display ->
                                    key(display.id) {
                                        SlotElement(
                                            if (slot < 8) "display${slot + 1}" else null,
                                            Modifier.fillMaxHeight(),
                                        ) {
                                            DisplayBrightnessChannel(
                                                display, context, channels.channelWidth.dp,
                                            )
                                        }
                                    }
                                }
                        }
                        if (page.pageCount > 1) {
                            Spacer(Modifier.height(5.dp))
                            MixerPagingStrip(
                                page, "Previous displays", "Next displays",
                            ) { requestedPage = it }
                        }
                    }
                }
            }
        }
    }
}

private fun DisplayState.usable(): Boolean = available && brightness != null

/** This display's own finger, reported to the panel on the change only. */
@Composable
private fun displayWatcher(display: DisplayState, context: TileContext): Modifier {
    var interacting by remember(display.id) { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(context.onBrightnessInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(display.id, value)
        }
    }
    DisposableEffect(display.id) { onDispose { reportInteracting(false) } }
    return Modifier.pointerInput(display.id, display.usable()) {
        if (!display.usable()) return@pointerInput
        awaitPointerEventScope {
            while (true) {
                val event = awaitPointerEvent(PointerEventPass.Initial)
                reportInteracting(event.changes.any { it.pressed })
            }
        }
    }
}

@Composable
private fun DisplayBrightnessChannel(
    display: DisplayState,
    context: TileContext,
    channelWidth: Dp,
) {
    val tokens = LocalDeckTokens.current
    val usable = display.usable()
    Column(
        Modifier.fillMaxHeight().width(channelWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            if (usable) "${display.brightness}%" else "—",
            color = if (usable) tokens.text else tokens.textMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
        VerticalVolumeSlider(
            value = (display.brightness ?: 0).toFloat(),
            enabled = usable,
            muted = false,
            onValueChange = { changed ->
                val requested = changed.roundToInt()
                if (requested != display.brightness) {
                    context.setBrightness(display.id, requested, false)
                }
            },
            onValueChangeFinished = {
                context.setBrightness(display.id, it.roundToInt(), true)
            },
            modifier = Modifier.weight(1f).fillMaxWidth()
                .then(displayWatcher(display, context)),
            description = if (usable) {
                "${display.name} brightness"
            } else {
                "${display.name} brightness unavailable"
            },
        )
        Spacer(Modifier.height(4.dp))
        Text(
            display.name,
            color = if (usable) tokens.textSoft else tokens.textMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            textAlign = TextAlign.Center,
        )
        if (!usable) {
            Text(
                "Unavailable",
                color = tokens.textMuted,
                fontSize = 9.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
private fun DisplayBrightnessRow(display: DisplayState, context: TileContext) {
    val tokens = LocalDeckTokens.current
    val usable = display.usable()
    Row(
        Modifier.fillMaxWidth().height(MIXER_ROW_DP.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Text(
            if (usable) display.name else "${display.name} · unavailable",
            color = if (usable) tokens.textSoft else tokens.textMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.width(76.dp),
        )
        VolumeSlider(
            value = (display.brightness ?: 0).toFloat(),
            enabled = usable,
            muted = false,
            onValueChange = { changed ->
                val requested = changed.roundToInt()
                if (requested != display.brightness) {
                    context.setBrightness(display.id, requested, false)
                }
            },
            onValueChangeFinished = {
                context.setBrightness(display.id, it.roundToInt(), true)
            },
            modifier = Modifier.weight(1f).then(displayWatcher(display, context)),
            sliderHeight = MIXER_ROW_DP.dp,
            thumbRadius = 10.dp,
            description = if (usable) {
                "${display.name} brightness"
            } else {
                "${display.name} brightness unavailable"
            },
        )
        Text(
            if (usable) "${display.brightness}%" else "—",
            color = if (usable) tokens.text else tokens.textMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            textAlign = TextAlign.End,
            modifier = Modifier.width(34.dp),
        )
    }
}
