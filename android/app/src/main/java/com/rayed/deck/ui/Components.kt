package com.rayed.deck.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.util.PhoneBattery
import com.rayed.deck.util.UsageLevel
import com.rayed.deck.util.formatPhoneBattery
import com.rayed.deck.util.phoneBatteryDescription
import com.rayed.deck.util.usageGraphSegments

// What never changes under any accent or theme (ui/DeckTheme.kt
// carries the rest, the chosen usage stress colours included): status
// colours and the text greys. The amber and red below are the CI,
// battery, error and destructive colours, which are not usage stress
// and do not follow the stress choice.
val DeckGreen = Color(0xFF30D158)
val DeckPink = Color(0xFFFF375F)
// The same system-colour family as the blue, green and pink above, so a
// warning belongs on the panel instead of shouting in a foreign accent.
val DeckAmber = Color(0xFFFF9F0A)
val DeckRed = Color(0xFFFF453A)
val TextMuted = Color(0xFF8E8E99)
val TextSoft = Color(0xFFC7C7CF)

/**
 * Stress colour for a level decided in util/PanelLogic.kt: the chosen
 * warning colour from 75%, the chosen critical colour from 90%, and
 * the card's own [normal] colour below that (green memory, the accent
 * for CPU and storage).
 */
fun DeckTokens.usageColor(level: UsageLevel, normal: Color): Color = when (level) {
    UsageLevel.NORMAL -> normal
    UsageLevel.HIGH -> warning
    UsageLevel.CRITICAL -> critical
}

/** "<name>. deck" with the accent dot; "ol" until the user gives a first name. */
@Composable
fun Wordmark(firstName: String? = null, fontSize: TextUnit = 19.sp) {
    val tokens = LocalDeckTokens.current
    Text(
        buildAnnotatedString {
            withStyle(SpanStyle(color = Color.White)) { append(firstName ?: "ol") }
            withStyle(SpanStyle(color = tokens.accent)) { append(".") }
            withStyle(SpanStyle(color = TextMuted, fontWeight = FontWeight.SemiBold)) {
                append(" deck")
            }
        },
        fontSize = fontSize,
        fontWeight = FontWeight.ExtraBold,
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
    )
}

@Composable
fun DeckCard(
    modifier: Modifier = Modifier,
    content: @Composable ColumnScope.() -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Column(
        modifier
            .clip(RoundedCornerShape(tokens.cardRadius))
            .background(tokens.card)
            .border(1.dp, tokens.cardBorder, RoundedCornerShape(tokens.cardRadius))
            .padding(horizontal = 14.dp, vertical = 11.dp),
        content = content,
    )
}

@Composable
fun CardLabel(text: String) {
    Text(
        text.uppercase(),
        color = TextMuted,
        fontSize = 10.sp,
        fontWeight = FontWeight.Bold,
        letterSpacing = 1.4.sp,
        maxLines = 1,
        // A renamed card can be longer than a small tile.
        overflow = TextOverflow.Ellipsis,
    )
}

@Composable
fun BigPercent(value: String, color: Color = Color.White) {
    Row(verticalAlignment = Alignment.Bottom) {
        Text(value, color = color, fontSize = 34.sp, fontWeight = FontWeight.Bold)
        Text(
            "%",
            color = TextMuted,
            fontSize = 16.sp,
            fontWeight = FontWeight.Bold,
            modifier = Modifier.padding(bottom = 4.dp),
        )
    }
}

@Composable
fun SubText(text: String) {
    Text(
        text,
        color = TextMuted,
        fontSize = 11.sp,
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
    )
}

@Composable
fun MeterBar(
    fraction: Float,
    color: Color,
    modifier: Modifier = Modifier,
    barHeight: Dp = 6.dp,
) {
    Box(
        modifier
            .fillMaxWidth()
            .height(barHeight)
            .clip(CircleShape)
            .background(Color(0x1AFFFFFF)),
    ) {
        Box(
            Modifier
                .fillMaxWidth(fraction.coerceIn(0f, 1f))
                .fillMaxHeight()
                .clip(CircleShape)
                .background(color),
        )
    }
}

/**
 * Line + soft fill. [maxValue] fixes the scale (100 for CPU); null
 * auto-scales. [gridlines] draws faint quarter lines under a fixed
 * scale, so a CPU level can be read against 25/50/75 without labels.
 *
 * [usageStress] is for a percentage with an honest stress scale, which
 * on this panel means CPU: only the pieces of history that were high
 * or critical wear the chosen stress colours, split at the interpolated
 * crossings (util/PanelLogic.kt), while the soft fill stays [color] so
 * the graph reads as one graph. Network has no such scale and never
 * asks for it.
 */
@Composable
fun Sparkline(
    values: List<Double>,
    color: Color,
    modifier: Modifier = Modifier,
    maxValue: Double? = null,
    gridlines: Boolean = false,
    usageStress: Boolean = false,
) {
    val tokens = LocalDeckTokens.current
    Canvas(modifier) {
        if (gridlines) {
            listOf(0.25f, 0.5f, 0.75f).forEach { fraction ->
                val y = size.height * (1f - fraction)
                drawLine(
                    Color.White.copy(alpha = 0.08f),
                    Offset(0f, y),
                    Offset(size.width, y),
                    strokeWidth = 1f,
                )
            }
        }
        if (values.size < 2) {
            // Nothing to plot yet, but the card still shows where the
            // history will live instead of a blank half.
            drawLine(
                color.copy(alpha = 0.35f),
                Offset(0f, size.height - 1f),
                Offset(size.width, size.height - 1f),
                strokeWidth = 2.5f,
            )
            return@Canvas
        }
        val top = (maxValue ?: values.max()).coerceAtLeast(1.0)
        val stepX = size.width / (values.size - 1)
        fun point(index: Int): Offset {
            val y = size.height - (values[index] / top).coerceIn(0.0, 1.0).toFloat() * size.height
            return Offset(index * stepX, y)
        }
        val line = Path().apply {
            moveTo(point(0).x, point(0).y)
            for (i in 1 until values.size) lineTo(point(i).x, point(i).y)
        }
        val fill = Path().apply {
            addPath(line)
            lineTo(size.width, size.height)
            lineTo(0f, size.height)
            close()
        }
        drawPath(fill, color.copy(alpha = 0.13f))
        if (usageStress) {
            // Round caps, so pieces meeting at a crossing or a poll
            // leave no gap in the line.
            usageGraphSegments(values).forEach { segment ->
                fun at(index: Double, percent: Double) = Offset(
                    (index * stepX).toFloat(),
                    size.height - (percent / top).coerceIn(0.0, 1.0).toFloat() * size.height,
                )
                drawLine(
                    tokens.usageColor(segment.level, color),
                    at(segment.fromIndex, segment.fromPercent),
                    at(segment.toIndex, segment.toPercent),
                    strokeWidth = 2.5f,
                    cap = StrokeCap.Round,
                )
            }
        } else {
            drawPath(line, color, style = Stroke(width = 2.5f))
        }
    }
}

/**
 * Small tappable shortcut; unavailable PC apps stay visible but
 * disabled. [pending] lights it from the moment of the tap until the
 * PC answers, on top of the tap ripple, so the panel never looks as
 * if a tap went unheard while a request is on its way. [highlighted]
 * is the muted state, the same pink the volume card and tile use.
 */
@Composable
fun ShortcutButton(
    title: String,
    enabled: Boolean,
    modifier: Modifier = Modifier,
    pending: Boolean = false,
    highlighted: Boolean = false,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Box(
        modifier
            .alpha(if (enabled) 1f else 0.35f)
            .clip(RoundedCornerShape(tokens.innerRadius))
            .background(
                when {
                    highlighted -> DeckPink.copy(alpha = 0.18f)
                    pending -> tokens.accent.copy(alpha = 0.24f)
                    else -> Color(0x14FFFFFF)
                },
            )
            .border(
                1.dp,
                when {
                    highlighted -> DeckPink.copy(alpha = 0.65f)
                    pending -> tokens.accent
                    else -> tokens.cardBorder
                },
                RoundedCornerShape(tokens.innerRadius),
            )
            .clickable(enabled = enabled, onClick = onClick)
            .padding(vertical = 8.dp, horizontal = 4.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            title,
            color = Color(0xFFE8E8EE),
            fontSize = 12.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

enum class MediaGlyph { PREVIOUS, PLAY, PAUSE, NEXT }

@Composable
fun MediaButton(
    glyph: MediaGlyph,
    primary: Boolean,
    enabled: Boolean,
    description: String,
    compact: Boolean = false,
    pending: Boolean = false,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val ink = if (primary) Color.Black else Color.White
    Box(
        Modifier
            // A little smaller only when a timeline shares the card, so
            // the card itself and the grid around it never change size.
            .size(
                when {
                    primary && compact -> 42.dp
                    primary -> 48.dp
                    compact -> 36.dp
                    else -> 40.dp
                },
            )
            .semantics { contentDescription = description }
            .alpha(if (enabled) 1f else 0.35f)
            .clip(CircleShape)
            .background(
                when {
                    // Lit from the tap until the PC answers; the track
                    // itself is never invented while waiting.
                    pending && !primary -> tokens.accent.copy(alpha = 0.24f)
                    primary -> Color.White
                    else -> Color(0x14FFFFFF)
                },
            )
            .then(
                if (pending) Modifier.border(1.5.dp, tokens.accent, CircleShape) else Modifier,
            )
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.size(17.dp)) {
            val w = size.width
            val h = size.height
            fun triangle(left: Float, right: Float) {
                drawPath(
                    Path().apply {
                        moveTo(left, 0f)
                        lineTo(right, h / 2f)
                        lineTo(left, h)
                        close()
                    },
                    ink,
                )
            }
            when (glyph) {
                MediaGlyph.PLAY -> triangle(w * 0.15f, w)
                MediaGlyph.PAUSE -> {
                    drawRect(ink, Offset(w * 0.12f, 0f), Size(w * 0.28f, h))
                    drawRect(ink, Offset(w * 0.60f, 0f), Size(w * 0.28f, h))
                }
                MediaGlyph.NEXT -> {
                    triangle(0f, w * 0.72f)
                    drawRect(ink, Offset(w * 0.82f, 0f), Size(w * 0.18f, h))
                }
                MediaGlyph.PREVIOUS -> {
                    drawRect(ink, Offset(0f, 0f), Size(w * 0.18f, h))
                    drawPath(
                        Path().apply {
                            moveTo(w, 0f)
                            lineTo(w * 0.28f, h / 2f)
                            lineTo(w, h)
                            close()
                        },
                        ink,
                    )
                }
            }
        }
    }
}

/**
 * This phone's battery for the compact header: a drawn battery filled to
 * the real level, a bolt while charging, and the percentage. Shown only
 * when Android reported a battery at all.
 */
@Composable
fun PhoneBatteryIndicator(battery: PhoneBattery) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        modifier = Modifier.semantics {
            contentDescription = phoneBatteryDescription(battery)
        },
    ) {
        if (battery.charging) {
            Canvas(Modifier.size(width = 8.dp, height = 13.dp)) {
                val w = size.width
                val h = size.height
                drawPath(
                    Path().apply {
                        moveTo(w * 0.62f, 0f)
                        lineTo(w * 0.08f, h * 0.58f)
                        lineTo(w * 0.42f, h * 0.58f)
                        lineTo(w * 0.30f, h)
                        lineTo(w * 0.95f, h * 0.38f)
                        lineTo(w * 0.58f, h * 0.38f)
                        close()
                    },
                    DeckGreen,
                )
            }
            Box(Modifier.size(3.dp))
        }
        Canvas(Modifier.size(width = 26.dp, height = 13.dp)) {
            val bodyWidth = size.width * 0.88f
            val radius = size.height * 0.28f
            drawRoundRect(
                TextMuted,
                topLeft = Offset(0.5f, 0.5f),
                size = Size(bodyWidth - 1f, size.height - 1f),
                cornerRadius = CornerRadius(radius),
                style = Stroke(width = 1.2f),
            )
            drawRoundRect(
                TextMuted,
                topLeft = Offset(bodyWidth + 1f, size.height * 0.30f),
                size = Size(
                    size.width - bodyWidth - 1f,
                    size.height * 0.40f,
                ),
                cornerRadius = CornerRadius(2f),
            )
            val inset = 2.5f
            val fillWidth = (bodyWidth - inset * 2f) * (battery.percent / 100f)
            if (fillWidth > 0f) {
                drawRoundRect(
                    when {
                        battery.charging -> DeckGreen
                        battery.percent <= 20 -> DeckRed
                        else -> TextSoft
                    },
                    topLeft = Offset(inset, inset),
                    size = Size(
                        fillWidth,
                        size.height - inset * 2f,
                    ),
                    cornerRadius = CornerRadius(radius * 0.6f),
                )
            }
        }
        Box(Modifier.size(5.dp))
        Text(
            formatPhoneBattery(battery),
            color = TextMuted,
            fontSize = 11.sp,
            fontWeight = FontWeight.SemiBold,
            maxLines = 1,
        )
    }
}
