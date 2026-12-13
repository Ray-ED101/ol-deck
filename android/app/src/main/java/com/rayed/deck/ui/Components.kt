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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.util.MemoryLevel

// Approved mockup palette: absolute black, ink-tinted cards, brand blue.
val DeckBlue = Color(0xFF2997FF)
val DeckGreen = Color(0xFF30D158)
val DeckPink = Color(0xFFFF375F)
// The same system-colour family as the blue, green and pink above, so a
// warning belongs on the panel instead of shouting in a foreign accent.
val DeckAmber = Color(0xFFFF9F0A)
val DeckRed = Color(0xFFFF453A)
val CardFill = Color(0xFF121218)
val CardBorder = Color(0x1FFFFFFF)
val TextMuted = Color(0xFF8E8E99)
val TextSoft = Color(0xFFC7C7CF)

/** Memory colour for a level decided in util/PanelLogic.kt. CPU stays blue. */
fun memoryColor(level: MemoryLevel): Color = when (level) {
    MemoryLevel.NORMAL -> DeckGreen
    MemoryLevel.HIGH -> DeckAmber
    MemoryLevel.CRITICAL -> DeckRed
}

/** "<name>. deck" with the blue dot; "ol" until the user gives a first name. */
@Composable
fun Wordmark(firstName: String? = null, fontSize: TextUnit = 19.sp) {
    Text(
        buildAnnotatedString {
            withStyle(SpanStyle(color = Color.White)) { append(firstName ?: "ol") }
            withStyle(SpanStyle(color = DeckBlue)) { append(".") }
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
    Column(
        modifier
            .clip(RoundedCornerShape(18.dp))
            .background(CardFill)
            .border(1.dp, CardBorder, RoundedCornerShape(18.dp))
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

/** Line + soft fill. [maxValue] fixes the scale (100 for CPU); null auto-scales. */
@Composable
fun Sparkline(
    values: List<Double>,
    color: Color,
    modifier: Modifier = Modifier,
    maxValue: Double? = null,
) {
    Canvas(modifier) {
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
        drawPath(line, color, style = Stroke(width = 2.5f))
    }
}

/** Small tappable shortcut; unavailable PC apps stay visible but disabled. */
@Composable
fun ShortcutButton(
    title: String,
    enabled: Boolean,
    modifier: Modifier = Modifier,
    onClick: () -> Unit,
) {
    Box(
        modifier
            .alpha(if (enabled) 1f else 0.35f)
            .clip(RoundedCornerShape(12.dp))
            .background(Color(0x14FFFFFF))
            .border(1.dp, CardBorder, RoundedCornerShape(12.dp))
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
    onClick: () -> Unit,
) {
    val ink = if (primary) Color.Black else Color.White
    Box(
        Modifier
            .size(if (primary) 48.dp else 40.dp)
            .alpha(if (enabled) 1f else 0.35f)
            .clip(CircleShape)
            .background(if (primary) Color.White else Color(0x14FFFFFF))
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
                    drawRect(ink, Offset(w * 0.12f, 0f), androidx.compose.ui.geometry.Size(w * 0.28f, h))
                    drawRect(ink, Offset(w * 0.60f, 0f), androidx.compose.ui.geometry.Size(w * 0.28f, h))
                }
                MediaGlyph.NEXT -> {
                    triangle(0f, w * 0.72f)
                    drawRect(ink, Offset(w * 0.82f, 0f), androidx.compose.ui.geometry.Size(w * 0.18f, h))
                }
                MediaGlyph.PREVIOUS -> {
                    drawRect(ink, Offset(0f, 0f), androidx.compose.ui.geometry.Size(w * 0.18f, h))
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
