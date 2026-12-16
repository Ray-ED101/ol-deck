package com.rayed.deck.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.sizeIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.ColorFilter
import androidx.compose.ui.graphics.ColorMatrix
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.positionInRoot
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.util.MeasuredElement
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.accentDuotoneMatrix
import com.rayed.deck.util.clampElementOffset
import com.rayed.deck.util.measuredElementCells
import com.rayed.deck.util.resizedElementCells
import com.rayed.deck.util.visualElementScale
import com.rayed.deck.util.visualElementSizePx
import kotlin.math.roundToInt

/**
 * One tile's frame while it is drawn, and the elements inside it.
 *
 * A tile is drawn by the same composable on the panel, in the layout
 * editor and in the tile editor; what differs is this frame. It carries
 * the tile's measured size, how much its content has grown with its
 * rectangle (util/PanelLayout.kt) and where its elements were moved to.
 * [MovableElement] is the one wrapper every card puts around each of its
 * contract elements: on the panel it only offsets, so a moved slider is
 * still a slider and a moved button still a button, and in the tile
 * editor it adds the outline, the element's name and a drag layer over
 * the whole element that consumes every touch, so nothing under it can
 * fire while it is being arranged.
 */
class TileFrame(
    val width: Dp,
    val height: Dp,
    val scale: Float,
    val offsets: Map<String, ElementOffset>,
    /** The tile's own coordinates, measured once it is placed. */
    val root: TileRoot,
    /**
     * The grid's real cell pitch (ui/PanelGrid.kt), so an element's
     * absolute size in cells is the same visual size in any tile.
     * Every caller that places a tile on the grid passes its own
     * metrics; the defaults only keep a frameless drawing sane.
     */
    val cellWidth: Dp = 20.dp,
    val cellHeight: Dp = 15.dp,
)

/** A remembered holder, because coordinates arrive after composition. */
class TileRoot {
    var coordinates: LayoutCoordinates? by mutableStateOf(null)
}

val LocalTileFrame = compositionLocalOf<TileFrame?> { null }

/**
 * The tile editor's hands, present only while a tile is being arranged:
 * a drag starting (for undo), the element's new clamped offset as it
 * moves, the drag ending, and a tap that only picks an element — so
 * its current size can be read before anything is dragged, without a
 * tap ever landing in the undo history.
 */
class ElementEdit(
    /** How large the replica is drawn, so root coordinates can be unscaled. */
    val displayScale: Float = 1f,
    val onDragStart: (String) -> Unit,
    val onDrag: (ElementOffset) -> Unit,
    val onDragEnd: () -> Unit,
    val onSelect: (String) -> Unit = {},
    /**
     * An element's measured size in cells, reported as it is placed:
     * the stored absolute size exactly, or the default/legacy visual
     * size measured on this phone, for the editor's size bar.
     */
    val onMeasured: (String, MeasuredElement) -> Unit = { _, _ -> },
)

val LocalElementEdit = compositionLocalOf<ElementEdit?> { null }

/**
 * Where a tile's elements landed, present only while the phone
 * renders its own tile for the PC editor (ui/EditorRenderHost.kt).
 * Coordinates are kept whole and read after layout, when the tile
 * root and every element are placed; the live panel never sets it.
 */
class ElementBoundsRecorder {
    var root: TileRoot? = null
    val elements = LinkedHashMap<String, LayoutCoordinates>()

    /** Each element's visual outer size in pixels, absolute or legacy. */
    val visualSizes = LinkedHashMap<String, Pair<Float, Float>>()
}

val LocalElementBounds = compositionLocalOf<ElementBoundsRecorder?> { null }

/**
 * True only while an editor draws a tile over the static sample
 * report (util/EditorSample.kt). Adaptive cuts that would hide an
 * element at this size — a compact subtitle, a short GPU card's bar
 * — stand aside, so every element the phone can show is there to
 * arrange; the live panel never sets it and keeps every cut.
 */
val LocalStaticEditorPreview = compositionLocalOf { false }

/** What an element is called in the tile editor. */
fun elementLabel(id: String): String = when {
    id.startsWith("row") -> "Row ${id.drop(3)}"
    id.startsWith("channel") -> "Channel ${id.drop(7)}"
    id.startsWith("button") -> "Button ${id.drop(6)}"
    id.startsWith("display") -> "Display ${id.drop(7)}"
    else -> when (id) {
        "title" -> "Title"
        "subtitle" -> "Subtitle"
        "value" -> "Value"
        "graph" -> "Graph"
        "bar" -> "Bar"
        "barValue" -> "Bar value"
        "icon" -> "Icon"
        "body" -> "Body"
        "artwork" -> "Artwork"
        "progress" -> "Progress"
        "detail" -> "Detail"
        "extra" -> "Extra"
        "date" -> "Date"
        "ci" -> "CI"
        "temperature" -> "Temperature"
        "ping" -> "Ping"
        "down" -> "Download"
        "up" -> "Upload"
        "track" -> "Track"
        "artist" -> "Artist"
        "previous" -> "Previous"
        "play" -> "Play"
        "next" -> "Next"
        "switch" -> "Source"
        "mute" -> "Mute"
        "slider" -> "Slider"
        "output" -> "Output"
        "input" -> "Input"
        "sort" -> "Sort"
        "more" -> "More"
        "master" -> "Master"
        "paging" -> "Paging"
        "selector" -> "Display"
        else -> id
    }
}

/**
 * A row/channel slot: movable while the contract names it, a plain
 * box past the last named slot (a tall tile can show more drives or
 * processes than row1..row4/row6, and they stay visible, honestly
 * unarranged, rather than being hidden to fit the id list).
 */
@Composable
fun SlotElement(
    id: String?,
    modifier: Modifier = Modifier,
    content: @Composable () -> Unit,
) {
    if (id == null) Box(modifier) { content() } else MovableElement(id, modifier, content = content)
}

@Composable
fun MovableElement(
    id: String,
    modifier: Modifier = Modifier,
    /**
     * The stored transform as this element is drawn, where a card
     * keeps a promise the stored entry alone cannot (the CPU/GPU
     * header's figures held inside the tile, util/PanelLogic.kt).
     * The effective entry is the one placement, the graphics layer,
     * the phone-rendered bounds and the tile editor all read, so the
     * editor grabs the element where it really is; the stored entry
     * itself is never rewritten here.
     */
    offsetTransform: ((ElementOffset?) -> ElementOffset?)? = null,
    content: @Composable () -> Unit,
) {
    val frame = LocalTileFrame.current
    val edit = LocalElementEdit.current
    val bounds = LocalElementBounds.current
    val tokens = LocalDeckTokens.current
    val density = LocalDensity.current
    val storedOffset = frame?.offsets?.get(id)
    val offset = if (offsetTransform != null) {
        offsetTransform(storedOffset)
    } else {
        storedOffset
    }
    var placed by remember(id) { mutableStateOf<LayoutCoordinates?>(null) }
    val latestEdit by rememberUpdatedState(edit)
    val latestOffset by rememberUpdatedState(offset)
    val latestFrame by rememberUpdatedState(frame)
    Box(
        modifier
            // In the tile editor an element is never a zero-size
            // outline nobody can grab, whatever its content is.
            .then(
                if (edit != null) {
                    Modifier.sizeIn(minWidth = 28.dp, minHeight = 16.dp)
                } else {
                    Modifier
                },
            )
            .offset {
                if (frame == null || offset == null) {
                    IntOffset.Zero
                } else {
                    IntOffset(
                        (offset.x / 1000f * frame.width.toPx()).roundToInt(),
                        (offset.y / 1000f * frame.height.toPx()).roundToInt(),
                    )
                }
            }
            .onGloballyPositioned {
                placed = it
                if (frame != null) {
                    // The natural size is this layout size, before the
                    // graphics layer below; the visual size and the
                    // editor's cells both answer from it, one rule
                    // (util/ElementSize.kt) for the panel, the phone
                    // editors and the phone-rendered bounds.
                    val cellWidthPx = with(density) { frame.cellWidth.toPx() }
                    val cellHeightPx = with(density) { frame.cellHeight.toPx() }
                    if (bounds != null) {
                        bounds.root = frame.root
                        bounds.elements[id] = it
                        bounds.visualSizes[id] = visualElementSizePx(
                            offset,
                            it.size.width.toFloat(),
                            it.size.height.toFloat(),
                            cellWidthPx,
                            cellHeightPx,
                        )
                    }
                    if (edit != null) {
                        // The default top-left too, for X/Y: where it is
                        // measured now (unscaled from root coordinates)
                        // less the stored offset it wears, in cells from
                        // the tile's top-left. Null until the tile root
                        // is placed, never a guessed origin.
                        val rootAt = frame.root.coordinates?.positionInRoot()
                        val shown = edit.displayScale.takeIf { scale -> scale > 0f } ?: 1f
                        val at = it.positionInRoot()
                        edit.onMeasured(
                            id,
                            MeasuredElement(
                                cells = measuredElementCells(
                                    offset,
                                    it.size.width.toFloat(),
                                    it.size.height.toFloat(),
                                    cellWidthPx,
                                    cellHeightPx,
                                ),
                                defaultXCells = if (rootAt != null && cellWidthPx > 0f) {
                                    ((at.x - rootAt.x) / shown -
                                        (offset?.x ?: 0) / 1000f *
                                        with(density) { frame.width.toPx() }) / cellWidthPx
                                } else {
                                    null
                                },
                                defaultYCells = if (rootAt != null && cellHeightPx > 0f) {
                                    ((at.y - rootAt.y) / shown -
                                        (offset?.y ?: 0) / 1000f *
                                        with(density) { frame.height.toPx() }) / cellHeightPx
                                } else {
                                    null
                                },
                            ),
                        )
                    }
                }
            }
            // The real visual resize: the element itself is scaled
            // from its top-left, not just its hotspot. An absolute
            // size enforces its outer box over the measured natural
            // size this layer is given — target cells at the real
            // cell pitch, per axis — and a legacy entry keeps its
            // permille. Layout keeps the unscaled place, so
            // neighbours never shuffle, and live content whose
            // natural size changes is scaled to keep the chosen box.
            .graphicsLayer {
                val (visualScaleX, visualScaleY) = if (frame == null) {
                    1f to 1f
                } else {
                    visualElementScale(
                        offset,
                        size.width.toFloat(),
                        size.height.toFloat(),
                        frame.cellWidth.toPx(),
                        frame.cellHeight.toPx(),
                    )
                }
                scaleX = visualScaleX
                scaleY = visualScaleY
                transformOrigin = TransformOrigin(0f, 0f)
            },
    ) {
        content()
        if (edit != null && frame != null) {
            // The edit layer: the outline and name the user drags, over
            // everything, consuming the down and every move so a slider,
            // button or seek bar underneath can never fire from here.
            Box(
                Modifier
                    .matchParentSize()
                    .clip(RoundedCornerShape(8.dp))
                    .background(tokens.accent.copy(alpha = 0.08f))
                    .border(1.5.dp, tokens.accent, RoundedCornerShape(8.dp))
                    .semantics {
                        contentDescription = "${elementLabel(id)} element, drag to move"
                    }
                    // A tap is consumed here too, as in the layout
                    // editor, so arranging never runs anything; it
                    // only picks this element, for the size bar.
                    .clickable(
                        interactionSource = remember { MutableInteractionSource() },
                        indication = null,
                    ) { latestEdit?.onSelect(id) }
                    .pointerInput(id) {
                        var start = ElementOffset(id, 0, 0)
                        var dx = 0f
                        var dy = 0f
                        var defaultLeft = 0f
                        var defaultTop = 0f
                        var elementWidth = 0f
                        var elementHeight = 0f
                        var factorX = 1f
                        var factorY = 1f
                        detectDragGestures(
                            onDragStart = {
                                val tile = latestFrame
                                start = latestOffset ?: ElementOffset(id, 0, 0)
                                dx = 0f
                                dy = 0f
                                if (tile != null) {
                                    val tileWidthPx = with(density) { tile.width.toPx() }
                                    val tileHeightPx = with(density) { tile.height.toPx() }
                                    // The element's default place, from
                                    // where it is measured now less the
                                    // offset it wears, so the clamp can
                                    // keep part of it inside the card
                                    // whatever it is and wherever it began.
                                    val rootAt = tile.root.coordinates?.positionInRoot()
                                    val elementAt = placed?.positionInRoot()
                                    val shown = latestEdit?.displayScale
                                        ?.takeIf { it > 0f } ?: 1f
                                    defaultLeft = if (rootAt != null && elementAt != null) {
                                        (elementAt.x - rootAt.x) / shown -
                                            start.x / 1000f * tileWidthPx
                                    } else {
                                        0f
                                    }
                                    defaultTop = if (rootAt != null && elementAt != null) {
                                        (elementAt.y - rootAt.y) / shown -
                                            start.y / 1000f * tileHeightPx
                                    } else {
                                        0f
                                    }
                                    // The visual outer size, absolute or
                                    // legacy, so the clamp keeps part of
                                    // what is really drawn inside.
                                    val naturalWidth =
                                        placed?.size?.width?.toFloat() ?: 0f
                                    val naturalHeight =
                                        placed?.size?.height?.toFloat() ?: 0f
                                    val cellWidthPx =
                                        with(density) { tile.cellWidth.toPx() }
                                    val cellHeightPx =
                                        with(density) { tile.cellHeight.toPx() }
                                    val visual = visualElementSizePx(
                                        start, naturalWidth, naturalHeight,
                                        cellWidthPx, cellHeightPx,
                                    )
                                    elementWidth = visual.first
                                    elementHeight = visual.second
                                    val factors = visualElementScale(
                                        start, naturalWidth, naturalHeight,
                                        cellWidthPx, cellHeightPx,
                                    )
                                    factorX = factors.first
                                    factorY = factors.second
                                }
                                latestEdit?.onDragStart(id)
                            },
                            onDragEnd = { latestEdit?.onDragEnd() },
                            onDragCancel = { latestEdit?.onDragEnd() },
                        ) { change, amount ->
                            change.consume()
                            val tile = latestFrame ?: return@detectDragGestures
                            val hands = latestEdit ?: return@detectDragGestures
                            // Local amounts arrive inside the element's
                            // own scale; tile pixels are what offsets mean.
                            dx += amount.x * factorX
                            dy += amount.y * factorY
                            val tileWidthPx = with(density) { tile.width.toPx() }
                            val tileHeightPx = with(density) { tile.height.toPx() }
                            hands.onDrag(
                                clampElementOffset(
                                    id = id,
                                    xPermille = start.x +
                                        (dx / tileWidthPx * 1000f).roundToInt(),
                                    yPermille = start.y +
                                        (dy / tileHeightPx * 1000f).roundToInt(),
                                    tileWidthPx = tileWidthPx,
                                    tileHeightPx = tileHeightPx,
                                    defaultLeftPx = defaultLeft,
                                    defaultTopPx = defaultTop,
                                    elementWidthPx = elementWidth,
                                    elementHeightPx = elementHeight,
                                    minVisiblePx = with(density) { 28.dp.toPx() },
                                    scaleX = start.scaleX,
                                    scaleY = start.scaleY,
                                    widthCellsCenti = start.widthCellsCenti,
                                    heightCellsCenti = start.heightCellsCenti,
                                ),
                            )
                        }
                    },
            ) {
                Text(
                    elementLabel(id),
                    color = tokens.onAccent,
                    fontSize = 8.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    modifier = Modifier
                        .align(Alignment.TopStart)
                        .clip(RoundedCornerShape(bottomEnd = 7.dp))
                        .background(tokens.accent)
                        .padding(horizontal = 5.dp, vertical = 1.dp),
                )
                // The corner resize handle: dragging it resizes this
                // element alone, in absolute cells held to the stored
                // bounds, through the same draft/undo as a move.
                Box(
                    Modifier
                        .align(Alignment.BottomEnd)
                        // A finger-sized handle, not the drawing's size.
                        .size(32.dp)
                        .clip(CircleShape)
                        .background(tokens.accent)
                        .border(1.5.dp, tokens.onAccent, CircleShape)
                        .semantics {
                            contentDescription = "Resize ${elementLabel(id)} element"
                        }
                        // Tapping the handle picks the element too,
                        // the same click-beside-drag the layer above
                        // wears; a drag still cancels the click.
                        .clickable(
                            interactionSource = remember { MutableInteractionSource() },
                            indication = null,
                        ) { latestEdit?.onSelect(id) }
                        .pointerInput(id) {
                            var start = ElementOffset(id, 0, 0)
                            var dx = 0f
                            var dy = 0f
                            var elementWidth = 0f
                            var elementHeight = 0f
                            var factorX = 1f
                            var factorY = 1f
                            var cellWidthPx = 0f
                            var cellHeightPx = 0f
                            detectDragGestures(
                                onDragStart = {
                                    start = latestOffset ?: ElementOffset(id, 0, 0)
                                    dx = 0f
                                    dy = 0f
                                    val tile = latestFrame
                                    if (tile != null) {
                                        val naturalWidth =
                                            placed?.size?.width?.toFloat() ?: 0f
                                        val naturalHeight =
                                            placed?.size?.height?.toFloat() ?: 0f
                                        cellWidthPx =
                                            with(density) { tile.cellWidth.toPx() }
                                        cellHeightPx =
                                            with(density) { tile.cellHeight.toPx() }
                                        // From the visual size the finger
                                        // sees, default, legacy or absolute.
                                        val visual = visualElementSizePx(
                                            start, naturalWidth, naturalHeight,
                                            cellWidthPx, cellHeightPx,
                                        )
                                        elementWidth = visual.first
                                        elementHeight = visual.second
                                        val factors = visualElementScale(
                                            start, naturalWidth, naturalHeight,
                                            cellWidthPx, cellHeightPx,
                                        )
                                        factorX = factors.first
                                        factorY = factors.second
                                    }
                                    latestEdit?.onDragStart(id)
                                },
                                onDragEnd = { latestEdit?.onDragEnd() },
                                onDragCancel = { latestEdit?.onDragEnd() },
                            ) { change, amount ->
                                change.consume()
                                dx += amount.x * factorX
                                dy += amount.y * factorY
                                latestEdit?.onDrag(
                                    resizedElementCells(
                                        start, dx, dy, elementWidth, elementHeight,
                                        cellWidthPx, cellHeightPx,
                                    ),
                                )
                            }
                        },
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        "\u2198",
                        color = tokens.onAccent,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                    )
                }
            }
        }
    }
}

/**
 * An external icon — a picked logo or the PC's extracted one — wearing
 * the tile's accent duotone by default (util/Customization.kt), or its
 * original colours where the tile asked for them. Drawn icons and media
 * artwork are not external icons and never come through here.
 */
@Composable
fun ExternalIcon(
    bitmap: ImageBitmap,
    themed: Boolean,
    modifier: Modifier = Modifier,
) {
    val tokens = LocalDeckTokens.current
    val accentArgb = 0xFF000000L or
        ((tokens.accent.value shr 32).toLong() and 0xFFFFFFL)
    Image(
        bitmap,
        contentDescription = null,
        contentScale = ContentScale.Fit,
        colorFilter = if (themed) {
            ColorFilter.colorMatrix(ColorMatrix(accentDuotoneMatrix(accentArgb)))
        } else {
            null
        },
        modifier = modifier,
    )
}
