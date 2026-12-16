package com.rayed.deck.ui

import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import kotlin.math.cos
import kotlin.math.sin

/**
 * The panel's icons: original, generic line drawings in one stroke style,
 * drawn on a Canvas so the app needs no icon dependency. They say what a
 * control does (a globe, code brackets, a folder) and copy no product's
 * logo.
 */
enum class DeckIcon {
    BROWSER, BROWSER_WINDOW, COMPASS, CODE, FOLDER, FILM, IMAGE, NOTE, CALCULATOR,
    ACTIVITY, GEAR, SPEAKER, SPEAKER_MUTED, LOCK, MOON, DISPLAY_OFF, MUSIC, LAYERS, CHECK,
    CAMERA, RECORD, KEYBOARD, CLIPBOARD, DESKTOP, SEARCH,
}

@Composable
fun DeckIconImage(icon: DeckIcon, color: Color, modifier: Modifier = Modifier) {
    Canvas(modifier) {
        // Everything is placed on a unit square, centred in whatever
        // size the caller gave, so one drawing serves every tile.
        val s = size.minDimension
        val origin = Offset((size.width - s) / 2f, (size.height - s) / 2f)
        fun p(x: Float, y: Float) = Offset(origin.x + x * s, origin.y + y * s)
        val stroke = Stroke(
            // About the weight of the semibold text beside it, at any size.
            width = s * 0.075f,
            cap = StrokeCap.Round,
            join = StrokeJoin.Round,
        )
        fun line(from: Offset, to: Offset) =
            drawLine(color, from, to, strokeWidth = stroke.width, cap = StrokeCap.Round)
        fun polyline(points: List<Offset>, close: Boolean = false) {
            drawPath(
                Path().apply {
                    moveTo(points[0].x, points[0].y)
                    points.drop(1).forEach { lineTo(it.x, it.y) }
                    if (close) close()
                },
                color,
                style = stroke,
            )
        }
        fun roundedBox(left: Float, top: Float, right: Float, bottom: Float, radius: Float) {
            drawRoundRect(
                color,
                topLeft = p(left, top),
                size = Size((right - left) * s, (bottom - top) * s),
                cornerRadius = CornerRadius(radius * s),
                style = stroke,
            )
        }
        fun speaker() {
            polyline(listOf(
                p(0.12f, 0.41f), p(0.27f, 0.41f), p(0.47f, 0.26f),
                p(0.47f, 0.74f), p(0.27f, 0.59f), p(0.12f, 0.59f),
            ), close = true)
        }

        when (icon) {
            DeckIcon.BROWSER -> {
                drawCircle(color, radius = 0.38f * s, center = p(0.5f, 0.5f), style = stroke)
                drawOval(
                    color,
                    topLeft = p(0.33f, 0.12f),
                    size = Size(0.34f * s, 0.76f * s),
                    style = stroke,
                )
                line(p(0.12f, 0.5f), p(0.88f, 0.5f))
                line(p(0.19f, 0.28f), p(0.81f, 0.28f))
                line(p(0.19f, 0.72f), p(0.81f, 0.72f))
            }
            DeckIcon.CODE -> {
                polyline(listOf(p(0.36f, 0.28f), p(0.15f, 0.5f), p(0.36f, 0.72f)))
                line(p(0.58f, 0.21f), p(0.42f, 0.79f))
                polyline(listOf(p(0.64f, 0.28f), p(0.85f, 0.5f), p(0.64f, 0.72f)))
            }
            DeckIcon.FOLDER -> {
                // Back edge with its tab, then the front face under it.
                polyline(listOf(
                    p(0.12f, 0.80f), p(0.12f, 0.26f), p(0.38f, 0.26f),
                    p(0.47f, 0.36f), p(0.88f, 0.36f), p(0.88f, 0.80f),
                ), close = true)
                line(p(0.12f, 0.45f), p(0.88f, 0.45f))
            }
            DeckIcon.FILM -> {
                roundedBox(0.18f, 0.12f, 0.82f, 0.88f, 0.07f)
                line(p(0.33f, 0.12f), p(0.33f, 0.88f))
                line(p(0.67f, 0.12f), p(0.67f, 0.88f))
                line(p(0.33f, 0.38f), p(0.67f, 0.38f))
                line(p(0.33f, 0.62f), p(0.67f, 0.62f))
                listOf(0.23f, 0.41f, 0.59f, 0.77f).forEach { y ->
                    drawCircle(color, radius = 0.028f * s, center = p(0.255f, y))
                    drawCircle(color, radius = 0.028f * s, center = p(0.745f, y))
                }
            }
            DeckIcon.ACTIVITY -> {
                roundedBox(0.10f, 0.15f, 0.90f, 0.71f, 0.06f)
                polyline(listOf(
                    p(0.20f, 0.46f), p(0.35f, 0.46f), p(0.44f, 0.28f),
                    p(0.56f, 0.60f), p(0.64f, 0.46f), p(0.80f, 0.46f),
                ))
                line(p(0.5f, 0.71f), p(0.5f, 0.84f))
                line(p(0.33f, 0.84f), p(0.67f, 0.84f))
            }
            DeckIcon.GEAR -> {
                // Eight flat-topped teeth around a hub, computed rather
                // than traced so every tooth is the same.
                val teeth = 8
                val outer = 0.40f
                val valley = 0.30f
                fun point(angleDegrees: Float, radius: Float): Offset {
                    val radians = Math.toRadians(angleDegrees.toDouble())
                    return p(
                        0.5f + radius * cos(radians).toFloat(),
                        0.5f + radius * sin(radians).toFloat(),
                    )
                }
                val outline = Path()
                for (tooth in 0 until teeth) {
                    val centre = tooth * (360f / teeth)
                    val points = listOf(
                        point(centre - 22.5f, valley),
                        point(centre - 11f, valley),
                        point(centre - 7.5f, outer),
                        point(centre + 7.5f, outer),
                        point(centre + 11f, valley),
                    )
                    if (tooth == 0) outline.moveTo(points[0].x, points[0].y)
                    points.forEach { outline.lineTo(it.x, it.y) }
                }
                outline.close()
                drawPath(outline, color, style = stroke)
                drawCircle(color, radius = 0.14f * s, center = p(0.5f, 0.5f), style = stroke)
            }
            DeckIcon.SPEAKER -> {
                speaker()
                listOf(0.18f, 0.30f).forEach { radius ->
                    drawArc(
                        color,
                        startAngle = -55f,
                        sweepAngle = 110f,
                        useCenter = false,
                        topLeft = p(0.47f - radius, 0.5f - radius),
                        size = Size(radius * 2f * s, radius * 2f * s),
                        style = stroke,
                    )
                }
            }
            DeckIcon.SPEAKER_MUTED -> {
                speaker()
                line(p(0.63f, 0.39f), p(0.85f, 0.61f))
                line(p(0.85f, 0.39f), p(0.63f, 0.61f))
            }
            DeckIcon.LOCK -> {
                drawPath(
                    Path().apply {
                        moveTo(p(0.32f, 0.48f).x, p(0.32f, 0.48f).y)
                        lineTo(p(0.32f, 0.34f).x, p(0.32f, 0.34f).y)
                        arcTo(
                            Rect(p(0.32f, 0.15f), Size(0.36f * s, 0.38f * s)),
                            startAngleDegrees = 180f,
                            sweepAngleDegrees = 180f,
                            forceMoveTo = false,
                        )
                        lineTo(p(0.68f, 0.48f).x, p(0.68f, 0.48f).y)
                    },
                    color,
                    style = stroke,
                )
                roundedBox(0.21f, 0.46f, 0.79f, 0.86f, 0.09f)
                drawCircle(color, radius = 0.05f * s, center = p(0.5f, 0.63f))
                line(p(0.5f, 0.66f), p(0.5f, 0.76f))
            }
            DeckIcon.BROWSER_WINDOW -> {
                // A plain browser window: frame, address bar, page lines.
                roundedBox(0.10f, 0.14f, 0.90f, 0.86f, 0.07f)
                line(p(0.10f, 0.33f), p(0.90f, 0.33f))
                listOf(0.19f, 0.29f).forEach { x ->
                    drawCircle(color, radius = 0.028f * s, center = p(x, 0.235f))
                }
                roundedBox(0.42f, 0.19f, 0.82f, 0.28f, 0.045f)
                line(p(0.22f, 0.50f), p(0.78f, 0.50f))
                line(p(0.22f, 0.66f), p(0.62f, 0.66f))
            }
            DeckIcon.COMPASS -> {
                drawCircle(color, radius = 0.38f * s, center = p(0.5f, 0.5f), style = stroke)
                polyline(listOf(
                    p(0.68f, 0.32f), p(0.59f, 0.59f), p(0.32f, 0.68f), p(0.41f, 0.41f),
                ), close = true)
                drawCircle(color, radius = 0.035f * s, center = p(0.5f, 0.5f))
            }
            DeckIcon.IMAGE -> {
                roundedBox(0.10f, 0.14f, 0.90f, 0.86f, 0.07f)
                drawCircle(color, radius = 0.075f * s, center = p(0.32f, 0.34f), style = stroke)
                polyline(listOf(
                    p(0.14f, 0.82f), p(0.38f, 0.54f), p(0.55f, 0.72f),
                    p(0.68f, 0.58f), p(0.86f, 0.82f),
                ))
            }
            DeckIcon.NOTE -> {
                // A page with its corner turned down, and written lines.
                polyline(listOf(
                    p(0.24f, 0.10f), p(0.62f, 0.10f), p(0.78f, 0.26f),
                    p(0.78f, 0.90f), p(0.24f, 0.90f),
                ), close = true)
                polyline(listOf(p(0.62f, 0.10f), p(0.62f, 0.26f), p(0.78f, 0.26f)))
                line(p(0.36f, 0.46f), p(0.67f, 0.46f))
                line(p(0.36f, 0.62f), p(0.67f, 0.62f))
                line(p(0.36f, 0.78f), p(0.55f, 0.78f))
            }
            DeckIcon.CALCULATOR -> {
                roundedBox(0.24f, 0.10f, 0.76f, 0.90f, 0.07f)
                line(p(0.24f, 0.34f), p(0.76f, 0.34f))
                line(p(0.56f, 0.22f), p(0.67f, 0.22f))
                listOf(0.37f, 0.50f, 0.63f).forEach { x ->
                    listOf(0.50f, 0.66f, 0.82f).forEach { y ->
                        drawCircle(color, radius = 0.030f * s, center = p(x, y))
                    }
                }
            }
            DeckIcon.MOON -> {
                // A crescent from two computed arcs: the round outside,
                // then the hollow coming back.
                drawPath(
                    Path().apply {
                        arcTo(
                            Rect(p(0.14f, 0.14f), Size(0.72f * s, 0.72f * s)),
                            startAngleDegrees = -50f,
                            sweepAngleDegrees = -260f,
                            forceMoveTo = true,
                        )
                        arcTo(
                            Rect(p(0.515f, 0.215f), Size(0.57f * s, 0.57f * s)),
                            startAngleDegrees = 104f,
                            sweepAngleDegrees = 152f,
                            forceMoveTo = false,
                        )
                        close()
                    },
                    color,
                    style = stroke,
                )
            }
            DeckIcon.DISPLAY_OFF -> {
                // A monitor with a slash through it: screens dark, PC on.
                roundedBox(0.10f, 0.14f, 0.90f, 0.72f, 0.06f)
                line(p(0.5f, 0.72f), p(0.5f, 0.86f))
                line(p(0.33f, 0.86f), p(0.67f, 0.86f))
                line(p(0.30f, 0.64f), p(0.70f, 0.22f))
            }
            DeckIcon.LAYERS -> {
                // Sources stacked: the one on top, and the edges of
                // the ones under it.
                polyline(listOf(
                    p(0.50f, 0.10f), p(0.90f, 0.31f), p(0.50f, 0.52f), p(0.10f, 0.31f),
                ), close = true)
                polyline(listOf(p(0.10f, 0.52f), p(0.50f, 0.73f), p(0.90f, 0.52f)))
                polyline(listOf(p(0.10f, 0.71f), p(0.50f, 0.92f), p(0.90f, 0.71f)))
            }
            DeckIcon.CHECK -> {
                polyline(listOf(p(0.16f, 0.55f), p(0.41f, 0.80f), p(0.86f, 0.22f)))
            }
            DeckIcon.CAMERA -> {
                // A plain camera: body, raised top, lens and its dot.
                roundedBox(0.10f, 0.30f, 0.90f, 0.84f, 0.08f)
                polyline(listOf(
                    p(0.34f, 0.30f), p(0.42f, 0.18f), p(0.58f, 0.18f), p(0.66f, 0.30f),
                ))
                drawCircle(color, radius = 0.17f * s, center = p(0.5f, 0.57f), style = stroke)
                drawCircle(color, radius = 0.035f * s, center = p(0.5f, 0.57f))
                drawCircle(color, radius = 0.028f * s, center = p(0.79f, 0.41f))
            }
            DeckIcon.RECORD -> {
                // The record mark itself: a filled disc in its ring.
                drawCircle(color, radius = 0.38f * s, center = p(0.5f, 0.5f), style = stroke)
                drawCircle(color, radius = 0.19f * s, center = p(0.5f, 0.5f))
            }
            DeckIcon.KEYBOARD -> {
                roundedBox(0.08f, 0.24f, 0.92f, 0.76f, 0.07f)
                listOf(0.22f, 0.37f, 0.50f, 0.63f, 0.78f).forEach { x ->
                    listOf(0.39f, 0.53f).forEach { y ->
                        drawCircle(color, radius = 0.026f * s, center = p(x, y))
                    }
                }
                line(p(0.32f, 0.67f), p(0.68f, 0.67f))
            }
            DeckIcon.CLIPBOARD -> {
                roundedBox(0.22f, 0.14f, 0.78f, 0.90f, 0.07f)
                roundedBox(0.38f, 0.08f, 0.62f, 0.22f, 0.05f)
                line(p(0.35f, 0.44f), p(0.65f, 0.44f))
                line(p(0.35f, 0.60f), p(0.65f, 0.60f))
                line(p(0.35f, 0.76f), p(0.53f, 0.76f))
            }
            DeckIcon.DESKTOP -> {
                // A monitor with a window on it, on its stand.
                roundedBox(0.10f, 0.14f, 0.90f, 0.72f, 0.06f)
                roundedBox(0.24f, 0.27f, 0.62f, 0.60f, 0.04f)
                line(p(0.24f, 0.38f), p(0.62f, 0.38f))
                line(p(0.5f, 0.72f), p(0.5f, 0.86f))
                line(p(0.33f, 0.86f), p(0.67f, 0.86f))
            }
            DeckIcon.SEARCH -> {
                drawCircle(color, radius = 0.30f * s, center = p(0.43f, 0.43f), style = stroke)
                line(p(0.65f, 0.65f), p(0.88f, 0.88f))
            }
            DeckIcon.MUSIC -> {
                drawOval(
                    color,
                    topLeft = p(0.30f, 0.65f),
                    size = Size(0.30f * s, 0.21f * s),
                )
                line(p(0.60f, 0.73f), p(0.60f, 0.18f))
                polyline(listOf(p(0.60f, 0.18f), p(0.83f, 0.27f), p(0.83f, 0.45f)))
            }
        }
    }
}
