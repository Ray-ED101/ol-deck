package com.rayed.deck.ui

import android.os.SystemClock
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.MediaState
import com.rayed.deck.util.OPTIMISTIC_SEEK_TIMEOUT_MS
import com.rayed.deck.util.PendingSeek
import com.rayed.deck.util.SliderMath
import com.rayed.deck.util.mediaIdentity
import com.rayed.deck.util.pendingSeekAfterFailure
import com.rayed.deck.util.pendingSeekPositionMs
import com.rayed.deck.util.reconciledPendingSeek
import com.rayed.deck.util.formatMediaTime
import com.rayed.deck.util.interpolatedPositionMs
import com.rayed.deck.util.mediaTimeline
import com.rayed.deck.util.seekPositionMs
import com.rayed.deck.util.timelineFraction
import kotlinx.coroutines.delay

private val SeekThumbRadius = 7.dp
private val SeekTrackHeight = 5.dp

/**
 * The now-playing progress row, inside the existing card and only when
 * the PC reported a real timeline: elapsed, the bar, total. A playing
 * track is interpolated between the once-a-second polls from the moment
 * the last one arrived ([receivedAtMs]), and every new poll wins, so
 * the bar never invents precision or drifts past a correction.
 *
 * Seeking exists only when the PC says the app accepts it. Then the bar
 * carries a thumb, a tap or drag shows the position under the finger,
 * and exactly one seek is sent when the finger lifts. The bar then
 * stays where the finger left it (advancing while playing) until the
 * PC reports that position, the track changes, the seek is refused or
 * a short grace runs out, so a stale poll cannot snap it back
 * (util/OptimisticState.kt). The gesture is
 * the volume slider's pattern whole (see VolumeSlider.kt): a
 * non-consuming initial-pass watcher reports the finger before anything
 * else, which disables the pager's scrolling for the drag, and the bar
 * then consumes that one finger until it lifts. Without seeking there
 * is no thumb and no touch handling at all — a bar that only displays
 * must not look draggable.
 *
 * [graceEpoch] moves when the user switches media source: the drag
 * and the seek grace are remembered under it, so the old session's
 * bar is forgotten in the same frame the new one can arrive, even
 * when both sessions report the same title and artist.
 */
@Composable
fun MediaProgress(
    media: MediaState,
    receivedAtMs: Long,
    graceEpoch: Int,
    onSeek: (Long, () -> Unit) -> Unit,
    onInteracting: (Boolean) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val timeline = mediaTimeline(media.positionMs, media.durationMs) ?: return
    val seekable = media.canSeek
    var nowMs by remember { mutableLongStateOf(SystemClock.uptimeMillis()) }
    var draggingMs by remember(graceEpoch) { mutableStateOf<Long?>(null) }
    // Where a finished seek sent the track, held through stale polls
    // until the PC reports it, the track changes or the grace ends.
    var pendingSeek by remember(graceEpoch) { mutableStateOf<PendingSeek?>(null) }
    var seekSequence by remember { mutableLongStateOf(0L) }
    val identity = mediaIdentity(media.title, media.artist)
    // This bar's own finger, told to the panel on the change only: a
    // duplicate Now playing card going away, or losing its seek, can
    // never hand the pager back a drag this bar is still holding.
    var interacting by remember { mutableStateOf(false) }
    val reportShared by rememberUpdatedState(onInteracting)
    val reportInteracting by rememberUpdatedState { value: Boolean ->
        if (interacting != value) {
            interacting = value
            reportShared(value)
        }
    }
    val seek by rememberUpdatedState(onSeek)
    val durationMs by rememberUpdatedState(timeline.durationMs)

    // Only a playing track moves between polls; a paused bar
    // recomposes on the poll itself, not four times a second.
    LaunchedEffect(media.isPlaying) {
        nowMs = SystemClock.uptimeMillis()
        while (media.isPlaying) {
            delay(250)
            nowMs = SystemClock.uptimeMillis()
        }
    }
    // Every new report gets its say, and a report that has caught up
    // with the seek (or a new track) ends the grace at once; a stale
    // one inside it changes nothing.
    LaunchedEffect(timeline, receivedAtMs, identity) {
        if (draggingMs == null) {
            pendingSeek = reconciledPendingSeek(
                pendingSeek,
                timeline.positionMs,
                SystemClock.uptimeMillis(),
                identity,
                media.isPlaying,
            )
        }
    }
    LaunchedEffect(pendingSeek) {
        val pending = pendingSeek ?: return@LaunchedEffect
        // The app never reported it: the PC wins again, seek or not.
        delay(OPTIMISTIC_SEEK_TIMEOUT_MS)
        if (pendingSeek?.sequence == pending.sequence) pendingSeek = null
    }
    // One seek, shown at once and reverted only if that very seek is
    // the one the PC refuses. Read through rememberUpdatedState so the
    // gesture below always sends for the track now showing.
    val sendSeek by rememberUpdatedState { chosen: Long ->
        seekSequence++
        val pending = PendingSeek(
            chosen,
            SystemClock.uptimeMillis(),
            identity,
            seekSequence,
        )
        pendingSeek = pending
        seek(chosen) {
            pendingSeek = pendingSeekAfterFailure(pendingSeek, pending.sequence)
        }
    }
    LaunchedEffect(seekable) {
        // The track moved on under a finger: no stuck drag, no stuck pager.
        if (!seekable) {
            draggingMs = null
            reportInteracting(false)
        }
    }
    DisposableEffect(Unit) {
        onDispose { reportInteracting(false) }
    }

    val positionMs = (draggingMs
        ?: pendingSeek?.let {
            pendingSeekPositionMs(it, nowMs, media.isPlaying, timeline.durationMs)
        }
        ?: interpolatedPositionMs(timeline, media.isPlaying, nowMs - receivedAtMs)
        ).coerceIn(0L, timeline.durationMs)
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        Text(
            formatMediaTime(positionMs),
            color = tokens.textSoft,
            fontSize = 10.sp,
            maxLines = 1,
        )
        Box(
            Modifier
                .weight(1f)
                .padding(horizontal = 8.dp)
                // The volume slider's watcher, outside the bar's own
                // pointer input: it only watches the initial pass and
                // consumes nothing, so the pager is switched off before
                // touch slop is even in play.
                .pointerInput(seekable) {
                    if (!seekable) return@pointerInput
                    awaitPointerEventScope {
                        while (true) {
                            val event = awaitPointerEvent(PointerEventPass.Initial)
                            reportInteracting(event.changes.any { it.pressed })
                        }
                    }
                }
                .height(28.dp)
                .semantics {
                    contentDescription = if (seekable) {
                        "Media position, seek"
                    } else {
                        "Media position"
                    }
                    progressBarRangeInfo = ProgressBarRangeInfo(
                        positionMs.toFloat(),
                        0f..timeline.durationMs.toFloat(),
                    )
                    if (seekable) {
                        setProgress { target ->
                            val chosen = target.toLong()
                                .coerceIn(0L, timeline.durationMs)
                            sendSeek(chosen)
                            true
                        }
                    }
                }
                .pointerInput(seekable) {
                    if (!seekable) return@pointerInput
                    val thumbRadius = SeekThumbRadius.toPx()
                    awaitEachGesture {
                        val down = awaitFirstDown(requireUnconsumed = false)
                        var current = seekPositionMs(
                            down.position.x,
                            size.width.toFloat(),
                            thumbRadius,
                            durationMs,
                        )
                        draggingMs = current
                        down.consume()
                        while (true) {
                            val event = awaitPointerEvent()
                            val finger =
                                event.changes.firstOrNull { it.id == down.id } ?: break
                            if (!finger.pressed) {
                                finger.consume()
                                break
                            }
                            val moved = seekPositionMs(
                                finger.position.x,
                                size.width.toFloat(),
                                thumbRadius,
                                durationMs,
                            )
                            if (moved != current) {
                                current = moved
                                draggingMs = current
                            }
                            finger.consume()
                        }
                        // One seek, on release, to the last position the
                        // finger was actually on.
                        draggingMs = null
                        sendSeek(current)
                    }
                },
        ) {
            Canvas(Modifier.fillMaxSize()) {
                val trackHeight = SeekTrackHeight.toPx()
                val centreY = size.height / 2f
                val thumbRadius = SeekThumbRadius.toPx()
                // The same travel as the touch maths, so the thumb sits
                // exactly where a finger would put it.
                val fraction = timelineFraction(positionMs, timeline.durationMs)
                val thumbX = SliderMath.centerForValue(
                    fraction.coerceIn(0f, 1f) * SliderMath.MAX,
                    size.width,
                    thumbRadius,
                )
                drawRoundRect(
                    tokens.text.copy(alpha = 0.15f),
                    topLeft = Offset(0f, centreY - trackHeight / 2f),
                    size = Size(size.width, trackHeight),
                    cornerRadius = CornerRadius(trackHeight / 2f),
                )
                drawRoundRect(
                    if (seekable) tokens.accent else tokens.textSoft,
                    topLeft = Offset(0f, centreY - trackHeight / 2f),
                    size = Size(thumbX, trackHeight),
                    cornerRadius = CornerRadius(trackHeight / 2f),
                )
                if (seekable) {
                    drawCircle(
                        Color.Black.copy(alpha = 0.45f),
                        radius = thumbRadius,
                        center = Offset(thumbX, centreY + 1.dp.toPx()),
                    )
                    drawCircle(tokens.text, radius = thumbRadius, center = Offset(thumbX, centreY))
                }
            }
        }
        Text(
            formatMediaTime(timeline.durationMs),
            color = tokens.textMuted,
            fontSize = 10.sp,
            maxLines = 1,
        )
    }
}
