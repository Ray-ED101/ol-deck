package com.rayed.deck.ui

import android.provider.Settings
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
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.width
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
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.util.DECK_CARD_PADDING_X_DP
import com.rayed.deck.util.DECK_CARD_PADDING_Y_DP
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.HARDWARE_NAME_SP
import com.rayed.deck.util.HARDWARE_TEMPERATURE_SP
import com.rayed.deck.util.HARDWARE_VALUE_SP
import com.rayed.deck.util.hardwareHeaderGeometry
import com.rayed.deck.util.hardwareHeaderOffset
import com.rayed.deck.util.PhoneBattery
import com.rayed.deck.util.UsageLevel
import com.rayed.deck.util.formatPhoneBattery
import com.rayed.deck.util.graphY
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
val TextMuted = Color(0xFF9A9AA6)
val TextSoft = Color(0xFFB9B9C4)

/**
 * The phone's own animator scale, read where a rare confirmation or
 * editor entrance would move: animations off in Android's settings
 * means no pulse and no grow here either. Daily taps, sliders and
 * swipes were never animated and stay instant.
 */
@Composable
fun reducedMotion(): Boolean {
    val context = LocalContext.current
    return Settings.Global.getFloat(
        context.contentResolver,
        Settings.Global.ANIMATOR_DURATION_SCALE,
        1f,
    ) == 0f
}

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

/**
 * A layered charcoal card: the surface step alone says where it
 * ends — no default tile border, so a data card and an action tile
 * read the same clean way, and a ring means something live or
 * selected. A tile's own chosen colours still win whole. Only the
 * non-tile pairing/name cards ask for [bordered]. Flat, on purpose — no sheen gradient and no
 * shadow; [tint] is a quiet flat colour wash (now-playing artwork)
 * and callers never pass one over a tile that chose its own
 * background.
 */
@Composable
fun DeckCard(
    modifier: Modifier = Modifier,
    tint: Color? = null,
    bordered: Boolean = false,
    content: @Composable ColumnScope.() -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Column(
        modifier
            .clip(RoundedCornerShape(tokens.cardRadius))
            .background(tokens.card)
            .then(
                if (tint != null) {
                    Modifier.background(tint.copy(alpha = 0.14f))
                } else {
                    Modifier
                },
            )
            .then(
                if (bordered) {
                    Modifier.border(
                        1.dp, tokens.cardBorder, RoundedCornerShape(tokens.cardRadius),
                    )
                } else {
                    Modifier
                },
            )
            .padding(
                horizontal = DECK_CARD_PADDING_X_DP.dp,
                vertical = DECK_CARD_PADDING_Y_DP.dp,
            ),
        content = content,
    )
}

@Composable
fun CardLabel(text: String, modifier: Modifier = Modifier) {
    Text(
        text.uppercase(),
        color = LocalDeckTokens.current.textMuted,
        fontSize = 10.sp,
        fontWeight = FontWeight.Bold,
        letterSpacing = 1.8.sp,
        maxLines = 1,
        // A renamed card can be longer than a small tile.
        overflow = TextOverflow.Ellipsis,
        modifier = modifier,
    )
}

/**
 * A CPU or GPU name: smaller and tighter than a card label, because
 * a real hardware name is long and the value beside or under it is
 * the reading. One line, ellipsised to the tile; the name itself is
 * the user's edit or Windows' own, never shortened in storage.
 */
@Composable
fun HardwareNameText(text: String, modifier: Modifier = Modifier) {
    Text(
        text.uppercase(),
        color = LocalDeckTokens.current.textMuted,
        fontSize = HARDWARE_NAME_SP.sp,
        fontWeight = FontWeight.Bold,
        letterSpacing = 0.8.sp,
        maxLines = 1,
        overflow = TextOverflow.Ellipsis,
        modifier = modifier,
    )
}

/**
 * An empty or unavailable state, designed rather than left over:
 * the same quiet line everywhere, saying what is not there in words
 * and inventing no number, bar or badge for it.
 */
@Composable
fun UnavailableText(text: String, modifier: Modifier = Modifier) {
    Text(
        text,
        color = LocalDeckTokens.current.textMuted,
        fontSize = 12.sp,
        lineHeight = 16.sp,
        fontWeight = FontWeight.SemiBold,
        modifier = modifier,
    )
}

@Composable
fun BigPercent(value: String, color: Color? = null) {
    val tokens = LocalDeckTokens.current
    Row(verticalAlignment = Alignment.Bottom) {
        Text(value, color = color ?: tokens.text, fontSize = 37.sp, fontWeight = FontWeight.Bold)
        Text(
            "%",
            color = tokens.textMuted,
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
        color = LocalDeckTokens.current.textMuted,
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
    barHeight: Dp = 9.dp,
) {
    val tokens = LocalDeckTokens.current
    // A tile given a page grows its bars with its text.
    val shownHeight = barHeight * (LocalTileFrame.current?.scale ?: 1f)
    Box(
        modifier
            .fillMaxWidth()
            .height(shownHeight)
            .clip(CircleShape)
            .background(tokens.text.copy(alpha = 0.13f)),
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
 * on this panel means CPU and GPU: only the pieces of history that were high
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
    val density = LocalDensity.current
    val stroke = with(density) { 2.dp.toPx() } * (LocalTileFrame.current?.scale ?: 1f)
    Canvas(modifier) {
        // The stroke is kept clear at the top and bottom (graphY), so
        // a line at 0 or 100 is drawn whole instead of half-clipped
        // by the canvas edge.
        val inset = stroke
        if (gridlines) {
            listOf(25.0, 50.0, 75.0).forEach { percent ->
                val y = graphY(percent, maxValue ?: 100.0, size.height, inset)
                drawLine(
                    tokens.text.copy(alpha = 0.07f),
                    Offset(0f, y),
                    Offset(size.width, y),
                    strokeWidth = 1f,
                )
            }
        }
        if (values.isEmpty()) {
            // Nothing measured yet, but the card still shows where the
            // history will live instead of a blank half.
            val y = graphY(0.0, maxValue ?: 1.0, size.height, inset)
            drawLine(
                color.copy(alpha = 0.35f),
                Offset(0f, y),
                Offset(size.width, y),
                strokeWidth = stroke,
            )
            return@Canvas
        }
        val top = (maxValue ?: values.max()).coerceAtLeast(1.0)
        if (values.size == 1) {
            // One real reading: a dot at its level, on a faint line at
            // that same level, never a flat line at the bottom that
            // reads as zero and never a history nobody measured.
            val y = graphY(values[0], top, size.height, inset)
            drawLine(
                color.copy(alpha = 0.35f),
                Offset(0f, y),
                Offset(size.width, y),
                strokeWidth = stroke,
            )
            drawCircle(color, radius = stroke * 1.6f, center = Offset(size.width / 2f, y))
            return@Canvas
        }
        val stepX = size.width / (values.size - 1)
        fun point(index: Int): Offset =
            Offset(index * stepX, graphY(values[index], top, size.height, inset))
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
        // One restrained flat fill under the data — it says where the
        // history sits against the scale, and it is not a gradient
        // or a glow doing decoration's work.
        drawPath(fill, color.copy(alpha = 0.10f))
        if (usageStress) {
            // Round caps, so pieces meeting at a crossing or a poll
            // leave no gap in the line.
            usageGraphSegments(values).forEach { segment ->
                fun at(index: Double, percent: Double) = Offset(
                    (index * stepX).toFloat(),
                    graphY(percent, top, size.height, inset),
                )
                drawLine(
                    tokens.usageColor(segment.level, color),
                    at(segment.fromIndex, segment.fromPercent),
                    at(segment.toIndex, segment.toPercent),
                    strokeWidth = stroke,
                    cap = StrokeCap.Round,
                )
            }
        } else {
            drawPath(
                line,
                color,
                style = Stroke(width = stroke, cap = StrokeCap.Round, join = StrokeJoin.Round),
            )
        }
        // The live end of the history: one plain dot, no halo.
        val end = point(values.size - 1)
        drawCircle(color, radius = stroke * 0.9f, center = end)
    }
}
/**
 * Small tappable shortcut; unavailable PC apps stay visible but
 * disabled. [pending] lights it from the moment of the tap until the
 * PC answers, on top of the tap ripple, so the panel never looks as
 * if a tap went unheard while a request is on its way. [highlighted]
 * is the muted state, the same pink the volume card and tile use;
 * [running] is an app the PC says is running, in the same accent a
 * running tile wears.
 */
@Composable
fun ShortcutButton(
    title: String,
    enabled: Boolean,
    modifier: Modifier = Modifier,
    pending: Boolean = false,
    highlighted: Boolean = false,
    running: Boolean = false,
    /** This button's own picked logo, when it has one. */
    logo: ImageBitmap? = null,
    iconThemed: Boolean = true,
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
                    pending || running -> tokens.accent.copy(alpha = 0.24f)
                    else -> tokens.surfaceMuted
                },
            )
            .then(
                if (highlighted || pending || running) {
                    Modifier.border(
                        1.5.dp,
                        if (highlighted) DeckPink.copy(alpha = 0.7f)
                        else tokens.accent.copy(alpha = 0.85f),
                        RoundedCornerShape(tokens.innerRadius),
                    )
                } else {
                    Modifier
                },
            )
            .clickable(enabled = enabled, onClick = onClick)
            .padding(vertical = 8.dp, horizontal = 4.dp),
        contentAlignment = Alignment.Center,
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (running) {
                Box(Modifier.size(7.dp).clip(CircleShape).background(tokens.accent))
                Box(Modifier.size(6.dp))
            }
            if (logo != null) {
                ExternalIcon(
                    logo,
                    iconThemed,
                    Modifier.size(24.dp * (LocalTileFrame.current?.scale ?: 1f)),
                )
                Box(Modifier.size(6.dp))
            }
            Text(
                title,
                color = tokens.text,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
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
    val grown = LocalTileFrame.current?.scale ?: 1f
    val ink = if (primary) tokens.card else tokens.text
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
                } * grown,
            )
            .semantics { contentDescription = description }
            .alpha(if (enabled) 1f else 0.35f)
            .clip(CircleShape)
            .background(
                when {
                    // Lit from the tap until the PC answers; the track
                    // itself is never invented while waiting.
                    pending && !primary -> tokens.accent.copy(alpha = 0.24f)
                    primary -> tokens.text
                    else -> tokens.text.copy(alpha = 0.08f)
                },
            )
            .then(
                if (pending) Modifier.border(1.5.dp, tokens.accent, CircleShape) else Modifier,
            )
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Canvas(Modifier.size(17.dp * grown)) {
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

/**
 * A reported temperature beside a level, and nothing at all when the PC
 * has no trustworthy source: an absent temperature is absent, never a
 * dash where a measurement was promised or a number nobody measured.
 */
@Composable
fun TemperatureText(celsius: Double?) {
    if (celsius == null) return
    Text(
        com.rayed.deck.util.Format.temperature(celsius),
        color = LocalDeckTokens.current.textSoft,
        fontSize = HARDWARE_TEMPERATURE_SP.sp,
        fontWeight = FontWeight.Bold,
        maxLines = 1,
    )
}

/**
 * The one CPU/GPU header: name left in what is left, then temperature
 * and usage in fixed right-aligned tabular slots (util/PanelLogic.kt)
 * at one font size each, the temperature slot held even when the PC
 * reports none. The name is the weighted remainder and ellipsises, so
 * a long processor or adapter name can never push a figure out; the
 * slots grow with the text in them and share the card's width at the
 * extreme. At the same tile size the two cards therefore put every
 * figure in exactly the same place, whatever the name's length or
 * the digits; CPU/GPU also share a content-scale reference
 * (util/PanelLayout.kt). Title, temperature and value stay their own
 * movable elements, sizes whole and moves honoured wherever they
 * fit, with a stored move held inside the tile at draw time
 * (hardwareHeaderOffset) so a place saved against an older default
 * cannot lose a reading behind the card's clip.
 */
@Composable
fun HardwareHeader(name: String, temperatureCelsius: Double?, value: String) {
    val tokens = LocalDeckTokens.current
    val frame = LocalTileFrame.current
    val grown = frame?.scale ?: 1f
    // The density inside a tile already carries its content scale
    // over the user's text size and accessibility scale
    // (ui/PanelGrid.kt), which is exactly what the glyphs grow with.
    val textScale = LocalDensity.current.fontScale
    val slots = hardwareHeaderGeometry(
        frame?.width?.value ?: 10_000f, grown, textScale,
    )
    // Line boxes near enough for the clamp's default places: the row
    // is the value's height at the card's top padding, the quieter
    // lines centred in it. A few dp of font metric either way only
    // moves where an out-of-tile move comes to rest, never a default
    // or a move that already fits.
    fun lineDp(sp: Float): Float = sp * textScale * 1.25f
    val rowHeight = lineDp(HARDWARE_VALUE_SP)
    fun centredTop(sp: Float): Float =
        DECK_CARD_PADDING_Y_DP + (rowHeight - lineDp(sp)) / 2f
    fun kept(
        leftDp: Float,
        topDp: Float,
        widthDp: Float,
        heightDp: Float,
    ): ((ElementOffset?) -> ElementOffset?)? = frame?.let { tile ->
        { stored: ElementOffset? ->
            hardwareHeaderOffset(
                stored,
                tile.width.value, tile.height.value,
                leftDp, topDp, widthDp, heightDp,
                tile.cellWidth.value, tile.cellHeight.value,
            )
        }
    }
    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
        MovableElement(
            "title",
            Modifier.weight(1f),
            offsetTransform = kept(
                slots.titleLeftDp, centredTop(HARDWARE_NAME_SP),
                slots.titleWidthDp, lineDp(HARDWARE_NAME_SP),
            ),
        ) { HardwareNameText(name) }
        Spacer(Modifier.width(slots.gapDp.dp))
        MovableElement(
            "temperature",
            Modifier.width(slots.temperatureWidthDp.dp),
            offsetTransform = kept(
                slots.temperatureLeftDp, centredTop(HARDWARE_TEMPERATURE_SP),
                slots.temperatureWidthDp, lineDp(HARDWARE_TEMPERATURE_SP),
            ),
        ) {
            Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.CenterEnd) {
                TemperatureText(temperatureCelsius)
            }
        }
        Spacer(Modifier.width(slots.gapDp.dp))
        MovableElement(
            "value",
            Modifier.width(slots.valueWidthDp.dp),
            offsetTransform = kept(
                slots.valueLeftDp, DECK_CARD_PADDING_Y_DP,
                slots.valueWidthDp, rowHeight,
            ),
        ) {
            Text(
                value,
                color = tokens.text,
                fontSize = HARDWARE_VALUE_SP.sp,
                fontWeight = FontWeight.Bold,
                maxLines = 1,
                textAlign = TextAlign.End,
                modifier = Modifier.fillMaxWidth(),
            )
        }
    }
}
