package com.rayed.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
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
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.model.AppAudioSession
import com.rayed.deck.model.DeckState
import com.rayed.deck.util.Format
import com.rayed.deck.util.MIXER_CHANNEL_GAP_DP
import com.rayed.deck.util.MIXER_DIVIDER_SPACE_DP
import com.rayed.deck.util.MIXER_ROW_DP
import com.rayed.deck.util.MixerPage
import com.rayed.deck.util.MIXER_ROW_GAP_DP
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.hardwareTitle
import com.rayed.deck.util.mixerRowsPerPage
import com.rayed.deck.util.gpuUnavailableText
import com.rayed.deck.util.gpuUtilization
import com.rayed.deck.util.gpuVram
import com.rayed.deck.util.graphHistory
import com.rayed.deck.util.mixerChannels
import com.rayed.deck.util.mixerPage
import com.rayed.deck.util.mixerPreferredChannel
import com.rayed.deck.util.usageLevel
import kotlin.math.roundToInt

// The v0.7 cards, as v0.7.1 redrew them at the user's word. The same
// adaptive rules as ui/Pages.kt: the measured size decides the cuts, the
// quietest lines go first, and nothing important is clipped to keep a
// quiet one. Text renamed in an editor replaces the GPU card's adapter
// line and the mixer's device name; a measurement, an app's name and an
// honest unavailable state are never replaced.

/**
 * The PC's GPU: the live level and, where the PC reports one worth
 * trusting, its temperature, its real history on the CPU graphs' fixed
 * 0-100 scale with the chosen stress colours on the stressed pieces
 * only, VRAM as a bar like RAM's with the percentage used on the bar's
 * right, and the adapter and engine the PC named. No shared-memory text
 * and no figures in words where the bar says it; a driver that gives no
 * sane VRAM total says so rather than drawing a bar past a whole nobody
 * reported. A card made small keeps the level and the graph and gives
 * the lines up in order; a PC reporting no GPU says which kind of none
 * it is, never 0%.
 */
@Composable
fun GpuCard(
    state: DeckState,
    height: Dp,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val gpu = state.gpu
    val utilization = gpuUtilization(gpu)
    DeckCard(modifier) {
        // The shared CPU/GPU header, fixed slots and all.
        HardwareHeader(
            hardwareTitle(titleOverride, gpu?.adapterName, "GPU"),
            gpu?.temperatureCelsius,
            utilization?.let { "${Format.percent(it)}%" } ?: "—",
        )
        if (gpu == null || utilization == null) {
            MovableElement("detail", Modifier.weight(1f).fillMaxWidth()) {
                Box(Modifier.fillMaxSize(), contentAlignment = Alignment.CenterStart) {
                    Text(
                        gpuUnavailableText(gpu),
                        color = tokens.textMuted,
                        fontSize = 12.sp,
                        lineHeight = 16.sp,
                    )
                }
            }
            return@DeckCard
        }
        MovableElement("graph", Modifier.fillMaxWidth().weight(1f)) {
            Sparkline(
                graphHistory(gpu.history, utilization),
                tokens.accent,
                Modifier.fillMaxSize().padding(vertical = 2.dp),
                maxValue = 100.0,
                gridlines = true,
                usageStress = true,
            )
        }
        if (height >= 104.dp) {
            run {
                val vram = gpuVram(gpu)
                if (vram == null) {
                    MovableElement("bar", Modifier.fillMaxWidth()) {
                        UnavailableText("VRAM unavailable")
                    }
                } else {
                    Row(
                        Modifier
                            .fillMaxWidth()
                            .semantics {
                                contentDescription =
                                    "VRAM ${Format.percent(vram.percent)} percent used"
                            },
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        MovableElement("bar", Modifier.weight(1f)) {
                            MeterBar(
                                vram.fraction,
                                tokens.usageColor(usageLevel(vram.percent), tokens.accent),
                                barHeight = 10.dp,
                            )
                        }
                        Spacer(Modifier.width(9.dp))
                        MovableElement("barValue") {
                            Text(
                                "${Format.percent(vram.percent)}%",
                                color = tokens.textSoft,
                                fontSize = 12.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                            )
                        }
                    }
                }
            }
            Spacer(Modifier.height(4.dp))
        }
        if (height >= 126.dp || subtitleOverride != null) {
            MovableElement("detail") {
                SubText(
                    // The bar above is VRAM and the engine belongs
                    // to the same line: "VRAM · 3D engine", never an
                    // orphan "3D" floating under an unnamed bar.
                    subtitleOverride ?: listOfNotNull(
                        "VRAM",
                        gpu.engineName?.takeIf { it.isNotBlank() }
                            ?.let { "$it engine" },
                    ).joinToString(" · "),
                )
            }
        }
    }
}

/**
 * The mixer: master first and pinned, clearly its own channel, then
 * every app session the PC lists, quiet ones included, as vertical
 * faders one whole page at a time.
 *
 * Gestures, redesigned in v0.7.2 because the sideways-scrolling
 * channel list fought the faders and the panel's page swipe: there
 * is no sideways scroll in the fader area at all. Apps past the
 * room beside Master are reached with a dedicated button strip
 * under the faders (previous / "1 of 3" / next, util/MixerPaging.kt),
 * a fader takes only a vertical drag or a tap and ignores a
 * sideways brush whole (ui/VolumeSlider.kt), and a finger anywhere
 * on the card holds the panel pager still, so no mixer control can
 * become a page swipe and no page swipe can move a fader. Master
 * never pages away.
 *
 * Master and the app channels share the card's measured inner
 * width equally (util/MixerPaging.kt): four app sliders a page
 * wherever a channel can stay usable, more only on a tile where a
 * whole comfortable channel really fits, and no empty slack at the
 * edge where a fourth fixed-width fader nearly fitted.
 *
 * Master is the panel's one master volume — the same state, the same
 * endpoint and the same shared pending level as the Volume card, so
 * no two cards can disagree. The state shown already carries the
 * panel's shared pending changes by session id
 * (util/OptimisticState.kt), so this card keeps no private copy of a
 * level: duplicates are one mixer (each with its own app page), and
 * a stale poll cannot snap one of them back.
 */
@Composable
fun AppVolumeCard(
    tileId: String,
    state: DeckState,
    setAppVolume: (String, Int, Boolean) -> Unit,
    toggleAppMute: (String, Boolean) -> Unit,
    onInteracting: (String, Boolean) -> Unit,
    onMixerInteracting: (Boolean) -> Unit,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onMasterInteracting: (Boolean) -> Unit,
    width: Dp,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
    sliderOrientation: SliderOrientation = SliderOrientation.VERTICAL,
) {
    val tokens = LocalDeckTokens.current
    val audio = state.appAudio
    // This card's own finger, anywhere on it, reported on the change
    // only: the panel counts the cards holding its pager still.
    var touching by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onMixerInteracting)
    val reportTouching by rememberUpdatedState { value: Boolean ->
        if (touching != value) {
            touching = value
            reportShared(value)
        }
    }
    DisposableEffect(Unit) {
        onDispose { reportTouching(false) }
    }
    // This tile's own app page; a duplicate mixer pages on its own.
    var requestedPage by remember(tileId) { mutableIntStateOf(0) }
    DeckCard(
        modifier.pointerInput(Unit) {
            // Initial pass, consumes nothing, outside every control:
            // the pager is switched off the moment a finger lands on
            // the card, before touch slop, and back on when it lifts.
            awaitPointerEventScope {
                while (true) {
                    val event = awaitPointerEvent(PointerEventPass.Initial)
                    reportTouching(event.changes.any { it.pressed })
                }
            }
        },
    ) {
        MovableElement("title", Modifier.fillMaxWidth()) {
            Row(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                CardLabel(titleOverride ?: "App volume", Modifier.weight(1f))
                // The device the PC named, where the header has room for
                // it; a renamed subtitle takes its place at any size.
                val detail = subtitleOverride
                    ?: audio?.deviceName?.takeIf { width >= 240.dp }
                detail?.let {
                    Text(
                        it,
                        color = tokens.textMuted,
                        fontSize = 10.sp,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.widthIn(max = width * 0.5f),
                    )
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        BoxWithConstraints(Modifier.weight(1f).fillMaxWidth()) {
          if (sliderOrientation == SliderOrientation.HORIZONTAL) {
            HorizontalAppMixer(
                state, setAppVolume, toggleAppMute, onInteracting,
                runAction, setVolume, onMasterInteracting,
                maxHeight, requestedPage,
            ) { requestedPage = it }
          } else {
            // The whole inner width, Master and divider included, so
            // Master shares the room instead of starving the page.
            val channels = mixerChannels(
                maxWidth.value,
                mixerPreferredChannel(LocalTileFrame.current?.scale ?: 1f),
            )
            Row(Modifier.fillMaxSize()) {
                MovableElement("master", Modifier.fillMaxHeight()) {
                    MasterChannel(
                        state,
                        runAction,
                        setVolume,
                        onMasterInteracting,
                        channels.channelWidth.dp,
                    )
                }
                Spacer(Modifier.width(MIXER_DIVIDER_SPACE_DP.dp))
                Box(
                    Modifier
                        .fillMaxHeight()
                        .width(1.dp)
                        .background(tokens.text.copy(alpha = 0.12f)),
                )
                Spacer(Modifier.width(MIXER_DIVIDER_SPACE_DP.dp))
                Box(Modifier.weight(1f).fillMaxHeight()) {
                    when {
                        audio == null -> MixerMessage("Update the PC agent for app volume")
                        !audio.available -> MixerMessage("App volume unavailable on the PC")
                        audio.sessions.isEmpty() -> MixerMessage(
                            "No apps with audio sessions right now",
                        )
                        else -> {
                            // Whole channels only; the rest are a button
                            // away, never half a fader at the card's edge.
                            val page = mixerPage(
                                total = audio.sessions.size,
                                perPage = channels.appsPerPage,
                                requested = requestedPage,
                            )
                            Column(Modifier.fillMaxSize()) {
                                Row(
                                    Modifier.weight(1f).fillMaxWidth(),
                                    horizontalArrangement = Arrangement.spacedBy(MIXER_CHANNEL_GAP_DP.dp),
                                ) {
                                    audio.sessions
                                        .subList(page.start, page.endExclusive)
                                        .forEachIndexed { slot, session ->
                                            key(session.id) {
                                                SlotElement(
                                                    if (slot < 9) "channel${slot + 1}" else null,
                                                    Modifier.fillMaxHeight(),
                                                ) {
                                                AppAudioChannel(
                                                    session,
                                                    setAppVolume,
                                                    toggleAppMute,
                                                    onInteracting,
                                                    channels.channelWidth.dp,
                                                )
                                                }
                                            }
                                        }
                                }
                                if (page.pageCount > 1) {
                                    Spacer(Modifier.height(5.dp))
                                    MovableElement("paging", Modifier.fillMaxWidth()) {
                                    Row(
                                        Modifier.fillMaxWidth().height(32.dp),
                                        horizontalArrangement = Arrangement.Center,
                                        verticalAlignment = Alignment.CenterVertically,
                                    ) {
                                        MixerPageButton(
                                            "‹",
                                            "Previous apps",
                                            page.canPrevious,
                                        ) { requestedPage = page.page - 1 }
                                        Text(
                                            "${page.page + 1} of ${page.pageCount}",
                                            color = tokens.textMuted,
                                            fontSize = 11.sp,
                                            fontWeight = FontWeight.Bold,
                                            maxLines = 1,
                                            textAlign = TextAlign.Center,
                                            modifier = Modifier.width(52.dp),
                                        )
                                        MixerPageButton(
                                            "›",
                                            "Next apps",
                                            page.canNext,
                                        ) { requestedPage = page.page + 1 }
                                    }
                                    }
                                }
                            }
                        }
                    }
                }
            }
          }
        }
    }
}

/** One app-page button: a tap in its own strip, under no fader. */
@Composable
fun MixerPageButton(
    glyph: String,
    description: String,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .size(width = 46.dp, height = 32.dp)
            .clip(RoundedCornerShape(tokens.innerRadius))
            .background(
                if (enabled) tokens.accent.copy(alpha = 0.18f)
                else tokens.text.copy(alpha = 0.05f),
            )
            .semantics { contentDescription = description }
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            glyph,
            color = if (enabled) tokens.accentIcon else tokens.textMuted,
            fontSize = 20.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
    }
}

@Composable
fun MixerMessage(text: String) {
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.CenterStart) {
        Text(
            text,
            color = LocalDeckTokens.current.textMuted,
            fontSize = 12.sp,
            lineHeight = 16.sp,
        )
    }
}

/**
 * The master channel, first and labelled, on the Volume card's own
 * terms: the speaker is the mute switch, the fader is live while
 * dragging through the panel's coalesced sender, and the level shown is
 * the shared pending one, so this channel and every Volume card move in
 * the same frame.
 */
@Composable
private fun MasterChannel(
    state: DeckState,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onInteracting: (Boolean) -> Unit,
    channelWidth: Dp,
) {
    val tokens = LocalDeckTokens.current
    val muted = state.volume.available && state.volume.muted
    var interacting by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(value)
        }
    }
    DisposableEffect(Unit) {
        onDispose { reportInteracting(false) }
    }
    Column(
        Modifier.fillMaxHeight().width(channelWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            if (state.volume.available) "${state.volume.level}%" else "—",
            color = if (muted) DeckPink else tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
        VerticalVolumeSlider(
            value = state.volume.level.toFloat(),
            enabled = state.volume.available,
            muted = muted,
            onValueChange = { changed ->
                val requested = changed.roundToInt()
                if (requested != state.volume.level) setVolume(requested, false)
            },
            onValueChangeFinished = { setVolume(it.roundToInt(), true) },
            // The Volume card's watcher, unchanged: initial pass,
            // consumes nothing, outside the fader's own pointer input,
            // so the pager is switched off before touch slop.
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth()
                .pointerInput(state.volume.available) {
                    if (!state.volume.available) return@pointerInput
                    awaitPointerEventScope {
                        while (true) {
                            val event = awaitPointerEvent(PointerEventPass.Initial)
                            reportInteracting(event.changes.any { it.pressed })
                        }
                    }
                },
            description = "Master volume",
        )
        Spacer(Modifier.height(4.dp))
        MuteSwitch(
            muted = muted,
            enabled = state.volume.available && state.isAvailable(Actions.MUTE_VOLUME),
            description = if (muted) "Unmute PC" else "Mute PC",
        ) {
            runAction(Actions.MUTE_VOLUME, if (muted) "Unmute" else "Mute")
        }
        Spacer(Modifier.height(3.dp))
        Text(
            "Master",
            color = tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            // A narrow channel ellipsises its label, never clips it.
            overflow = TextOverflow.Ellipsis,
            textAlign = TextAlign.Center,
        )
    }
}

/**
 * One app in the mixer: its level, its fader, its mute switch, and its
 * name with a lit dot while it is making sound. Live while dragging —
 * the panel coalesces the sends per session — and the level the finger
 * ends on is always offered.
 */
@Composable
private fun AppAudioChannel(
    session: AppAudioSession,
    setAppVolume: (String, Int, Boolean) -> Unit,
    toggleAppMute: (String, Boolean) -> Unit,
    onInteracting: (String, Boolean) -> Unit,
    channelWidth: Dp,
) {
    val tokens = LocalDeckTokens.current
    // This channel's own finger, reported on the change only, so the
    // panel can count the drags holding the pager still and keep this
    // session's level standing while it is down.
    var interacting by remember(session.id) { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(session.id, value)
        }
    }
    DisposableEffect(session.id) {
        onDispose { reportInteracting(false) }
    }
    Column(
        Modifier.fillMaxHeight().width(channelWidth),
        horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Text(
            "${session.level}%",
            color = if (session.muted) DeckPink else tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
        VerticalVolumeSlider(
            value = session.level.toFloat(),
            enabled = true,
            muted = session.muted,
            onValueChange = { changed ->
                // Whole percents only, and only on a change: the shared
                // pending level is the fader's own value, so a wiggle
                // inside one percent sends nothing.
                val requested = changed.roundToInt()
                if (requested != session.level) {
                    setAppVolume(session.id, requested, false)
                }
            },
            onValueChangeFinished = { finalLevel ->
                setAppVolume(session.id, finalLevel.roundToInt(), true)
            },
            // The master volume's watcher, unchanged: initial pass,
            // consumes nothing, outside the fader's own pointer input,
            // so the pager is switched off before touch slop and a drag
            // can never become a page swipe; there is no sideways
            // scrolling in the fader area to claim it either.
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth()
                .pointerInput(session.id) {
                    awaitPointerEventScope {
                        while (true) {
                            val event = awaitPointerEvent(PointerEventPass.Initial)
                            reportInteracting(event.changes.any { it.pressed })
                        }
                    }
                },
            description = "${session.name} volume",
        )
        Spacer(Modifier.height(4.dp))
        MuteSwitch(
            muted = session.muted,
            enabled = true,
            description = if (session.muted) {
                "Unmute ${session.name}"
            } else {
                "Mute ${session.name}"
            },
        ) {
            toggleAppMute(session.id, session.muted)
        }
        Spacer(Modifier.height(3.dp))
        Row(
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.Center,
        ) {
            Box(
                Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(
                        if (session.active) {
                            tokens.accent
                        } else {
                            tokens.text.copy(alpha = 0.18f)
                        },
                    )
                    .semantics {
                        contentDescription = if (session.active) {
                            "${session.name} is playing"
                        } else {
                            "${session.name} is quiet"
                        }
                    },
            )
            Spacer(Modifier.width(4.dp))
            Text(
                session.name,
                color = if (session.active) tokens.textSoft else tokens.textMuted,
                fontSize = 11.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
    }
}

@Composable
fun MuteSwitch(
    muted: Boolean,
    enabled: Boolean,
    description: String,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .size(32.dp)
            .clip(RoundedCornerShape(tokens.innerRadius))
            .background(
                if (muted) DeckPink.copy(alpha = 0.18f) else tokens.accent.copy(alpha = 0.18f),
            )
            .semantics { contentDescription = description }
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        DeckIconImage(
            if (muted) DeckIcon.SPEAKER_MUTED else DeckIcon.SPEAKER,
            when {
                !enabled -> tokens.textMuted
                muted -> DeckPink
                else -> tokens.accentIcon
            },
            Modifier.size(17.dp),
        )
    }
}

/** The button strip under a paged mixer, taps in their own strip. */
@Composable
fun MixerPagingStrip(
    page: MixerPage,
    previousDescription: String,
    nextDescription: String,
    onPage: (Int) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    MovableElement("paging", Modifier.fillMaxWidth()) {
        Row(
            Modifier.fillMaxWidth().height(32.dp),
            horizontalArrangement = Arrangement.Center,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            MixerPageButton("‹", previousDescription, page.canPrevious) {
                onPage(page.page - 1)
            }
            Text(
                "${page.page + 1} of ${page.pageCount}",
                color = tokens.textMuted,
                fontSize = 11.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                textAlign = TextAlign.Center,
                modifier = Modifier.width(52.dp),
            )
            MixerPageButton("›", nextDescription, page.canNext) {
                onPage(page.page + 1)
            }
        }
    }
}

/**
 * The app mixer lying down (v0.7.8): Master pinned as the first
 * row, then whole app rows — name, mute, slider, level — as many
 * as the measured height really fits, the rest a button away.
 * Every gesture rule is the vertical mixer's: the card holds the
 * panel pager still, each slider's watcher switches it off before
 * touch slop, and there is no scrolling in the slider area, so a
 * horizontal drag can never become a page swipe.
 */
@Composable
private fun HorizontalAppMixer(
    state: DeckState,
    setAppVolume: (String, Int, Boolean) -> Unit,
    toggleAppMute: (String, Boolean) -> Unit,
    onInteracting: (String, Boolean) -> Unit,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onMasterInteracting: (Boolean) -> Unit,
    availableHeight: Dp,
    requestedPage: Int,
    onPage: (Int) -> Unit,
) {
    val audio = state.appAudio
    Column(Modifier.fillMaxSize()) {
        MovableElement("master", Modifier.fillMaxWidth()) {
            MasterRow(state, runAction, setVolume, onMasterInteracting)
        }
        Spacer(Modifier.height(MIXER_ROW_GAP_DP.dp))
        when {
            audio == null -> Box(Modifier.weight(1f)) {
                MixerMessage("Update the PC agent for app volume")
            }
            !audio.available -> Box(Modifier.weight(1f)) {
                MixerMessage("App volume unavailable on the PC")
            }
            audio.sessions.isEmpty() -> Box(Modifier.weight(1f)) {
                MixerMessage("No apps with audio sessions right now")
            }
            else -> {
                val page = mixerPage(
                    total = audio.sessions.size,
                    perPage = mixerRowsPerPage(
                        audio.sessions.size, availableHeight.value, pinned = 1,
                    ),
                    requested = requestedPage,
                )
                audio.sessions.subList(page.start, page.endExclusive)
                    .forEachIndexed { slot, session ->
                        if (slot > 0) Spacer(Modifier.height(MIXER_ROW_GAP_DP.dp))
                        key(session.id) {
                            SlotElement(
                                if (slot < 9) "channel${slot + 1}" else null,
                                Modifier.fillMaxWidth(),
                            ) {
                                AppAudioRow(
                                    session, setAppVolume, toggleAppMute, onInteracting,
                                )
                            }
                        }
                    }
                if (page.pageCount > 1) {
                    Spacer(Modifier.height(5.dp))
                    MixerPagingStrip(page, "Previous apps", "Next apps", onPage)
                }
            }
        }
    }
}

@Composable
private fun MasterRow(
    state: DeckState,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onInteracting: (Boolean) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val muted = state.volume.available && state.volume.muted
    var interacting by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(value)
        }
    }
    DisposableEffect(Unit) { onDispose { reportInteracting(false) } }
    Row(
        Modifier.fillMaxWidth().height(MIXER_ROW_DP.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Text(
            "Master",
            color = tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
            modifier = Modifier.width(58.dp),
        )
        MuteSwitch(
            muted = muted,
            enabled = state.volume.available && state.isAvailable(Actions.MUTE_VOLUME),
            description = if (muted) "Unmute PC" else "Mute PC",
        ) {
            runAction(Actions.MUTE_VOLUME, if (muted) "Unmute" else "Mute")
        }
        VolumeSlider(
            value = state.volume.level.toFloat(),
            enabled = state.volume.available,
            muted = muted,
            onValueChange = { changed ->
                val requested = changed.roundToInt()
                if (requested != state.volume.level) setVolume(requested, false)
            },
            onValueChangeFinished = { setVolume(it.roundToInt(), true) },
            modifier = Modifier.weight(1f).pointerInput(state.volume.available) {
                if (!state.volume.available) return@pointerInput
                awaitPointerEventScope {
                    while (true) {
                        val event = awaitPointerEvent(PointerEventPass.Initial)
                        reportInteracting(event.changes.any { it.pressed })
                    }
                }
            },
            sliderHeight = MIXER_ROW_DP.dp,
            thumbRadius = 10.dp,
            description = "Master volume",
        )
        Text(
            if (state.volume.available) "${state.volume.level}%" else "—",
            color = if (muted) DeckPink else tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            textAlign = TextAlign.End,
            modifier = Modifier.width(34.dp),
        )
    }
}

@Composable
private fun AppAudioRow(
    session: AppAudioSession,
    setAppVolume: (String, Int, Boolean) -> Unit,
    toggleAppMute: (String, Boolean) -> Unit,
    onInteracting: (String, Boolean) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var interacting by remember(session.id) { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(session.id, value)
        }
    }
    DisposableEffect(session.id) { onDispose { reportInteracting(false) } }
    Row(
        Modifier.fillMaxWidth().height(MIXER_ROW_DP.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Row(
            Modifier.width(58.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Box(
                Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(
                        if (session.active) tokens.accent
                        else tokens.text.copy(alpha = 0.18f),
                    )
                    .semantics {
                        contentDescription = if (session.active) {
                            "${session.name} is playing"
                        } else {
                            "${session.name} is quiet"
                        }
                    },
            )
            Spacer(Modifier.width(4.dp))
            Text(
                session.name,
                color = if (session.active) tokens.textSoft else tokens.textMuted,
                fontSize = 11.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        MuteSwitch(
            muted = session.muted,
            enabled = true,
            description = if (session.muted) {
                "Unmute ${session.name}"
            } else {
                "Mute ${session.name}"
            },
        ) {
            toggleAppMute(session.id, session.muted)
        }
        VolumeSlider(
            value = session.level.toFloat(),
            enabled = true,
            muted = session.muted,
            onValueChange = { changed ->
                val requested = changed.roundToInt()
                if (requested != session.level) {
                    setAppVolume(session.id, requested, false)
                }
            },
            onValueChangeFinished = { finalLevel ->
                setAppVolume(session.id, finalLevel.roundToInt(), true)
            },
            modifier = Modifier.weight(1f).pointerInput(session.id) {
                awaitPointerEventScope {
                    while (true) {
                        val event = awaitPointerEvent(PointerEventPass.Initial)
                        reportInteracting(event.changes.any { it.pressed })
                    }
                }
            },
            sliderHeight = MIXER_ROW_DP.dp,
            thumbRadius = 10.dp,
            description = "${session.name} volume",
        )
        Text(
            "${session.level}%",
            color = if (session.muted) DeckPink else tokens.text,
            fontSize = 11.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
            textAlign = TextAlign.End,
            modifier = Modifier.width(34.dp),
        )
    }
}
