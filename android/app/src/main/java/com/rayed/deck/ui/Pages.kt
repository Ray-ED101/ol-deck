package com.rayed.deck.ui

import android.os.SystemClock

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.getValue
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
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
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.hardwareTitle
import com.rayed.deck.util.PendingVolume
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.availableProcessSorts
import com.rayed.deck.util.effectiveProcessSort
import com.rayed.deck.util.formatClock
import com.rayed.deck.util.formatProcessCpu
import com.rayed.deck.util.formatProcessNetwork
import com.rayed.deck.util.processSortLabel
import com.rayed.deck.util.friendlyProcessName
import com.rayed.deck.util.graphHistory
import com.rayed.deck.util.homeShortcutTiles
import com.rayed.deck.util.mediaSwitchCount
import com.rayed.deck.util.mediaTimeline
import com.rayed.deck.util.processesForSort
import com.rayed.deck.util.reconciledPendingVolume
import com.rayed.deck.util.sanitizeHomeShortcutIds
import com.rayed.deck.util.shownTileSubtitle
import com.rayed.deck.util.usedPercent
import com.rayed.deck.util.usageLevel
import kotlinx.coroutines.delay
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.roundToInt

/** (action id, display title) -> run it on the PC and report back. */
typealias RunAction = (String, String) -> Unit

// The cards the layout places (ui/PanelGrid.kt). Inside each one the
// content is spread over the height it is actually given — weighted
// spacers, weighted rows, charts that take the leftover space — and a
// card made small in the editor gives up its quietest lines first
// rather than clipping its important ones.
//
// Text renamed in the PC editor (util/PanelLayout.kt) arrives as a
// title and subtitle override on each card. The title replaces the
// card's label. The subtitle replaces one secondary line, card by
// card: CPU and CPU history their history line, Memory its available
// line, System memory its available/total row, Clock its PC-uptime
// line (the date stays, and has its own toggle), System network its
// network-rate line, Volume its device line. Home Network, Media,
// Shortcuts, Storage and Top processes have no secondary line that is
// not a measurement, so a subtitle there stands as one small extra
// line and the weighted content gives it the room. The time, every
// measured number, a song and its artist, process and drive names and
// percentages, and a "+N more" count are never replaced.

@Composable
fun CpuCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
    // CPU_HISTORY's shipped element ids have no separate "detail"
    // (it lived inside the graph), so its history line is drawn
    // plainly in the same place rather than inventing a synced id
    // the PC contract would drop. The drawing is otherwise one card.
    detailElement: Boolean = true,
) {
    val tokens = LocalDeckTokens.current
    DeckCard(modifier) {
        // The shared CPU/GPU header, fixed slots and all.
        HardwareHeader(
            hardwareTitle(titleOverride, state.cpuName, "CPU"),
            state.cpuTemperatureCelsius,
            "${Format.percent(state.cpuPercent)}%",
        )
        // No meter bar: the header number is the exact level, and a bar
        // under it only repeated it. The real history, on the same
        // fixed 0-100 scale as System, shows where it has been.
        MovableElement("graph", Modifier.fillMaxWidth().weight(1f)) {
            Sparkline(
                graphHistory(state.cpuHistory, state.cpuPercent),
                tokens.accent,
                Modifier.fillMaxSize().padding(vertical = 2.dp),
                maxValue = 100.0,
                gridlines = true,
                usageStress = true,
            )
        }
        val detail = subtitleOverride ?: if (state.cpuHistory.size >= 2) {
            "Last ${state.cpuHistory.size} seconds"
        } else {
            "Collecting history"
        }
        if (detailElement) {
            MovableElement("detail") { SubText(detail) }
        } else {
            SubText(detail)
        }
    }
}

@Composable
fun NetworkCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val rateUnit = LocalNetworkRateUnit.current
    DeckCard(modifier) {
        NetworkLabel(state, titleOverride)
        MovableElement("graph", Modifier.fillMaxWidth().weight(1f)) {
            Sparkline(
                state.network.historyDownBytesPerSecond,
                tokens.accent,
                Modifier.fillMaxSize().padding(vertical = 2.dp),
            )
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
            MovableElement("down") {
                Text(
                    "↓ ${Format.networkRate(state.network.downBytesPerSecond, rateUnit)} ${rateUnit.label}",
                    color = tokens.textSoft,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                )
            }
            MovableElement("up") {
                Text(
                    "↑ ${Format.networkRate(state.network.upBytesPerSecond, rateUnit)}",
                    color = tokens.textMuted,
                    fontSize = 12.sp,
                    maxLines = 1,
                )
            }
        }
        // Only a subtitle the user wrote; a sample invents none.
        shownTileSubtitle(subtitleOverride)?.let {
            MovableElement("detail") { SubText(it) }
        }
    }
}

/**
 * The Shortcuts card: four fixed actions in the order the layout
 * carries. They are chosen in the editor now, on the card itself;
 * confirmations and the muted state follow an action wherever it is.
 */
@Composable
fun ShortcutsCard(
    state: DeckState,
    shortcutIds: List<String>,
    shortcutLabels: List<String> = emptyList(),
    /** Each button's own picked logo, by button place. */
    shortcutLogos: Map<Int, ImageBitmap> = emptyMap(),
    iconThemed: Boolean = true,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
    runAction: RunAction,
    pendingActions: Set<String>,
    onConfirmRequest: (String) -> Unit,
    modifier: Modifier,
) {
    DeckCard(modifier) {
        MovableElement("title") { CardLabel(titleOverride ?: "Shortcuts") }
        shownTileSubtitle(subtitleOverride)?.let {
            MovableElement("subtitle") { SubText(it) }
        }
        Spacer(Modifier.height(8.dp))
        Column(Modifier.weight(1f).fillMaxWidth()) {
                homeShortcutTiles(sanitizeHomeShortcutIds(shortcutIds))
                    .chunked(2).forEachIndexed { index, pair ->
                        if (index > 0) Spacer(Modifier.height(7.dp))
                        Row(
                            Modifier.weight(1f),
                            horizontalArrangement = Arrangement.spacedBy(7.dp),
                        ) {
                            pair.forEachIndexed { column, action ->
                                val enabled = state.isAvailable(action.id)
                                val mutedShortcut = action.id == Actions.MUTE_VOLUME &&
                                    enabled && state.volume.available && state.volume.muted
                                // A renamed button keeps its name muted or not,
                                // like a renamed action tile; the highlight is
                                // what says the PC sound is off.
                                val renamed = shortcutLabels.getOrNull(index * 2 + column)
                                    ?.takeIf { it.isNotBlank() }
                                val buttonTitle = renamed
                                    ?: if (mutedShortcut) "Unmute" else action.title
                                MovableElement(
                                    "button${index * 2 + column + 1}",
                                    Modifier.weight(1f).fillMaxHeight(),
                                ) {
                                ShortcutButton(
                                    buttonTitle,
                                    enabled = enabled,
                                    modifier = Modifier.fillMaxSize(),
                                    pending = action.id in pendingActions,
                                    highlighted = mutedShortcut,
                                    running = enabled &&
                                        state.actionRunning[action.id] == true,
                                    logo = shortcutLogos[index * 2 + column],
                                    iconThemed = iconThemed,
                                ) {
                                    if (action.id in Actions.confirmedIds) {
                                        onConfirmRequest(action.id)
                                    } else {
                                        runAction(action.id, buttonTitle)
                                    }
                                }
                                }
                            }
                        }
                    }
        }
    }
}

/** The Network label with the PC's ping, in the card's existing header. */
@Composable
private fun NetworkLabel(state: DeckState, titleOverride: String? = null) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
        MovableElement("title") { CardLabel(titleOverride ?: "Network") }
        MovableElement("ping") {
            Text(
                Format.ping(state.network.pingMs),
                color = LocalDeckTokens.current.textMuted,
                fontSize = 11.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
            )
        }
    }
}

@Composable
fun HomeMemoryCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val percent = usedPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = tokens.usageColor(usageLevel(percent), tokens.accent)
    DeckCard(modifier) {
        MovableElement("title") { CardLabel(titleOverride ?: "Memory") }
        // The reading, then the bar as a real piece of the tile, then
        // its figures: the height is shared between them instead of
        // pooling in one empty middle.
        Spacer(Modifier.weight(0.4f))
        MovableElement("value") { BigPercent(Format.percent(percent)) }
        Spacer(Modifier.weight(0.6f))
        MovableElement("bar", Modifier.fillMaxWidth()) {
            MeterBar(
                Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
                color,
                barHeight = 14.dp,
            )
        }
        Spacer(Modifier.height(8.dp))
        MovableElement("detail") {
            Text(
                "${Format.bytes(state.memory.usedBytes)} of " +
                    Format.bytes(state.memory.totalBytes),
                color = tokens.textSoft,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        MovableElement("extra") {
            SubText(subtitleOverride ?: "${Format.bytes(availableBytes(state))} available")
        }
    }
}

private fun availableBytes(state: DeckState): Long =
    (state.memory.totalBytes - state.memory.usedBytes).coerceAtLeast(0L)

@Composable
fun ClockCard(
    state: DeckState,
    settings: PanelSettings,
    ciRepo: GitHubRepo?,
    ciRun: CiRun?,
    modifier: Modifier,
    // A card made small gives up CI, then uptime; the time stays.
    compact: Boolean = false,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    var now by remember { mutableStateOf(Date()) }
    LaunchedEffect(settings.showClockSeconds) {
        while (true) {
            // Every second only while seconds are shown; otherwise
            // wake just past the next minute, never a 1s redraw loop
            // for a clock that changes sixty times an hour.
            delay(
                if (settings.showClockSeconds) {
                    1_000
                } else {
                    60_050 - System.currentTimeMillis() % 60_000
                },
            )
            now = Date()
        }
    }
    val clock = remember(now, settings.use24HourClock, settings.showClockSeconds) {
        formatClock(now, settings.use24HourClock, settings.showClockSeconds)
    }
    val date = remember(now) {
        SimpleDateFormat("EEEE, d MMMM", Locale.getDefault()).format(now)
    }
    val tokens = LocalDeckTokens.current
    DeckCard(modifier) {
        MovableElement("title") {
            CardLabel(titleOverride ?: state.hostName.ifBlank { "PC" })
        }
        // The time and date sit in the middle of the card, not under
        // the label with the bottom half left over.
        Spacer(Modifier.weight(1f))
        MovableElement("value") {
                Row(verticalAlignment = Alignment.Bottom) {
                    Text(
                        clock.time,
                        color = tokens.text,
                        // Seconds earn their room from the digits, not the card.
                        fontSize = if (settings.showClockSeconds) 34.sp else 42.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                    )
                    if (clock.suffix.isNotEmpty()) {
                        Text(
                            " ${clock.suffix}",
                            color = tokens.textMuted,
                            fontSize = 14.sp,
                            fontWeight = FontWeight.Bold,
                            modifier = Modifier.padding(bottom = 7.dp),
                        )
                    }
                }
        }
        if (settings.showClockDate || LocalStaticEditorPreview.current) {
            MovableElement("date") {
                Text(
                    date,
                    color = tokens.textSoft,
                    fontSize = 13.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
        MovableElement("detail") {
                // A subtitle the user wrote stands even on a compact card;
                // the uptime it replaces is the line that gives way.
                if (subtitleOverride != null) {
                    SubText(subtitleOverride)
                } else if (!compact) {
                    SubText("PC uptime ${Format.uptime(state.uptimeSeconds)}")
                }
        }
        if (LocalStaticEditorPreview.current &&
            !(settings.showGitHubCi && ciRepo != null && ciRun != null)
        ) {
            MovableElement("ci") { SubText("CI · sample") }
        }
        if (!compact && settings.showGitHubCi && ciRepo != null && ciRun != null) {
            MovableElement("ci") {
              Column {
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
                                        CiStatus.OTHER -> tokens.textMuted
                                    },
                                ),
                        )
                        Spacer(Modifier.width(7.dp))
                        Text(
                            listOfNotNull(ciRepo.repo, ciRun.label, ciRun.branch, age)
                                .joinToString(" · "),
                            color = tokens.textSoft,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                        )
                    }
              }
            }
        }
        Spacer(Modifier.weight(1f))
    }
}

@Composable
fun MediaCard(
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
    // Artwork caps, then drops first: the title, timeline and
    // transport are the card; the square must not devour them.
    showArtwork: Boolean = true,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val hasTimeline = mediaTimeline(state.media.positionMs, state.media.durationMs) != null
    // Null for one session or an older agent: no switch, and the card
    // is the shipped one untouched.
    val switchCount = mediaSwitchCount(state.mediaSessions)
    // The cover's own colour as a wash, sampled once per artwork
    // (ui/ArtworkImage.kt), never over a background the tile chose.
    val tint = remember(artwork) { artwork?.let(::artworkTint) }
        ?.takeIf { !tokens.customCard }
    DeckCard(modifier, tint = tint) {
        Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            if (showArtwork) {
            MovableElement("artwork", Modifier.fillMaxHeight()) {
                Box(
                    Modifier
                        .fillMaxHeight()
                        .widthIn(max = 150.dp * (LocalTileFrame.current?.scale ?: 1f))
                        .aspectRatio(1f, matchHeightConstraintsFirst = true)
                        .clip(RoundedCornerShape(tokens.innerRadius))
                        // Flat accent surface, no gradient: the cover
                        // is the colour here, the fallback is not.
                        .background(tokens.accent.copy(alpha = 0.18f)),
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
            }
            Spacer(Modifier.width(16.dp))
            }
            // A box only so the source switch can sit over the
            // header's empty right end (below); the column inside is
            // the shipped one, at the shipped size.
            Box(Modifier.weight(1f).fillMaxHeight()) {
                Column(Modifier.fillMaxSize()) {
                    MovableElement("title") {
                        CardLabel(titleOverride ?: "Now playing")
                    }
                    Spacer(Modifier.height(3.dp))
                    run {
                            val title = when {
                                !state.media.available -> "Unavailable on this PC"
                                state.media.title == null -> "Nothing playing"
                                else -> state.media.title
                            }
                        MovableElement("track", Modifier.fillMaxWidth()) {
                            Text(
                                title,
                                color = tokens.text,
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
                        }
                        MovableElement("artist", Modifier.fillMaxWidth()) {
                            Text(
                                state.media.artist ?: if (state.media.available) {
                                    "Media keys still work"
                                } else {
                                    "The PC is not reporting media"
                                },
                                color = tokens.textMuted,
                                fontSize = 12.sp,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                            )
                        }
                        // The song and artist above are the PC's, always;
                        // a renamed subtitle is one small line of its own.
                        shownTileSubtitle(subtitleOverride)?.let { MovableElement("subtitle") { SubText(it) } }
                    }
                    Spacer(Modifier.weight(1f))
                    MovableElement("progress", Modifier.fillMaxWidth()) {
                        Column {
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
                        }
                    }
                    Row(
                            Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceEvenly,
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            MovableElement("previous") {
                            MediaButton(
                                MediaGlyph.PREVIOUS,
                                primary = false,
                                enabled = state.isAvailable(Actions.MEDIA_PREVIOUS),
                                description = "Previous track",
                                compact = hasTimeline,
                                pending = Actions.MEDIA_PREVIOUS in pendingActions,
                            ) { runAction(Actions.MEDIA_PREVIOUS, "Previous") }
                            }
                            MovableElement("play") {
                            MediaButton(
                                if (state.media.isPlaying) MediaGlyph.PAUSE else MediaGlyph.PLAY,
                                primary = true,
                                enabled = state.isAvailable(Actions.MEDIA_PLAY_PAUSE),
                                description = if (state.media.isPlaying) "Pause" else "Play",
                                compact = hasTimeline,
                                pending = Actions.MEDIA_PLAY_PAUSE in pendingActions,
                            ) { runAction(Actions.MEDIA_PLAY_PAUSE, "Play / pause") }
                            }
                            MovableElement("next") {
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
                }
                switchCount?.let { count ->
                    MovableElement("switch", Modifier.align(Alignment.TopEnd)) {
                        MediaSwitch(
                            count,
                            pending = mediaSwitchPending,
                            modifier = Modifier,
                            onClick = onMediaSwitchRequest,
                        )
                    }
                }
            }
        }
    }
}

/**
 * The media-source switch, only while the PC reports two or more
 * sessions. The card is tight at any size, so this takes no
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
            .clickable(enabled = !pending && LocalElementEdit.current == null, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Row(
            Modifier
                .height(24.dp)
                .clip(RoundedCornerShape(8.dp))
                .background(
                    if (pending) tokens.accent.copy(alpha = 0.24f) else tokens.text.copy(alpha = 0.08f),
                )
                .border(
                    1.dp,
                    if (pending) tokens.accent else tokens.cardBorder,
                    RoundedCornerShape(8.dp),
                )
                .padding(horizontal = 9.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            DeckIconImage(DeckIcon.LAYERS, tokens.accentIcon, Modifier.size(15.dp))
            Spacer(Modifier.width(5.dp))
            Text(
                "$count",
                color = tokens.textSoft,
                fontSize = 11.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
        }
    }
}

@Composable
fun VolumeCard(
    state: DeckState,
    runAction: RunAction,
    setVolume: (Int, Boolean) -> Unit,
    onInteracting: (Boolean) -> Unit,
    pendingActions: Set<String>,
    modifier: Modifier,
    compact: Boolean = false,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
    setAudioDefault: (String, String) -> Unit = { _, _ -> },
    refreshStateNow: () -> Unit = {},
    sliderOrientation: SliderOrientation = SliderOrientation.HORIZONTAL,
) {
    val tokens = LocalDeckTokens.current
    var audioPicker by remember { mutableStateOf<String?>(null) }
    var level by remember { mutableFloatStateOf(state.volume.level.toFloat()) }
    // The last level handed to the sender, so float wiggles inside one
    // percent do not resend it, and the level the finger chose that the
    // PC has not reported back yet.
    var lastRequested by remember { mutableStateOf<Int?>(null) }
    var pendingVolume by remember { mutableStateOf<PendingVolume?>(null) }
    // This card's own finger, not the panel's: a second Volume card
    // keeps following the polls while this one is dragged, and this
    // one is never held still by a drag on its duplicate. The panel
    // is told on the change only, so it can count the drags holding
    // the pager still.
    var interacting by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(value)
        }
    }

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
    // A short tile keeps every control by giving the slider strip
    // and the mute switch less room, never by clipping the source
    // chips off the card's edge (the minimum tile did exactly that).
    val small = (LocalTileFrame.current?.height ?: 160.dp) < 150.dp
    val onLevelChange: (Float) -> Unit = { changed ->
        level = changed
        // Recorded before anything is sent, so no poll from here on
        // can snap the slider back under the finger.
        val requested = changed.roundToInt()
        pendingVolume = PendingVolume(requested, SystemClock.uptimeMillis())
        // Live while dragging; the sender coalesces and throttles.
        if (requested != lastRequested) {
            lastRequested = requested
            setVolume(requested, false)
        }
    }
    val onLevelFinished: (Float) -> Unit = { finalLevel ->
        // Always offer the final level, even if it was already sent
        // mid-drag; the coalescer drops it only if it is the level
        // already in flight.
        level = finalLevel
        val requested = finalLevel.roundToInt()
        lastRequested = requested
        pendingVolume = PendingVolume(requested, SystemClock.uptimeMillis())
        setVolume(requested, true)
    }
    // Swipe-versus-slider, unchanged from v0.2 and the same in both
    // orientations: this only watches touches in the initial pass
    // and consumes nothing, outside the slider's own pointer input,
    // so it reports the finger down before the slider or the pager
    // see any movement and the pager is switched off for exactly as
    // long as the finger stays on the slider.
    val watcher = Modifier.pointerInput(state.volume.available) {
        if (!state.volume.available) return@pointerInput
        awaitPointerEventScope {
            while (true) {
                val event = awaitPointerEvent(PointerEventPass.Initial)
                reportInteracting(event.changes.any { it.pressed })
            }
        }
    }
    DeckCard(modifier) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            MovableElement("title") { CardLabel(titleOverride ?: "Volume") }
            MovableElement("value") {
                Text(
                    when {
                        !state.volume.available -> "—"
                        muted -> "Muted · ${level.roundToInt()}%"
                        else -> "${level.roundToInt()}%"
                    },
                    color = if (muted) DeckPink else tokens.text,
                    fontSize = 15.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                )
            }
        }
        if (sliderOrientation == SliderOrientation.VERTICAL) {
            Spacer(Modifier.height(6.dp))
            Row(Modifier.weight(1f).fillMaxWidth()) {
                MovableElement("slider", Modifier.width(52.dp).fillMaxHeight()) {
                    VerticalVolumeSlider(
                        value = level,
                        enabled = state.volume.available,
                        muted = muted,
                        onValueChange = onLevelChange,
                        onValueChangeFinished = onLevelFinished,
                        modifier = Modifier.fillMaxSize().then(watcher),
                    )
                }
                Spacer(Modifier.width(10.dp))
                Column(
                    Modifier.weight(1f).fillMaxHeight(),
                    verticalArrangement = Arrangement.Center,
                ) {
                    Row(
                        Modifier.fillMaxWidth(),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        VolumeMuteElement(state, muted, pendingActions, small, runAction)
                        if (!compact || subtitleOverride != null) {
                            Spacer(Modifier.width(10.dp))
                            MovableElement("detail", Modifier.weight(1f)) {
                                VolumeDetailText(state, muted, subtitleOverride)
                            }
                        }
                    }
                    state.audioDevices?.let { devices ->
                        Spacer(Modifier.height(8.dp))
                        MovableElement("output", Modifier.fillMaxWidth()) {
                            SelectorChip(
                                "Out: ${devices.outputs.firstOrNull { it.current }?.name ?: "—"}",
                                enabled = devices.outputs.isNotEmpty(),
                            ) { audioPicker = "output" }
                        }
                        Spacer(Modifier.height(6.dp))
                        MovableElement("input", Modifier.fillMaxWidth()) {
                            SelectorChip(
                                "In: ${devices.inputs.firstOrNull { it.current }?.name ?: "—"}",
                                enabled = devices.inputs.isNotEmpty(),
                            ) { audioPicker = "input" }
                        }
                    }
                }
            }
        } else {
            Spacer(Modifier.weight(1f))
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                VolumeMuteElement(state, muted, pendingActions, small, runAction)
                if (!compact || subtitleOverride != null) {
                    Spacer(Modifier.width(10.dp))
                    MovableElement("detail", Modifier.weight(1f)) {
                        VolumeDetailText(state, muted, subtitleOverride)
                    }
                }
            }
            Spacer(Modifier.weight(1f))
            MovableElement("slider", Modifier.fillMaxWidth()) {
                VolumeSlider(
                    value = level,
                    enabled = state.volume.available,
                    muted = muted,
                    onValueChange = onLevelChange,
                    onValueChangeFinished = onLevelFinished,
                    modifier = watcher,
                    sliderHeight = if (small) 30.dp else 48.dp,
                )
            }
            // Sound sources (v0.7.5), only when the agent reports them: an
            // older agent's card is exactly the shipped one.
            state.audioDevices?.let { devices ->
                Row(
                    Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    MovableElement("output", Modifier.weight(1f)) {
                        SelectorChip(
                            "Out: ${devices.outputs.firstOrNull { it.current }?.name ?: "—"}",
                            enabled = devices.outputs.isNotEmpty(),
                        ) { audioPicker = "output" }
                    }
                    MovableElement("input", Modifier.weight(1f)) {
                        SelectorChip(
                            "In: ${devices.inputs.firstOrNull { it.current }?.name ?: "—"}",
                            enabled = devices.inputs.isNotEmpty(),
                        ) { audioPicker = "input" }
                    }
                }
            }
        }
    }
    audioPicker?.let { kind ->
        val devices = if (kind == "output") state.audioDevices?.outputs
        else state.audioDevices?.inputs
        if (devices != null) {
            ChoicePicker(
                title = if (kind == "output") "Sound output" else "Sound input",
                labels = devices.map { it.name },
                current = devices.indexOfFirst { it.current },
                onRefresh = refreshStateNow,
                onDismiss = { audioPicker = null },
                onPick = {
                    setAudioDefault(devices[it].id, kind)
                    audioPicker = null
                },
            )
        }
    }
}

/** The speaker itself is the mute switch, with a real tap target. */
@Composable
private fun VolumeMuteElement(
    state: DeckState,
    muted: Boolean,
    pendingActions: Set<String>,
    small: Boolean,
    runAction: RunAction,
) {
    val tokens = LocalDeckTokens.current
    MovableElement("mute") {
        Box(
            Modifier
                .size(if (small) 32.dp else 40.dp)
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
                    !state.volume.available -> tokens.textMuted
                    muted -> DeckPink
                    else -> tokens.accentIcon
                },
                Modifier.size(20.dp),
            )
        }
    }
}

@Composable
private fun VolumeDetailText(state: DeckState, muted: Boolean, subtitleOverride: String?) {
    Text(
        when {
            !state.volume.available -> "No output device"
            subtitleOverride != null -> subtitleOverride
            // The PC's real output device when it names one; the
            // muted state already reads above and in the icon.
            state.volume.deviceName != null -> state.volume.deviceName
            muted -> "Muted on the PC"
            else -> "PC speakers"
        },
        color = LocalDeckTokens.current.textSoft,
        fontSize = 13.sp,
        fontWeight = FontWeight.SemiBold,
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
    )
}

/**
 * The System page's CPU tile. It shipped as a second drawing
 * (small number in the header, "CPU history" title, history line
 * inside the graph) for the same readings Home showed large, which
 * read as a different card. Both kinds now draw [CpuCard] whole —
 * same shared header, fixed-scale graph and
 * history line, adapting only to the size each saved rectangle
 * gives it. The kind, rectangle, config and element offsets of a
 * saved CPU_HISTORY tile are untouched; it is only a wider starting
 * preset in the catalogue now.
 */
@Composable
fun CpuHistoryCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    CpuCard(state, modifier, titleOverride, subtitleOverride, detailElement = false)
}

@Composable
fun SystemNetworkCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val rateUnit = LocalNetworkRateUnit.current
    DeckCard(modifier) {
        NetworkLabel(state, titleOverride)
        Spacer(Modifier.height(4.dp))
        MovableElement("value") {
            Text(
                Format.networkRate(state.network.downBytesPerSecond, rateUnit),
                color = tokens.text,
                fontSize = 30.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
            )
        }
        MovableElement("detail") {
            SubText(
                subtitleOverride
                    ?: "${rateUnit.label} down · " +
                        "${Format.networkRate(state.network.upBytesPerSecond, rateUnit)} up",
            )
        }
        MovableElement("graph", Modifier.fillMaxWidth().weight(1f)) {
            Sparkline(
                state.network.historyDownBytesPerSecond,
                tokens.accent,
                Modifier.fillMaxSize().padding(top = 5.dp),
            )
        }
    }
}

@Composable
fun SystemMemoryCard(
    state: DeckState,
    modifier: Modifier,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val percent = usedPercent(state.memory.usedBytes, state.memory.totalBytes)
    val color = tokens.usageColor(usageLevel(percent), tokens.accent)
    DeckCard(modifier) {
        MovableElement("title") { CardLabel(titleOverride ?: "Memory") }
        Spacer(Modifier.weight(0.5f))
        MovableElement("value") { BigPercent(Format.percent(percent)) }
        MovableElement("detail") {
            Text(
                "${Format.bytes(state.memory.usedBytes)} used",
                color = tokens.textSoft,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
            )
        }
        Spacer(Modifier.weight(1f))
        MovableElement("bar", Modifier.fillMaxWidth()) {
            MeterBar(
                Format.fraction(state.memory.usedBytes, state.memory.totalBytes),
                color,
                barHeight = 14.dp,
            )
        }
        Spacer(Modifier.height(8.dp))
        MovableElement("extra", Modifier.fillMaxWidth()) {
            if (subtitleOverride != null) {
                SubText(subtitleOverride)
            } else {
                // Two named figures, the second right-aligned, so
                // the bottom of the tile carries its share instead
                // of one quiet line under a pool of empty card.
                Row(
                    Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                ) {
                    Column {
                        CardLabel("Available")
                        Text(
                            Format.bytes(availableBytes(state)),
                            color = tokens.textSoft,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                        )
                    }
                    Column(horizontalAlignment = Alignment.End) {
                        CardLabel("Total")
                        Text(
                            Format.bytes(state.memory.totalBytes),
                            color = tokens.textSoft,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            textAlign = TextAlign.End,
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun StorageCard(
    state: DeckState,
    modifier: Modifier,
    driveCount: Int = 3,
    /** The used-of-total lines fit whole (util/PanelLogic.kt). */
    showTotals: Boolean = false,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val grown = LocalTileFrame.current?.scale ?: 1f
    val disks = state.disks.take(driveCount)
    DeckCard(modifier) {
        MovableElement("title") { CardLabel(titleOverride ?: "Storage") }
        Column(Modifier.weight(1f).fillMaxWidth()) {
                if (disks.isEmpty()) {
                    Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                        UnavailableText("No fixed drives reported")
                    }
                }
                disks.forEachIndexed { slot, disk ->
                    val usedBytes = (disk.totalBytes - disk.freeBytes).coerceAtLeast(0L)
                    val percent = usedPercent(usedBytes, disk.totalBytes)
                    // The same warning thresholds as memory, the accent while there is
                    // room: bar and percentage always agree.
                    val color = tokens.usageColor(usageLevel(percent), tokens.accent)
                    // Each drive owns an equal share of the card, centred in it,
                    // so two drives spread out instead of ending halfway down.
                    SlotElement(
                        if (slot < 4) "row${slot + 1}" else null,
                        Modifier.weight(1f).fillMaxWidth(),
                    ) {
                    Column(
                        Modifier.fillMaxSize(),
                        verticalArrangement = Arrangement.Center,
                    ) {
                        Row(
                            Modifier.fillMaxWidth(),
                            horizontalArrangement = Arrangement.SpaceBetween,
                        ) {
                            Text(
                                listOf(disk.name, disk.label).filter { it.isNotBlank() }
                                    .joinToString(" "),
                                color = tokens.textSoft,
                                fontSize = 13.sp,
                                fontWeight = FontWeight.SemiBold,
                                maxLines = 1,
                                overflow = TextOverflow.Ellipsis,
                                modifier = Modifier.weight(1f),
                            )
                            // Percent and free as one right-hand
                            // group with a small fixed gap: the percent
                            // ends its slot, the free figure starts
                            // right after it at its natural width, so
                            // no fixed column can strand them apart.
                            Text(
                                "${Format.percent(percent)}%",
                                color = color,
                                fontSize = 11.sp,
                                fontWeight = FontWeight.Bold,
                                maxLines = 1,
                                textAlign = TextAlign.End,
                                modifier = Modifier.width(34.dp * grown),
                            )
                            Spacer(Modifier.width(6.dp * grown))
                            Text(
                                "${Format.bytes(disk.freeBytes)} free",
                                color = tokens.textMuted,
                                fontSize = 11.sp,
                                maxLines = 1,
                            )
                        }
                        Spacer(Modifier.height(4.dp))
                        MeterBar(
                            Format.fraction(usedBytes, disk.totalBytes),
                            color,
                            barHeight = 6.dp,
                        )
                        // The real total only where the fit says the
                        // whole line stands clear of the next row.
                        if (showTotals) {
                            Spacer(Modifier.height(4.dp))
                            SubText(
                                "${Format.bytes(usedBytes)} used of " +
                                    Format.bytes(disk.totalBytes),
                            )
                        }
                    }
                    }
                }
                shownTileSubtitle(subtitleOverride)?.let { MovableElement("subtitle") { SubText(it) } }
                if (state.disks.size > disks.size) {
                    // What fits is shown; the rest are counted, not hidden.
                    MovableElement("more") {
                        SubText("+${state.disks.size - disks.size} more")
                    }
                }
        }
    }
}

@Composable
fun ProcessesCard(
    state: DeckState,
    requestedSort: ProcessSort,
    onSortChange: (ProcessSort) -> Unit,
    modifier: Modifier,
    rowCount: Int = 5,
    showSecondary: Boolean = true,
    titleOverride: String? = null,
    subtitleOverride: String? = null,
) {
    val tokens = LocalDeckTokens.current
    val rateUnit = LocalNetworkRateUnit.current
    // Held to what this report can show: an older agent has no RAM
    // ranking and a PC that cannot rank GPU use sends none, so those
    // options simply are not there and no re-sorted CPU list pretends
    // to be one. Only the showing falls back — the stored choice is
    // the panel's and is never rewritten here, so a GPU choice is
    // still the choice when the ranking comes back. The choice itself
    // is stored the moment it is tapped (see App.kt), apart from the
    // settings draft.
    val sorts = availableProcessSorts(state.processRankings)
    val sort = effectiveProcessSort(requestedSort, state.processRankings)
    val processes = processesForSort(state.processes, state.processRankings, sort).take(rowCount)
    val grown = LocalTileFrame.current?.scale ?: 1f
    DeckCard(modifier) {
        Row(
            Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            MovableElement("title", Modifier.weight(1f)) {
                CardLabel(titleOverride ?: "Top processes")
            }
            MovableElement("sort") {
                if (sorts.size > 1) {
                    // In the card's existing header, small enough that the
                    // rows keep the height the dots gave back. A tap here
                    // is a tap, not a drag, so the pager is never in play.
                    Row(
                        Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .background(tokens.text.copy(alpha = 0.08f))
                            .padding(2.dp),
                        horizontalArrangement = Arrangement.spacedBy(2.dp),
                    ) {
                        sorts.forEach { option ->
                            val selected = option == sort
                            Box(
                                Modifier
                                    .clip(RoundedCornerShape(6.dp))
                                    .background(if (selected) tokens.accent else Color.Transparent)
                                    .semantics {
                                        contentDescription =
                                            "Sort processes by " +
                                                if (option == ProcessSort.NETWORK) {
                                                    "network"
                                                } else {
                                                    option.name
                                                }
                                    }
                                    .clickable { onSortChange(option) }
                                    .padding(horizontal = 10.dp, vertical = 6.dp),
                            ) {
                                Text(
                                    processSortLabel(option),
                                    color = if (selected) tokens.onAccent else tokens.textMuted,
                                    fontSize = 10.sp,
                                    fontWeight = FontWeight.Bold,
                                    maxLines = 1,
                                )
                            }
                        }
                    }
                }
            }
        }
        Column(Modifier.weight(1f).fillMaxWidth()) {
                if (processes.isEmpty()) {
                    Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.CenterStart) {
                        UnavailableText("Nothing reported yet")
                    }
                }
                processes.forEachIndexed { slot, process ->
                    // Weighted rows use the whole card whether the PC reports
                    // five processes or two. The metric ranked by leads, in
                    // white; the other follows quietly.
                    val cpu = formatProcessCpu(process.cpuPercent)
                    val ram = Format.bytes(process.memoryBytes)
                    // A ranked row whose own figure did not arrive says so;
                    // it is never dressed up as 0%.
                    val gpu = process.gpuPercent?.let(::formatProcessCpu) ?: "—"
                    val network = formatProcessNetwork(
                        process.networkDownBytesPerSecond,
                        process.networkUpBytesPerSecond,
                        rateUnit,
                    )
                    SlotElement(
                        if (slot < 6) "row${slot + 1}" else null,
                        Modifier.weight(1f).fillMaxWidth(),
                    ) {
                    Row(
                        Modifier.fillMaxSize(),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Text(
                            friendlyProcessName(process.name),
                            color = tokens.textSoft,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.weight(1f),
                        )
                        Text(
                            when (sort) {
                                ProcessSort.CPU -> cpu
                                ProcessSort.RAM -> ram
                                ProcessSort.GPU -> gpu
                                ProcessSort.NETWORK -> network
                            },
                            color = tokens.text,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.Bold,
                            maxLines = 1,
                            textAlign = TextAlign.End,
                            // A column, not a ragged edge; network's
                            // two figures keep their natural width.
                            modifier = if (sort == ProcessSort.NETWORK) {
                                Modifier
                            } else {
                                Modifier.width(58.dp * grown)
                            },
                        )
                        // Network already carries two figures; a third
                        // would only squeeze the app's name away.
                        if (showSecondary && sort != ProcessSort.NETWORK) {
                        Spacer(Modifier.width(6.dp))
                        Text(
                            // RAM beside a percentage either way: two bare
                            // percentages on one row would name neither.
                            if (sort == ProcessSort.RAM) cpu else ram,
                            color = tokens.textMuted,
                            fontSize = 12.sp,
                            maxLines = 1,
                            textAlign = TextAlign.End,
                            modifier = Modifier.width(58.dp * grown),
                        )
                        }
                    }
                    }
                }
                shownTileSubtitle(subtitleOverride)?.let { MovableElement("subtitle") { SubText(it) } }
        }
    }
}

/**
 * One large tappable tile: a fixed action, a PC app or a PC command,
 * drawn the same way so a page of them reads as one panel. [subtitle]
 * says honestly when the PC cannot run it; a disabled tile sends
 * nothing, though one may still answer a tap with the reason in words
 * ([onDisabledClick]) rather than silence. A real
 * [logo] — the PC's extracted icon, or one the user picked on the
 * phone — takes the drawing's place untinted; without one, or when
 * it could not be read, the drawn icon is exactly what shipped.
 */
@Composable
fun LaunchTile(
    title: String,
    subtitle: String,
    icon: DeckIcon,
    logo: ImageBitmap? = null,
    iconThemed: Boolean = true,
    enabled: Boolean,
    pending: Boolean,
    highlighted: Boolean,
    modifier: Modifier,
    onDisabledClick: (() -> Unit)? = null,
    /** Running/active accent highlight, apart from the muted pink. */
    running: Boolean = false,
    /** A state line a short tile must keep, like a Focus assist mode. */
    alwaysSubtitle: Boolean = false,
    /** The PC says a screen recording is really running: red, not accent. */
    recording: Boolean = false,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val live = if (recording) DeckRed else tokens.accent
    BoxWithConstraints(modifier) {
        // A short tile keeps its icon and name and gives up the
        // subtitle first; a tall one earns the shipped drawing.
        val compact = maxHeight < 120.dp && !LocalStaticEditorPreview.current &&
            !alwaysSubtitle
        val iconSize = (maxHeight * 0.34f).coerceIn(38.dp, 150.dp)
        Column(
            Modifier
                .fillMaxSize()
                .alpha(if (enabled) 1f else 0.35f)
                .clip(RoundedCornerShape(tokens.cardRadius))
                .background(tokens.card)
                .then(
                    when {
                        // Soft tint over the charcoal, and a ring only
                        // while something is live, pending or muted.
                        highlighted -> Modifier.background(DeckPink.copy(alpha = 0.13f))
                        pending || running -> Modifier.background(live.copy(alpha = 0.15f))
                        else -> Modifier
                    },
                )
                .then(
                    if (highlighted || pending || running) {
                        Modifier.border(
                            1.5.dp,
                            (if (highlighted) DeckPink else live).copy(alpha = 0.85f),
                            RoundedCornerShape(tokens.cardRadius),
                        )
                    } else {
                        Modifier
                    },
                )
                .semantics { contentDescription = "$title. $subtitle" }
                .clickable(
                    // Arranging elements never runs the tile, not even
                    // from the card between them.
                    enabled = LocalElementEdit.current == null &&
                        (enabled || onDisabledClick != null),
                    onClick = { if (enabled) onClick() else onDisabledClick?.invoke() },
                )
                .padding(12.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.Center,
        ) {
            MovableElement("icon") {
                Box(
                    Modifier
                        .size(iconSize)
                        .clip(RoundedCornerShape(iconSize * 0.30f))
                        .background(
                            when {
                                // A real logo brings its own colours, and a
                                // transparent one sits on the card itself.
                                logo != null -> tokens.surfaceMuted
                                highlighted -> DeckPink.copy(alpha = 0.18f)
                                recording -> DeckRed.copy(alpha = 0.20f)
                                else -> tokens.accent.copy(alpha = 0.16f)
                            },
                        ),
                    contentAlignment = Alignment.Center,
                ) {
                    if (logo != null) {
                        ExternalIcon(logo, iconThemed, Modifier.fillMaxSize())
                    } else {
                        DeckIconImage(
                            icon,
                            when {
                                highlighted -> DeckPink
                                recording -> DeckRed
                                else -> tokens.accentIcon
                            },
                            Modifier.fillMaxSize(0.59f),
                        )
                    }
                }
            }
            Spacer(Modifier.height(if (compact) 5.dp else 9.dp))
            MovableElement("title") {
                Text(
                    title,
                    color = tokens.text,
                    fontSize = 15.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
            if (!compact) MovableElement("subtitle") { SubText(subtitle) }
        }
        if (running) {
            // The status dot: running at a glance, red while recording.
            Box(
                Modifier
                    .align(Alignment.TopEnd)
                    .padding(10.dp)
                    .size(8.dp)
                    .clip(CircleShape)
                    .background(live),
            )
        }
    }
}

/**
 * Generic drawings for the fixed actions. A product's real logo only
 * ever arrives as the PC's own extracted icon or an image the user
 * picked; nothing of the kind is bundled here.
 */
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
        shape = RoundedCornerShape(12.dp),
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
