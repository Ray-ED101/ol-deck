package com.rayed.deck.ui

import android.graphics.Bitmap
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.rememberGraphicsLayer
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import com.rayed.deck.net.EditorRenderRequest
import com.rayed.deck.net.RenderedTileBounds
import com.rayed.deck.net.renderTileAcceptable
import com.rayed.deck.net.renderedElement
import java.io.ByteArrayOutputStream
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * The phone rendering its own tiles for the PC editor.
 *
 * Each tile of the draft page is the actual [TileContent] over the
 * static sample values, at the size the real panel grid gives it and
 * in the draft's own tokens and text size, recorded into a Compose
 * GraphicsLayer and never drawn to the phone screen. Nothing but
 * ol-deck's own tiles exists here: no other app, no device surface,
 * no permission. Callbacks in the context are no-ops, the host sits
 * behind the live panel for the few frames a render takes and carries
 * no semantics, and the draft is never applied to the panel.
 */
class EditorRenderJob(
    val request: EditorRenderRequest,
    val context: TileContext,
    val gridWidth: Dp,
    val gridHeight: Dp,
    /** The phone's density with the draft's text size, replacing the live one. */
    val density: Density,
)

@Composable
fun EditorRenderHost(
    job: EditorRenderJob,
    onRendered: (List<Pair<ByteArray, RenderedTileBounds>>?) -> Unit,
) {
    val tiles = job.request.config.layout.layoutForKey(job.request.page)?.tiles.orEmpty()
    val metrics = remember(job) { GridMetrics(job.gridWidth, job.gridHeight) }
    val recorders = remember(job) { tiles.map { ElementBoundsRecorder() } }
    val layers = tiles.map { rememberGraphicsLayer() }

    LaunchedEffect(job) {
        try {
            if (tiles.isEmpty()) {
                onRendered(emptyList())
                return@LaunchedEffect
            }
            // Layout, placement and the recorded draw all need real
            // frames; a few is still a blink beside a one-second poll.
            repeat(4) { withFrameNanos { } }
            val rendered = tiles.mapIndexed { index, tile ->
                val image = layers[index].toImageBitmap()
                val bytes = withContext(Dispatchers.Default) {
                    ByteArrayOutputStream().use { out ->
                        image.asAndroidBitmap().compress(Bitmap.CompressFormat.PNG, 100, out)
                        out.toByteArray()
                    }
                }
                if (!renderTileAcceptable(image.width, image.height, bytes.size)) {
                    return@LaunchedEffect onRendered(null)
                }
                val recorder = recorders[index]
                val rootAt = recorder.root?.coordinates?.positionInRoot()
                val elements = if (rootAt == null) {
                    emptyList()
                } else {
                    recorder.elements.mapNotNull { (id, coordinates) ->
                        if (!coordinates.isAttached) {
                            null
                        } else {
                            val at = coordinates.positionInRoot()
                            renderedElement(
                                id = id,
                                leftPx = at.x - rootAt.x,
                                topPx = at.y - rootAt.y,
                                // Visual bounds: the absolute or legacy
                                // outer box the PC sees drawn.
                                widthPx = (recorder.visualSizes[id]?.first
                                    ?: coordinates.size.width.toFloat())
                                    .let { kotlin.math.round(it).toInt() },
                                heightPx = (recorder.visualSizes[id]?.second
                                    ?: coordinates.size.height.toFloat())
                                    .let { kotlin.math.round(it).toInt() },
                                tileWidthPx = image.width,
                                tileHeightPx = image.height,
                            )
                        }
                    }
                }
                bytes to RenderedTileBounds(tile.id, image.width, image.height, elements)
            }
            onRendered(rendered)
        } catch (e: CancellationException) {
            throw e
        } catch (_: Exception) {
            // A tile that would not record or encode is no preview,
            // never a broken panel; the caller backs off by id.
            onRendered(null)
        }
    }

    CompositionLocalProvider(
        LocalDeckTokens provides deckTokens(job.request.config.settings),
        LocalDensity provides job.density,
    ) {
        Box(Modifier.clearAndSetSemantics { }) {
            tiles.forEachIndexed { index, tile ->
                val layer = layers[index]
                CompositionLocalProvider(LocalElementBounds provides recorders[index]) {
                    TileContent(
                        tile,
                        job.context,
                        metrics.tileWidth(tile.rect),
                        metrics.tileHeight(tile.rect),
                        Modifier
                            .size(metrics.tileWidth(tile.rect), metrics.tileHeight(tile.rect))
                            .drawWithContent {
                                // Recorded for the editor, deliberately
                                // not drawn here: the phone screen keeps
                                // showing the live panel alone.
                                layer.record { this@drawWithContent.drawContent() }
                            },
                        cellWidth = metrics.pitchX,
                        cellHeight = metrics.pitchY,
                    )
                }
            }
        }
    }
}
