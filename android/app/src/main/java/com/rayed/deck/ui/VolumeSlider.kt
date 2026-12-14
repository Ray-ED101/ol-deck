package com.rayed.deck.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.disabled
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.unit.dp
import com.rayed.deck.util.SliderMath

private val ThumbRadius = 12.dp
private val TrackHeight = 8.dp

/**
 * The PC volume slider, drawn for this panel instead of borrowed from
 * Material: a rounded track, the filled part in blue, and a proper
 * round white thumb. The whole card width and a 48dp tall strip are
 * touchable, tapping sets that level at once, and dragging reports
 * every level the finger passes through.
 *
 * Gestures, and why a drag cannot swipe the panel away: the caller
 * passes its non-consuming initial-pass watcher in [modifier], outside
 * this slider's own pointer input, so it sees the finger land before
 * anything here runs and disables the pager's scrolling before touch
 * slop is even in play (see Pages.kt). This slider then takes the
 * gesture in the main pass, consumes the down and every move of that
 * one finger, and follows it until it lifts or is cancelled, so the
 * pager is both switched off and offered nothing unconsumed to claim.
 * The gesture is keyed only on [enabled], and the callbacks are read
 * through [rememberUpdatedState], so the recomposition that disables
 * the pager never restarts or cancels a drag already under way.
 *
 * [onValueChangeFinished] receives the last level the finger was
 * actually on, on release and on cancellation alike, so the caller
 * can always send that final level.
 */
@Composable
fun VolumeSlider(
    value: Float,
    enabled: Boolean,
    muted: Boolean,
    onValueChange: (Float) -> Unit,
    onValueChangeFinished: (Float) -> Unit,
    modifier: Modifier = Modifier,
) {
    val tokens = LocalDeckTokens.current
    val change by rememberUpdatedState(onValueChange)
    val finished by rememberUpdatedState(onValueChangeFinished)
    val level = value.coerceIn(SliderMath.MIN, SliderMath.MAX)

    Box(
        modifier
            .fillMaxWidth()
            .height(48.dp)
            .semantics {
                contentDescription = if (muted) "PC volume, muted" else "PC volume"
                progressBarRangeInfo =
                    ProgressBarRangeInfo(level, SliderMath.MIN..SliderMath.MAX)
                if (enabled) {
                    setProgress { target ->
                        val clamped = target.coerceIn(SliderMath.MIN, SliderMath.MAX)
                        change(clamped)
                        finished(clamped)
                        true
                    }
                } else {
                    disabled()
                }
            }
            .pointerInput(enabled) {
                if (!enabled) return@pointerInput
                val thumbRadius = ThumbRadius.toPx()
                awaitEachGesture {
                    val down = awaitFirstDown(requireUnconsumed = false)
                    // Tap-to-set and the start of a drag are the same
                    // thing: the level under the finger, immediately.
                    var current =
                        SliderMath.valueForPosition(down.position.x, size.width.toFloat(), thumbRadius)
                    change(current)
                    down.consume()
                    while (true) {
                        val event = awaitPointerEvent()
                        val finger = event.changes.firstOrNull { it.id == down.id } ?: break
                        if (!finger.pressed) {
                            // Lifted or cancelled. The last level the
                            // finger was on stands; a cancelled gesture's
                            // parting position is not a level anyone chose.
                            finger.consume()
                            break
                        }
                        val moved = SliderMath.valueForPosition(
                            finger.position.x,
                            size.width.toFloat(),
                            thumbRadius,
                        )
                        if (moved != current) {
                            current = moved
                            change(current)
                        }
                        finger.consume()
                    }
                    finished(current)
                }
            },
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val thumbRadius = ThumbRadius.toPx()
            val trackHeight = TrackHeight.toPx()
            val centreY = size.height / 2f
            val thumbX = SliderMath.centerForValue(level, size.width, thumbRadius)
            val filled = when {
                !enabled -> TextMuted.copy(alpha = 0.5f)
                // Muted is honest at a glance: the level is still where
                // the finger left it, but nothing is lit blue.
                muted -> TextMuted
                else -> tokens.accent
            }
            drawRoundRect(
                Color(0x26FFFFFF),
                topLeft = Offset(0f, centreY - trackHeight / 2f),
                size = Size(size.width, trackHeight),
                cornerRadius = CornerRadius(trackHeight / 2f),
            )
            drawRoundRect(
                filled,
                topLeft = Offset(0f, centreY - trackHeight / 2f),
                size = Size(thumbX, trackHeight),
                cornerRadius = CornerRadius(trackHeight / 2f),
            )
            // A soft shadow, then the thumb itself.
            drawCircle(
                Color.Black.copy(alpha = 0.45f),
                radius = thumbRadius,
                center = Offset(thumbX, centreY + 1.5.dp.toPx()),
            )
            drawCircle(
                when {
                    !enabled -> TextMuted
                    muted -> TextSoft
                    else -> Color.White
                },
                radius = thumbRadius,
                center = Offset(thumbX, centreY),
            )
        }
    }
}
