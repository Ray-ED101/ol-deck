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
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.rayed.deck.util.FaderGesture
import com.rayed.deck.util.SliderMath
import com.rayed.deck.util.faderGesture

private val ThumbRadius = 12.dp
private val TrackHeight = 10.dp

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
 *
 * The mixer reuses the same slider a little shorter, with its own
 * [description] per app; the gesture rules above are the whole
 * point of sharing it rather than drawing a second one.
 */
@Composable
fun VolumeSlider(
    value: Float,
    enabled: Boolean,
    muted: Boolean,
    onValueChange: (Float) -> Unit,
    onValueChangeFinished: (Float) -> Unit,
    modifier: Modifier = Modifier,
    sliderHeight: Dp = 48.dp,
    thumbRadius: Dp = ThumbRadius,
    description: String = "PC volume",
) {
    val tokens = LocalDeckTokens.current
    val change by rememberUpdatedState(onValueChange)
    val finished by rememberUpdatedState(onValueChangeFinished)
    val level = value.coerceIn(SliderMath.MIN, SliderMath.MAX)

    Box(
        modifier
            .fillMaxWidth()
            .height(sliderHeight)
            .semantics {
                contentDescription = if (muted) "$description, muted" else description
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
                val thumbRadiusPx = thumbRadius.toPx()
                awaitEachGesture {
                    val down = awaitFirstDown(requireUnconsumed = false)
                    // Tap-to-set and the start of a drag are the same
                    // thing: the level under the finger, immediately.
                    var current =
                        SliderMath.valueForPosition(down.position.x, size.width.toFloat(), thumbRadiusPx)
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
                            thumbRadiusPx,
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
            val thumbRadiusPx = thumbRadius.toPx()
            val trackHeight = TrackHeight.toPx()
            val centreY = size.height / 2f
            val thumbX = SliderMath.centerForValue(level, size.width, thumbRadiusPx)
            val filled = when {
                !enabled -> tokens.textMuted.copy(alpha = 0.5f)
                // Muted is honest at a glance: the level is still where
                // the finger left it, but nothing is lit blue.
                muted -> tokens.textMuted
                else -> tokens.accent
            }
            drawRoundRect(
                tokens.text.copy(alpha = 0.13f),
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
                radius = thumbRadiusPx,
                center = Offset(thumbX, centreY + 1.5.dp.toPx()),
            )
            drawCircle(
                when {
                    !enabled -> tokens.textMuted
                    muted -> tokens.textSoft
                    else -> tokens.text
                },
                radius = thumbRadiusPx,
                center = Offset(thumbX, centreY),
            )
        }
    }
}

/**
 * One mixer channel's vertical fader: the caller's initial-pass
 * watcher in [modifier] (and the card's own) switches the pager off
 * before touch slop, and this takes the finger in the main pass and
 * consumes it whole. Unlike the horizontal slider it sets nothing on
 * the down: a tap sets on lift, a vertical drag is the fader's, and
 * a sideways brush is ignored whole (util/MixerPaging.kt), so
 * reaching across the mixer can never change a volume. The level a
 * real fader touch ends on is always offered last. The top is 100.
 */
@Composable
fun VerticalVolumeSlider(
    value: Float,
    enabled: Boolean,
    muted: Boolean,
    onValueChange: (Float) -> Unit,
    onValueChangeFinished: (Float) -> Unit,
    modifier: Modifier = Modifier,
    description: String = "PC volume",
) {
    val tokens = LocalDeckTokens.current
    val change by rememberUpdatedState(onValueChange)
    val finished by rememberUpdatedState(onValueChangeFinished)
    val level = value.coerceIn(SliderMath.MIN, SliderMath.MAX)
    val thumbRadius = 10.dp

    Box(
        modifier
            .semantics {
                contentDescription = if (muted) "$description, muted" else description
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
                val thumbRadiusPx = thumbRadius.toPx()
                val slop = viewConfiguration.touchSlop
                awaitEachGesture {
                    val down = awaitFirstDown(requireUnconsumed = false)
                    down.consume()
                    // Nothing is set on the down (v0.7.2): the touch
                    // must first turn out to be a tap or a vertical
                    // drag (util/MixerPaging.kt). A sideways brush
                    // across the channels is consumed whole and moves
                    // no volume, scrolls nothing and — the card
                    // holding the pager still — swipes no page.
                    var gesture = FaderGesture.UNDECIDED
                    var current: Float? = null
                    fun levelAt(y: Float) = SliderMath.valueForVerticalPosition(
                        y,
                        size.height.toFloat(),
                        thumbRadiusPx,
                    )
                    while (true) {
                        val event = awaitPointerEvent()
                        val finger = event.changes.firstOrNull { it.id == down.id } ?: break
                        if (!finger.pressed) {
                            finger.consume()
                            if (gesture == FaderGesture.UNDECIDED) {
                                // A tap: the level under the finger, as
                                // the sliders have always set it.
                                current = levelAt(down.position.y)
                                change(current)
                            }
                            break
                        }
                        if (gesture == FaderGesture.UNDECIDED) {
                            gesture = faderGesture(
                                finger.position.x - down.position.x,
                                finger.position.y - down.position.y,
                                slop,
                            )
                        }
                        if (gesture == FaderGesture.FADER) {
                            val moved = levelAt(finger.position.y)
                            if (moved != current) {
                                current = moved
                                change(moved)
                            }
                        }
                        finger.consume()
                    }
                    // The last level a real fader touch was on; an
                    // ignored sideways brush sends nothing at all.
                    current?.let(finished)
                }
            },
    ) {
        Canvas(Modifier.fillMaxSize()) {
            val thumbRadiusPx = thumbRadius.toPx()
            val trackWidth = TrackHeight.toPx()
            val centreX = size.width / 2f
            val thumbY = SliderMath.centerForVerticalValue(level, size.height, thumbRadiusPx)
            val filled = when {
                !enabled -> tokens.textMuted.copy(alpha = 0.5f)
                muted -> tokens.textMuted
                else -> tokens.accent
            }
            drawRoundRect(
                tokens.text.copy(alpha = 0.13f),
                topLeft = Offset(centreX - trackWidth / 2f, 0f),
                size = Size(trackWidth, size.height),
                cornerRadius = CornerRadius(trackWidth / 2f),
            )
            drawRoundRect(
                filled,
                topLeft = Offset(centreX - trackWidth / 2f, thumbY),
                size = Size(trackWidth, size.height - thumbY),
                cornerRadius = CornerRadius(trackWidth / 2f),
            )
            drawCircle(
                Color.Black.copy(alpha = 0.45f),
                radius = thumbRadiusPx,
                center = Offset(centreX, thumbY + 1.5.dp.toPx()),
            )
            drawCircle(
                when {
                    !enabled -> tokens.textMuted
                    muted -> tokens.textSoft
                    else -> tokens.text
                },
                radius = thumbRadiusPx,
                center = Offset(centreX, thumbY),
            )
        }
    }
}
