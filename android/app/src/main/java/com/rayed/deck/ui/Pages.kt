package com.rayed.deck.ui

import android.os.SystemClock

import androidx.compose.foundation.Image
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
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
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
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckState
import com.rayed.deck.net.CiRun
import com.rayed.deck.net.CiStatus
import com.rayed.deck.net.GitHubRepo
import com.rayed.deck.net.formatCiAge
import com.rayed.deck.util.Format
import com.rayed.deck.util.OPTIMISTIC_VOLUME_TIMEOUT_MS
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PendingVolume
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.availableProcessSorts
import com.rayed.deck.util.controlTiles
import com.rayed.deck.util.effectiveProcessSort
import com.rayed.deck.util.formatClock
import com.rayed.deck.util.formatProcessCpu
import com.rayed.deck.util.friendlyProcessName
import com.rayed.deck.util.homeShortcutTiles
import com.rayed.deck.util.mediaSwitchCount
import com.rayed.deck.util.mediaTimeline
import com.rayed.deck.util.processesForSort
import com.rayed.deck.util.reconciledPendingVolume
import com.rayed.deck.util.sanitizeControlIds
import com.rayed.deck.util.sanitizeHomeShortcutIds
import com.rayed.deck.util.usedPercent
import com.rayed.deck.util.usageLevel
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
    artwork: ImageBitmap?,
    settings: PanelSettings,
    ciRepo: GitHubRepo?,
    ciRun: CiRun?,
    receivedAtMs: Long,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onSeek: (Long, () -> Unit) -> Unit,
    volumeInteracting: Boolean,
    onVolumeInteracting: (Boolean) -> Unit,
    onSeekInteracting: (Boolean) -> Unit,
    pendingActions: Set<String>,
    onConfirmRequest: (String) -> Unit,
    mediaGraceEpoch: Int,
    mediaSwitchPending: Boolean,
    onMediaSwitchRequest: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        Row(Modifier.weight(1.12f), horizontalArrangement = Gap) {
            ClockCard(state, settings, ciRepo, ciRun, Modifier.weight(1.25f).fillMaxHeight())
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
                    tokens.accent,
                    Modifier.fillMaxWidth().weight(1f).padding(vertical = 4.dp),
                    maxValue = 100.0,
                    // Fixed 0-100, never auto-scaled, with faint
                    // 25/50/75 lines so the level can be read at a glance.
                    gridlines = true,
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
                NetworkLabel(state)
                Sparkline(
                    state.network.historyDownBytesPerSecond,
                    tokens.accent,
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
            MediaCard(
                state,
                artwork,
                receivedAtMs,
                runAction,
                onSeek,
                onSeekInteracting,
                pendingActions,
                mediaGraceEpoch,
                mediaSwitchPending,
                onMediaSwitchRequest,
                Modifier.weight(2.25f).fillMaxHeight(),
            )
            DeckCard(Modifier.weight(1f).fillMaxHeight()) {
                CardLabel("Shortcuts")
                Spacer(Modifier.height(8.dp))
                // Exactly the chosen four, in the user's order.
                homeShortcutTiles(sanitizeHomeShortcutIds(settings.homeShortcutIds))
                    .chunked(2).forEachIndexed { index, pair ->
                    if (index > 0) Spacer(Modifier.height(7.dp))
                    Row(
                        Modifier.weight(1f),
                        horizontalArrangement = Arrangement.spacedBy(7.dp),
                    ) {
                        pair.forEach { action ->
                            val enabled = state.isAvailable(action.id)
                            // The muted state follows mute wherever the
                            // user puts it, and lock, sleep and
                            // display-off ask first from here too.
                            val mutedShortcut = action.id == Actions.MUTE_VOLUME &&
                                enabled && state.volume.available && state.volume.muted
                            ShortcutButton(
                                if (mutedShortcut) "Unmute" else action.title,
                                enabled = enabled,
                                modifier = Modifier.weight(1f).fillMaxHeight(),
                                pending = action.id in pendingActions,
                                highlighted = mutedShortcut,
                            ) {
                                if (action.id in Actions.confirmedIds) {
                                    onConfirmRequest(action.id)
                                } else {
                                    runAction(
                                        action.id,
                                        if (mutedShortcut) "Unmute" else action.title,
                                    )
                                }
                            }
                        }
                    }
                }
            }
            VolumeCard(
                state,
                runAction,
                setVolume,
                volumeInteracting,
                onVolumeInteracting,
                pendingActions,
                Modifier.weight(1.15f).fillMaxHeight(),
            )
        }
    }
}

/** The Network label with the PC's ping, in the card's existing header. */
@Composable
private fun NetworkLabel(state: DeckState) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        CardLabel("Network")
        Text(
            Format.ping(state.network.pingMs),
            color = TextMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
        )
    }
}

@Composable
private fun HomeMemoryCard(state: DeckState, modifier: Modifier) {
    val percent = usedPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = usageColor(usageLevel(percent), DeckGreen)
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
private fun ClockCard(
    state: DeckState,
    settings: PanelSettings,
    ciRepo: GitHubRepo?,
    ciRun: CiRun?,
    modifier: Modifier,
) {
    var now by remember { mutableStateOf(Date()) }
    LaunchedEffect(Unit) {
        while (true) {
            delay(1_000)
            now = Date()
        }
    }
    val clock = remember(now, settings.use24HourClock, settings.showClockSeconds) {
        formatClock(now, settings.use24HourClock, settings.showClockSeconds)
    }
    val date = remember(now) {
        SimpleDateFormat("EEEE, d MMMM", Locale.getDefault()).format(now)
    }
    DeckCard(modifier) {
        CardLabel(state.hostName.ifBlank { "PC" })
        // The time and date sit in the middle of the card, not under
        // the label with the bottom half left over.
        Spacer(Modifier.weight(1f))
        Row(verticalAlignment = Alignment.Bottom) {
            Text(
                clock.time,
                color = Color.White,
                // Seconds earn their room from the digits, not the card.
                fontSize = if (settings.showClockSeconds) 34.sp else 42.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
            if (clock.suffix.isNotEmpty()) {
                Text(
                    " ${clock.suffix}",
                    color = TextMuted,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.padding(bottom = 7.dp),
                )
            }
        }
        if (settings.showClockDate) {
            Text(
                date,
                color = TextSoft,
                fontSize = 13.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        SubText("PC uptime ${Format.uptime(state.uptimeSeconds)}")
        if (settings.showGitHubCi && ciRepo != null && ciRun != null) {
            // The optional CI line, only ever for a repository the user
            // typed and a run GitHub really answered with.
            Spacer(Modifier.height(6.dp))
            val age = ciRun.startedAtMs?.let { formatCiAge(now.time, it) }
            Row(
                verticalAlignment = Alignment.CenterVertically,
                modifier = Modifier.semantics {
                    contentDescription = listOfNotNull(
                        "GitHub CI $ciRepo",
                        ciRun.label,
                        ciRun.branch?.let { "branch $it" },
                        age,
                    ).joinToString(", ")
                },
            ) {
                Box(
                    Modifier
                        .size(7.dp)
                        .clip(CircleShape)
                        .background(
                            when (ciRun.status) {
                                CiStatus.SUCCESS -> DeckGreen
                                CiStatus.FAILURE -> DeckRed
                                CiStatus.RUNNING -> DeckAmber
                                CiStatus.OTHER -> TextMuted
                            },
                        ),
                )
                Spacer(Modifier.width(7.dp))
                Text(
                    listOfNotNull(ciRepo.repo, ciRun.label, ciRun.branch, age)
                        .joinToString(" · "),
                    color = TextSoft,
                    fontSize = 11.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
        Spacer(Modifier.weight(1f))
    }
}

@Composable
private fun MediaCard(
    state: DeckState,
    artwork: ImageBitmap?,
    receivedAtMs: Long,
    runAction: RunAction,
    onSeek: (Long, () -> Unit) -> Unit,
    onSeekInteracting: (Boolean) -> Unit,
    pendingActions: Set<String>,
    mediaGraceEpoch: Int,
    mediaSwitchPending: Boolean,
    onMediaSwitchRequest: () -> Unit,
    modifier: Modifier,
) {
    val tokens = LocalDeckTokens.current
    val hasTimeline = mediaTimeline(state.media.positionMs, state.media.durationMs) != null
    // Null for one session or an older agent: no switch, and the card
    // is the shipped one untouched.
    val switchCount = mediaSwitchCount(state.mediaSessions)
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
                            listOf(tokens.accent, Color(0xFF5E5CE6), DeckPink),
                        ),
                    ),
                contentAlignment = Alignment.Center,
            ) {
                if (artwork != null) {
                    // The real cover, filling the same square; the
                    // gradient behind it is the fallback, not a frame.
                    Image(
                        bitmap = artwork,
                        contentDescription = "Now playing artwork",
                        modifier = Modifier.fillMaxSize(),
                        contentScale = ContentScale.Crop,
                    )
                } else {
                    DeckIconImage(
                        DeckIcon.MUSIC,
                        Color.White.copy(alpha = 0.92f),
                        Modifier.fillMaxSize(0.46f),
                    )
                }
            }
            Spacer(Modifier.width(16.dp))
            // A box only so the source switch can sit over the
            // header's empty right end (below); the column inside is
            // the shipped one, at the shipped size.
            Box(Modifier.weight(1f).fillMaxHeight()) {
                Column(Modifier.fillMaxSize()) {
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
                        // Only while the switch floats over the header:
                        // a long title ends before it, not under it.
                        modifier = if (switchCount != null) {
                            Modifier.padding(end = 60.dp)
                        } else {
                            Modifier
                        },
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
                    if (hasTimeline) {
                        MediaProgress(
                            state.media,
                            receivedAtMs,
                            mediaGraceEpoch,
                            onSeek,
                            onSeekInteracting,
                        )
                        Spacer(Modifier.height(4.dp))
                    }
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
                            description = "Previous track",
                            compact = hasTimeline,
                            pending = Actions.MEDIA_PREVIOUS in pendingActions,
                        ) { runAction(Actions.MEDIA_PREVIOUS, "Previous") }
                        MediaButton(
                            if (state.media.isPlaying) MediaGlyph.PAUSE else MediaGlyph.PLAY,
                            primary = true,
                            enabled = state.isAvailable(Actions.MEDIA_PLAY_PAUSE),
                            description = if (state.media.isPlaying) "Pause" else "Play",
                            compact = hasTimeline,
                            pending = Actions.MEDIA_PLAY_PAUSE in pendingActions,
                        ) { runAction(Actions.MEDIA_PLAY_PAUSE, "Play / pause") }
                        MediaButton(
                            MediaGlyph.NEXT,
                            primary = false,
                            enabled = state.isAvailable(Actions.MEDIA_NEXT),
                            description = "Next track",
                            compact = hasTimeline,
                            pending = Actions.MEDIA_NEXT in pendingActions,
                        ) { runAction(Actions.MEDIA_NEXT, "Next") }
                    }
                }
                switchCount?.let { count ->
                    MediaSwitch(
                        count,
                        pending = mediaSwitchPending,
                        modifier = Modifier.align(Alignment.TopEnd),
                        onClick = onMediaSwitchRequest,
                    )
                }
            }
        }
    }
}

/**
 * The media-source switch, only while the PC reports two or more
 * sessions. The card is tight and its grid is fixed, so this takes no
 * layout room at all: it floats over the header's empty right end,
 * lifted into the card's top padding, and the column under it keeps
 * every dp it had — a long title simply ends before it. The pill
 * itself is small; the touch box around it is not, at the header
 * gear's 36dp, because a target the size of the drawing would be a
 * target missed. [pending] lights it and holds it shut while a choice
 * is on its way to the PC, so two picks can never race.
 */
@Composable
private fun MediaSwitch(
    count: Int,
    pending: Boolean,
    modifier: Modifier,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Box(
        modifier
            .offset(y = (-8).dp)
            .size(width = 56.dp, height = 36.dp)
            .clip(CircleShape)
            .semantics {
                contentDescription = "Media source, $count sources. Choose which one shows"
            }
            .clickable(enabled = !pending, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Row(
            Modifier
                .height(24.dp)
                .clip(CircleShape)
                .background(
                    if (pending) tokens.accent.copy(alpha = 0.24f) else Color(0x14FFFFFF),
                )
                .border(
                    1.dp,
                    if (pending) tokens.accent else tokens.cardBorder,
                    CircleShape,
                )
                .padding(horizontal = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            DeckIconImage(DeckIcon.LAYERS, tokens.accentIcon, Modifier.size(15.dp))
            Spacer(Modifier.width(5.dp))
            Text(
                "$count",
                color = TextSoft,
                fontSize = 11.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
        }
    }
}

@Composable
private fun VolumeCard(
    state: DeckState,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    interacting: Boolean,
    onInteracting: (Boolean) -> Unit,
    pendingActions: Set<String>,
    modifier: Modifier,
) {
    val tokens = LocalDeckTokens.current
    var level by remember { mutableFloatStateOf(state.volume.level.toFloat()) }
    // The last level handed to the sender, so float wiggles inside one
    // percent do not resend it, and the level the finger chose that the
    // PC has not reported back yet.
    var lastRequested by remember { mutableStateOf<Int?>(null) }
    var pendingVolume by remember { mutableStateOf<PendingVolume?>(null) }
    val reportInteracting by rememberUpdatedState(onInteracting)

    // Polling never fights the finger: the chosen level is recorded on
    // every movement, not just at the end, so it stands while the
    // finger is down, in the moment the touch watcher reports the lift
    // before the slider reports the final level, and through stale
    // polls after it, until the PC reports that level or the grace
    // runs out (util/OptimisticState.kt).
    LaunchedEffect(state.volume.level, interacting, pendingVolume) {
        pendingVolume = reconciledPendingVolume(
            pendingVolume,
            state.volume.level,
            SystemClock.uptimeMillis(),
            interacting,
        )
        if (!interacting && pendingVolume == null) {
            level = state.volume.level.toFloat()
            lastRequested = null
        }
    }
    LaunchedEffect(pendingVolume, interacting) {
        val pending = pendingVolume ?: return@LaunchedEffect
        if (interacting) return@LaunchedEffect
        // If the PC never reports it (changed on the PC, send failed),
        // stop waiting and let polling take over again.
        val remaining = OPTIMISTIC_VOLUME_TIMEOUT_MS -
            (SystemClock.uptimeMillis() - pending.atMs)
        if (remaining > 0) delay(remaining)
        if (pendingVolume == pending) pendingVolume = null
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
            // The speaker itself is the mute switch, with a real tap
            // target; the slider below is untouched by it.
            Box(
                Modifier
                    .size(40.dp)
                    .clip(RoundedCornerShape(tokens.innerRadius))
                    .background(
                        if (muted) DeckPink.copy(alpha = 0.18f) else tokens.accent.copy(alpha = 0.18f),
                    )
                    .then(
                        if (Actions.MUTE_VOLUME in pendingActions) {
                            Modifier.border(1.5.dp, tokens.accent, RoundedCornerShape(tokens.innerRadius))
                        } else {
                            Modifier
                        },
                    )
                    .semantics {
                        contentDescription = if (muted) "Unmute PC" else "Mute PC"
                    }
                    .clickable(
                        enabled = state.volume.available &&
                            state.isAvailable(Actions.MUTE_VOLUME),
                    ) {
                        runAction(
                            Actions.MUTE_VOLUME,
                            if (muted) "Unmute" else "Mute",
                        )
                    },
                contentAlignment = Alignment.Center,
            ) {
                DeckIconImage(
                    if (muted) DeckIcon.SPEAKER_MUTED else DeckIcon.SPEAKER,
                    when {
                        !state.volume.available -> TextMuted
                        muted -> DeckPink
                        else -> tokens.accentIcon
                    },
                    Modifier.size(20.dp),
                )
            }
            Spacer(Modifier.width(10.dp))
            Text(
                when {
                    !state.volume.available -> "No output device"
                    // The PC's real output device when it names one; the
                    // muted state already reads above and in the icon.
                    state.volume.deviceName != null -> state.volume.deviceName
                    muted -> "Muted on the PC"
                    else -> "PC speakers"
                },
                color = TextSoft,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f),
            )
        }
        Spacer(Modifier.weight(1f))
        VolumeSlider(
            value = level,
            enabled = state.volume.available,
            muted = muted,
            onValueChange = { changed ->
                level = changed
                // Recorded before anything is sent, so no poll from
                // here on can snap the slider back under the finger.
                val requested = changed.roundToInt()
                pendingVolume = PendingVolume(requested, SystemClock.uptimeMillis())
                // Live while dragging; the sender coalesces and throttles.
                if (requested != lastRequested) {
                    lastRequested = requested
                    setVolume(requested, false)
                }
            },
            onValueChangeFinished = { finalLevel ->
                // Always offer the final level, even if it was already sent
                // mid-drag; the coalescer drops it only if it is the level
                // already in flight.
                level = finalLevel
                val requested = finalLevel.roundToInt()
                lastRequested = requested
                pendingVolume = PendingVolume(requested, SystemClock.uptimeMillis())
                // Final: once this send lands, state is asked for at
                // once rather than at the next poll tick.
                setVolume(requested, true)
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
fun SystemPage(
    state: DeckState,
    processSort: ProcessSort,
    onProcessSortChange: (ProcessSort) -> Unit,
) {
    val tokens = LocalDeckTokens.current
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
                    tokens.accent,
                    Modifier.fillMaxWidth().weight(1f).padding(vertical = 5.dp),
                    maxValue = 100.0,
                    // The same fixed scale and 25/50/75 lines as Home.
                    gridlines = true,
                )
                SubText("Last ${state.cpuHistory.size} seconds")
            }
            SystemMemoryCard(state, Modifier.weight(1f).fillMaxHeight())
        }
        Row(Modifier.weight(1f), horizontalArrangement = Gap) {
            StorageCard(state, Modifier.weight(1.15f).fillMaxHeight())
            DeckCard(Modifier.weight(0.85f).fillMaxHeight()) {
                NetworkLabel(state)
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
                    tokens.accent,
                    Modifier.fillMaxWidth().weight(1f).padding(top = 5.dp),
                )
            }
            ProcessesCard(
                state,
                processSort,
                onProcessSortChange,
                Modifier.weight(1f).fillMaxHeight(),
            )
        }
    }
}

@Composable
private fun SystemMemoryCard(state: DeckState, modifier: Modifier) {
    val percent = usedPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = usageColor(usageLevel(percent), DeckGreen)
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
    val tokens = LocalDeckTokens.current
    val disks = state.disks.take(3)
    DeckCard(modifier) {
        CardLabel("Storage")
        if (disks.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                SubText("No fixed drives reported")
            }
        }
        disks.forEach { disk ->
            val usedBytes = (disk.totalBytes - disk.freeBytes).coerceAtLeast(0L)
            val percent = usedPercent(usedBytes, disk.totalBytes)
            // The same warning thresholds as memory, the accent while there is
            // room: bar and percentage always agree.
            val color = usageColor(usageLevel(percent), tokens.accent)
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
                        "${Format.percent(percent)}%",
                        color = color,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                    )
                    Spacer(Modifier.width(8.dp))
                    Text(
                        "${Format.bytes(disk.freeBytes)} free",
                        color = TextMuted,
                        fontSize = 11.sp,
                        maxLines = 1,
                    )
                }
                Spacer(Modifier.height(5.dp))
                MeterBar(
                    Format.fraction(usedBytes, disk.totalBytes),
                    color,
                    barHeight = 8.dp,
                )
                // The protocol already carries the real total; with three
                // drives the extra line would crowd a short phone, so it
                // is the one thing that gives way.
                if (disks.size <= 2) {
                    Spacer(Modifier.height(4.dp))
                    SubText(
                        "${Format.bytes(usedBytes)} used of " +
                            Format.bytes(disk.totalBytes),
                    )
                }
            }
        }
        if (state.disks.size > disks.size) {
            // Three drives fit the card; the rest are counted, not hidden.
            SubText("+${state.disks.size - disks.size} more")
        }
    }
}

@Composable
private fun ProcessesCard(
    state: DeckState,
    requestedSort: ProcessSort,
    onSortChange: (ProcessSort) -> Unit,
    modifier: Modifier,
) {
    val tokens = LocalDeckTokens.current
    // Held to what this report can show: an older agent has no RAM
    // ranking, so there is no RAM option and no re-sorted CPU list
    // pretending to be one. The choice itself is stored the moment it
    // is tapped (see App.kt), apart from the settings draft.
    val sorts = availableProcessSorts(state.processRankings)
    val sort = effectiveProcessSort(requestedSort, state.processRankings)
    val processes = processesForSort(state.processes, state.processRankings, sort).take(5)
    DeckCard(modifier) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            CardLabel("Top processes")
            if (sorts.size > 1) {
                // In the card's existing header, small enough that the
                // rows keep the height the dots gave back. A tap here
                // is a tap, not a drag, so the pager is never in play.
                Row(
                    Modifier
                        .clip(CircleShape)
                        .background(Color(0x14FFFFFF))
                        .padding(2.dp),
                    horizontalArrangement = Arrangement.spacedBy(2.dp),
                ) {
                    sorts.forEach { option ->
                        val selected = option == sort
                        Box(
                            Modifier
                                .clip(CircleShape)
                                .background(if (selected) tokens.accent else Color.Transparent)
                                .semantics {
                                    contentDescription =
                                        "Sort processes by ${option.name}"
                                }
                                .clickable { onSortChange(option) }
                                .padding(horizontal = 8.dp, vertical = 2.dp),
                        ) {
                            Text(
                                option.name,
                                color = if (selected) tokens.onAccent else TextMuted,
                                fontSize = 10.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                            )
                        }
                    }
                }
            }
        }
        if (processes.isEmpty()) {
            Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                SubText("Nothing reported yet")
            }
        }
        processes.forEach { process ->
            // Weighted rows use the whole card whether the PC reports
            // five processes or two. The metric ranked by leads, in
            // white; the other follows quietly.
            val cpu = formatProcessCpu(process.cpuPercent)
            val ram = Format.bytes(process.memoryBytes)
            Row(
                Modifier.weight(1f).fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    friendlyProcessName(process.name),
                    color = TextSoft,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                Text(
                    if (sort == ProcessSort.RAM) ram else cpu,
                    color = Color.White,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                )
                Spacer(Modifier.width(6.dp))
                Text(
                    if (sort == ProcessSort.RAM) cpu else ram,
                    color = TextMuted,
                    fontSize = 12.sp,
                    maxLines = 1,
                )
            }
        }
    }
}

@Composable
fun ControlsPage(
    state: DeckState,
    controlIds: List<String>,
    runAction: RunAction,
    pendingActions: Set<String>,
    onConfirmRequest: (String) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Column(Modifier.fillMaxSize(), verticalArrangement = Gap) {
        // Exactly the chosen eight, in the user's order, in the
        // approved four-by-two grid.
        controlTiles(sanitizeControlIds(controlIds)).chunked(4).forEach { row ->
            Row(Modifier.weight(1f), horizontalArrangement = Gap) {
                row.forEach { action ->
                    val enabled = state.isAvailable(action.id)
                    val mutedTile = action.id == Actions.MUTE_VOLUME &&
                        enabled && state.volume.available && state.volume.muted
                    // Lit from the tap until the PC answers.
                    val pendingTile = action.id in pendingActions
                    Column(
                        Modifier
                            .weight(1f)
                            .fillMaxHeight()
                            .alpha(if (enabled) 1f else 0.35f)
                            .clip(RoundedCornerShape(tokens.cardRadius))
                            .background(
                                when {
                                    mutedTile -> Color(0xFF221319)
                                    pendingTile -> tokens.accentContainer
                                    else -> tokens.card
                                },
                            )
                            .border(
                                1.dp,
                                when {
                                    mutedTile -> DeckPink.copy(alpha = 0.65f)
                                    pendingTile -> tokens.accent
                                    else -> tokens.cardBorder
                                },
                                RoundedCornerShape(tokens.cardRadius),
                            )
                            .clickable(enabled = enabled) {
                                if (action.id in Actions.confirmedIds) {
                                    onConfirmRequest(action.id)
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
                                        tokens.accent.copy(alpha = 0.18f)
                                    },
                                ),
                            contentAlignment = Alignment.Center,
                        ) {
                            DeckIconImage(
                                controlIcon(action.id, mutedTile),
                                if (mutedTile) DeckPink else tokens.accentIcon,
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
}

/** Generic drawings for the fixed actions; no product's logo anywhere. */
fun controlIcon(actionId: String, muted: Boolean): DeckIcon = when (actionId) {
    Actions.CHROME -> DeckIcon.BROWSER
    Actions.BRAVE -> DeckIcon.BROWSER_WINDOW
    Actions.EDGE -> DeckIcon.COMPASS
    Actions.VSCODE -> DeckIcon.CODE
    Actions.FILES -> DeckIcon.FOLDER
    Actions.PREMIERE -> DeckIcon.FILM
    Actions.PHOTOSHOP -> DeckIcon.IMAGE
    Actions.NOTEPAD -> DeckIcon.NOTE
    Actions.CALCULATOR -> DeckIcon.CALCULATOR
    Actions.TASK_MANAGER -> DeckIcon.ACTIVITY
    Actions.SETTINGS -> DeckIcon.GEAR
    Actions.MUTE_VOLUME -> if (muted) DeckIcon.SPEAKER_MUTED else DeckIcon.SPEAKER
    Actions.LOCK_PC -> DeckIcon.LOCK
    Actions.SLEEP_PC -> DeckIcon.MOON
    Actions.DISPLAY_OFF -> DeckIcon.DISPLAY_OFF
    else -> DeckIcon.GEAR
}

/**
 * Lock, sleep and display-off are the controls worth a second thought,
 * from either page. The panel owns this dialog, so idle dimming can hold
 * its timer while the confirmation is on screen. A dialog is its own
 * window over the landscape panel, so it neither fights the pager nor
 * changes the orientation; only confirming sends the agent's fixed
 * action. There is no shutdown or restart to confirm.
 */
@Composable
fun ConfirmControlDialog(actionId: String, onDismiss: () -> Unit, onConfirm: () -> Unit) {
    val tokens = LocalDeckTokens.current
    val (title, body, confirm) = when (actionId) {
        Actions.SLEEP_PC -> Triple(
            "Sleep the PC?",
            "Windows goes to sleep straight away, and this panel will show " +
                "disconnected until the PC wakes.",
            "Sleep PC",
        )
        Actions.DISPLAY_OFF -> Triple(
            "Turn the display off?",
            "The PC screens go dark but the PC stays on. Moving the mouse " +
                "or pressing a key wakes them.",
            "Display Off",
        )
        else -> Triple(
            "Lock the PC?",
            "Windows locks straight away. You will need to sign in " +
                "on the PC to use it again.",
            "Lock PC",
        )
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = tokens.dialog,
        title = { Text(title, color = Color.White, fontWeight = FontWeight.Bold) },
        text = { Text(body, color = TextMuted) },
        confirmButton = {
            TextButton(onClick = onConfirm) {
                Text(confirm, color = tokens.accent, fontWeight = FontWeight.Bold)
            }
        },
        dismissButton = {
            TextButton(onClick = onDismiss) {
                Text("Cancel", color = TextSoft)
            }
        },
    )
}
