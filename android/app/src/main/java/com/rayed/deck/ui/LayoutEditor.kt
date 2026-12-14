package com.rayed.deck.ui

import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.zIndex
import com.rayed.deck.data.TileLogoStore
import com.rayed.deck.model.Actions
import com.rayed.deck.util.BUILT_IN_TILE_KINDS
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.HOME_SHORTCUT_COUNT
import com.rayed.deck.util.LAYOUT_COLUMNS
import com.rayed.deck.util.LAYOUT_ROWS
import com.rayed.deck.util.MAX_NOTE_LENGTH
import com.rayed.deck.util.MAX_TILE_LABEL_LENGTH
import com.rayed.deck.util.MoveResult
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TILE_ICON_NAMES
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.addTile
import com.rayed.deck.util.builtInCatalogueLabel
import com.rayed.deck.util.cleanTileText
import com.rayed.deck.util.configureTile
import com.rayed.deck.util.moveTile
import com.rayed.deck.util.panelPageLabel
import com.rayed.deck.util.removeTile
import com.rayed.deck.util.resizeTile
import com.rayed.deck.util.statLabel
import com.rayed.deck.util.statStyles
import com.rayed.deck.util.tileTitle
import com.rayed.deck.util.toggleTileId
import java.util.UUID
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlin.math.roundToInt

/**
 * The layout editor: the panel itself, at the size it lives at, with
 * one gesture layer over tiles that cannot fire.
 *
 * It reuses the header strip for Cancel, page chips, Undo, Add tile,
 * Reset and Done, and the dots strip for a one-line hint, because any
 * extra toolbar would shrink the grid being judged. The pager is off,
 * the report is the frozen one the panel handed in, dimming is held by
 * the panel while this is open, and every card child sits under an
 * overlay that takes the touches — no slider, seek, tile, picker or
 * confirmation can run from here.
 *
 * All collision decisions are the pure engine's (util/PanelLayout.kt):
 * a swap keeps each card's own shape, with a contiguous band the one
 * bounded reflow, resize clamps at the first neighbour, and empty
 * space is kept. This file is the thin gesture shell around it.
 * Everything is a draft with an undo stack; Done saves, Cancel and
 * Back drop it whole. A launch tile's logo is chosen here too: the
 * PC's real icon for its apps, or an image picked on the phone.
 */

private data class DragPreview(
    val id: String,
    val dx: Float,
    val dy: Float,
    val proposed: GridRect,
    val result: MoveResult,
)

@Composable
fun LayoutEditor(
    initial: PanelLayouts,
    defaults: PanelLayouts,
    context: TileContext?,
    pcApps: PcAppsState,
    commands: CommandsState,
    pcAppIcons: Map<String, ImageBitmap>,
    customLogos: Map<String, ImageBitmap>,
    logoStore: TileLogoStore,
    onCustomLogo: (String, ImageBitmap) -> Unit,
    onDismiss: () -> Unit,
    onSave: (PanelLayouts) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var draft by remember { mutableStateOf(initial) }
    var history by remember { mutableStateOf<List<PanelLayouts>>(emptyList()) }
    var page by remember { mutableStateOf(PanelPage.HOME) }
    var selectedId by remember { mutableStateOf<String?>(null) }
    var hint by remember {
        mutableStateOf("Tap a tile, drag to move or swap, drag its corner to resize.")
    }
    var addOpen by remember { mutableStateOf(false) }
    var resetOpen by remember { mutableStateOf(false) }
    var shortcutsOpen by remember { mutableStateOf(false) }
    var logoOpen by remember { mutableStateOf(false) }
    // The report stays frozen; the app and command lists and logos do
    // not, so an icon that arrives, or one just picked, shows here.
    val shownContext = context?.copy(
        pcApps = pcApps,
        commands = commands,
        pcAppIcons = pcAppIcons,
        customLogos = customLogos,
    )
    var drag by remember { mutableStateOf<DragPreview?>(null) }
    var resizePreview by remember { mutableStateOf<PageLayout?>(null) }
    var resizeBlocked by remember { mutableStateOf(false) }

    fun commit(next: PanelLayouts, message: String) {
        if (next != draft) {
            history = (history + draft).takeLast(40)
            draft = next
        }
        hint = message
    }

    fun commitPage(next: PageLayout, message: String) =
        commit(draft.withPage(page, next), message)

    BackHandler(onBack = onDismiss)
    Box(
        Modifier
            .fillMaxSize()
            .background(tokens.background)
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {},
    ) {
        Column(
            Modifier
                .fillMaxSize()
                .padding(start = 18.dp, end = 18.dp, top = 4.dp, bottom = 8.dp),
        ) {
            Row(
                Modifier.fillMaxWidth().height(36.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                EditorButton("Cancel") { onDismiss() }
                PanelPage.entries.forEach { choice ->
                    EditorButton(panelPageLabel(choice), selected = page == choice) {
                        page = choice
                        selectedId = null
                        hint = "Tap a tile, drag to move or swap, drag its corner to resize."
                    }
                }
                Spacer(Modifier.weight(1f))
                EditorButton("Undo", enabled = history.isNotEmpty()) {
                    history.lastOrNull()?.let { previous ->
                        draft = previous
                        history = history.dropLast(1)
                        selectedId = null
                        hint = "Undone."
                    }
                }
                EditorButton("Add tile") { addOpen = true }
                EditorButton("Reset") { resetOpen = true }
                EditorButton("Done", primary = true) { onSave(draft) }
            }
            Spacer(Modifier.height(4.dp))
            val layout = resizePreview ?: draft.page(page)
            GridBox(Modifier.weight(1f).fillMaxWidth()) { metrics ->
                GridDots(metrics)
                layout.tiles.forEach { tile ->
                    // Keyed by instance, like the panel: a drag, a
                    // selection or a card's own state stays with that
                    // tile when a duplicate joins or leaves the page.
                    key(tile.id) {
                        EditorTile(
                            tile = tile,
                            page = page,
                            draft = draft,
                            context = shownContext,
                            shellLogo = tile.config.logoId?.let { customLogos[it] }
                                ?: tile.config.appId?.let { pcAppIcons[it] },
                            metrics = metrics,
                            selected = selectedId == tile.id,
                            drag = drag?.takeIf { it.id == tile.id },
                            blocked = resizeBlocked && selectedId == tile.id,
                            onSelect = {
                                selectedId = tile.id
                                hint = "${tileTitle(tile)} selected. Drag to move or swap, " +
                                    "corner to resize."
                            },
                            onDragPreview = { drag = it },
                            onMove = { result ->
                                drag = null
                                when (result) {
                                    is MoveResult.Moved -> commitPage(
                                        result.layout,
                                        if (result.layout == draft.page(page)) {
                                            hint
                                        } else {
                                            "Moved. Empty space stays where you left it."
                                        },
                                    )
                                    is MoveResult.Swapped -> commitPage(
                                        result.layout,
                                        if (result.reflowed) {
                                            "Swapped at their own sizes; the cards " +
                                                "between shifted to fit."
                                        } else {
                                            "Swapped. Each card kept its own size; " +
                                                "nothing else moved."
                                        },
                                    )
                                    MoveResult.Invalid -> hint =
                                        "No room at its own size there — shrink it " +
                                            "or free some space first."
                                }
                            },
                            onResizePreview = { preview, blocked ->
                                resizePreview = preview
                                resizeBlocked = blocked
                            },
                            onResizeDone = { resized ->
                                resizePreview = null
                                resizeBlocked = false
                                commitPage(
                                    resized,
                                    if (resized == draft.page(page)) {
                                        "Resize stopped at a neighbour or a size limit."
                                    } else {
                                        "Resized. Shrink or remove a neighbour to grow further."
                                    },
                                )
                            },
                            onRemove = {
                                selectedId = null
                                commitPage(
                                    removeTile(draft.page(page), tile.id),
                                    "${tileTitle(tile)} removed. Add tile can bring it back.",
                                )
                            },
                        )
                    }
                }
                // Ghosts over the tiles, at the shapes the cards will
                // actually keep: every card a swap would move, in the
                // accent when it may and red when it may not.
                drag?.let { preview ->
                    when (val result = preview.result) {
                        is MoveResult.Moved -> Ghost(metrics, preview.proposed, tokens.accent)
                        is MoveResult.Swapped -> result.layout.tiles
                            .filter { draft.page(page).tile(it.id)?.rect != it.rect }
                            .forEach { key(it.id) { Ghost(metrics, it.rect, tokens.accent) } }
                        MoveResult.Invalid -> Ghost(metrics, preview.proposed, DeckRed)
                    }
                }
            }
            Spacer(Modifier.height(6.dp))
            Row(
                Modifier.fillMaxWidth().height(18.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.Center,
            ) {
                Text(
                    hint,
                    color = TextMuted,
                    fontSize = 11.sp,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false),
                )
                val selected = selectedId?.let { draft.page(page).tile(it) }
                if (selected?.kind?.hasCustomLogo == true) {
                    Spacer(Modifier.width(10.dp))
                    Text(
                        "Logo…",
                        color = tokens.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier
                            .clip(CircleShape)
                            .clickable { logoOpen = true }
                            .padding(horizontal = 8.dp, vertical = 2.dp),
                    )
                }
                if (selected?.kind == TileKind.SHORTCUTS) {
                    Spacer(Modifier.width(10.dp))
                    Text(
                        "Choose shortcuts",
                        color = tokens.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier
                            .clip(CircleShape)
                            .clickable { shortcutsOpen = true }
                            .padding(horizontal = 8.dp, vertical = 2.dp),
                    )
                }
            }
        }

        if (addOpen) {
            AddTileSheet(
                drives = shownContext?.state?.disks?.map { it.name }.orEmpty(),
                pcApps = pcApps,
                commands = commands,
                logoStore = logoStore,
                onCustomLogo = onCustomLogo,
                onDismiss = { addOpen = false },
                onAdd = { kind, config ->
                    val id = "tile.${UUID.randomUUID()}"
                    val next = addTile(draft.page(page), id, kind, config)
                    if (next == null) {
                        false
                    } else {
                        commitPage(next, "Added in the first free space. Drag it anywhere.")
                        selectedId = id
                        addOpen = false
                        true
                    }
                },
            )
        }

        if (shortcutsOpen) {
            // The selected card, by id: a page may hold Shortcuts more
            // than once, and the first of them is not the one tapped.
            val tile = selectedId?.let { draft.page(page).tile(it) }
                ?.takeIf { it.kind == TileKind.SHORTCUTS }
            if (tile == null) {
                shortcutsOpen = false
            } else {
                ShortcutsSheet(
                    initial = tile.config.shortcutIds,
                    onDismiss = { shortcutsOpen = false },
                    onSave = { ids ->
                        configureTile(
                            draft.page(page),
                            tile.id,
                            // The card's own config, so its renamed title
                            // and subtitle survive; button names belong to
                            // the buttons they named, so a new selection
                            // starts from the defaults again.
                            tile.config.copy(
                                shortcutIds = ids,
                                shortcutLabels = if (ids == tile.config.shortcutIds) {
                                    tile.config.shortcutLabels
                                } else {
                                    emptyList()
                                },
                            ),
                        )?.let { commitPage(it, "Shortcuts updated.") }
                        shortcutsOpen = false
                    },
                )
            }
        }

        if (logoOpen) {
            val tile = selectedId?.let { draft.page(page).tile(it) }
            if (tile == null || !tile.kind.hasCustomLogo) {
                logoOpen = false
            } else {
                LogoSheet(
                    tile = tile,
                    customLogo = tile.config.logoId?.let { customLogos[it] },
                    pcLogo = tile.config.appId?.let { pcAppIcons[it] },
                    logoStore = logoStore,
                    onCustomLogo = onCustomLogo,
                    onDismiss = { logoOpen = false },
                    onSave = { logoId ->
                        configureTile(
                            draft.page(page),
                            tile.id,
                            tile.config.copy(logoId = logoId),
                        )?.let {
                            commitPage(
                                it,
                                if (logoId == null) {
                                    "Custom logo removed."
                                } else {
                                    "Logo set. Done saves it with the layout."
                                },
                            )
                        }
                        logoOpen = false
                    },
                )
            }
        }

        if (resetOpen) {
            AlertDialog(
                onDismissRequest = { resetOpen = false },
                containerColor = tokens.dialog,
                title = {
                    Text("Reset layout?", color = Color.White, fontWeight = FontWeight.Bold)
                },
                text = {
                    Column {
                        Text(
                            "Back to the shipped panel, with your old tile choices. " +
                                "Undo can still take it back until Done.",
                            color = TextMuted,
                        )
                        Spacer(Modifier.height(8.dp))
                        TextButton(onClick = {
                            resetOpen = false
                            selectedId = null
                            commitPage(defaults.page(page), "${panelPageLabel(page)} reset.")
                        }) {
                            Text("Reset ${panelPageLabel(page)}", color = tokens.accent)
                        }
                        TextButton(onClick = {
                            resetOpen = false
                            selectedId = null
                            commit(defaults, "Every page reset.")
                        }) {
                            Text("Reset every page", color = tokens.accent)
                        }
                    }
                },
                confirmButton = {},
                dismissButton = {
                    TextButton(onClick = { resetOpen = false }) {
                        Text("Cancel", color = TextSoft)
                    }
                },
            )
        }
    }
}

@Composable
private fun GridDots(metrics: GridMetrics) {
    val density = LocalDensity.current
    Canvas(Modifier.fillMaxSize()) {
        val pitchX = with(density) { metrics.pitchX.toPx() }
        val pitchY = with(density) { metrics.pitchY.toPx() }
        for (column in 0..LAYOUT_COLUMNS step 2) {
            for (row in 0..LAYOUT_ROWS step 2) {
                drawCircle(
                    Color.White.copy(alpha = 0.13f),
                    radius = 1.6f,
                    center = Offset(column * pitchX, row * pitchY),
                )
            }
        }
    }
}

@Composable
private fun Ghost(metrics: GridMetrics, rect: GridRect, colour: Color) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .gridRect(metrics, rect)
            .zIndex(3f)
            .clip(RoundedCornerShape(tokens.cardRadius))
            .background(colour.copy(alpha = 0.16f))
            .border(2.dp, colour, RoundedCornerShape(tokens.cardRadius)),
    )
}

@Composable
private fun EditorTile(
    tile: PanelTile,
    page: PanelPage,
    draft: PanelLayouts,
    context: TileContext?,
    shellLogo: ImageBitmap?,
    metrics: GridMetrics,
    selected: Boolean,
    drag: DragPreview?,
    blocked: Boolean,
    onSelect: () -> Unit,
    onDragPreview: (DragPreview?) -> Unit,
    onMove: (MoveResult) -> Unit,
    onResizePreview: (PageLayout?, Boolean) -> Unit,
    onResizeDone: (PageLayout) -> Unit,
    onRemove: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val density = LocalDensity.current
    val layout = draft.page(page)
    Box(
        Modifier
            .gridRect(metrics, tile.rect)
            .offset {
                IntOffset(
                    drag?.dx?.roundToInt() ?: 0,
                    drag?.dy?.roundToInt() ?: 0,
                )
            }
            .zIndex(if (drag != null || selected) 2f else 1f),
    ) {
        if (context != null) {
            TileContent(
                tile,
                context,
                metrics.tileWidth(tile.rect),
                metrics.tileHeight(tile.rect),
                Modifier.fillMaxSize(),
            )
        } else {
            TileShell(tile, Modifier.fillMaxSize(), shellLogo)
        }
        // The one gesture layer. Everything under it is a picture:
        // sliders, seek bars, tiles and pickers cannot be reached.
        Box(
            Modifier
                .fillMaxSize()
                .clip(RoundedCornerShape(tokens.cardRadius))
                .then(
                    if (selected) {
                        Modifier.border(
                            2.dp,
                            if (blocked) DeckRed else tokens.accent,
                            RoundedCornerShape(tokens.cardRadius),
                        )
                    } else {
                        Modifier
                    },
                )
                .semantics {
                    contentDescription = "${tileTitle(tile)} tile" +
                        if (selected) ", selected" else ""
                }
                .clickable(
                    interactionSource = remember { MutableInteractionSource() },
                    indication = null,
                    onClick = onSelect,
                )
                .pointerInput(tile.id, page, draft, metrics.width, metrics.height) {
                    val pitchX = with(density) { metrics.pitchX.toPx() }
                    val pitchY = with(density) { metrics.pitchY.toPx() }
                    var dx = 0f
                    var dy = 0f
                    var preview: DragPreview? = null
                    detectDragGestures(
                        onDragStart = {
                            dx = 0f
                            dy = 0f
                            onSelect()
                        },
                        onDragEnd = { onMove(preview?.result ?: MoveResult.Moved(layout)) },
                        onDragCancel = { onDragPreview(null) },
                    ) { change, amount ->
                        change.consume()
                        dx += amount.x
                        dy += amount.y
                        val proposed = tile.rect.copy(
                            column = (tile.rect.column + (dx / pitchX).roundToInt())
                                .coerceIn(0, LAYOUT_COLUMNS - tile.rect.width),
                            row = (tile.rect.row + (dy / pitchY).roundToInt())
                                .coerceIn(0, LAYOUT_ROWS - tile.rect.height),
                        )
                        preview = DragPreview(
                            tile.id,
                            dx,
                            dy,
                            proposed,
                            moveTile(layout, tile.id, proposed),
                        )
                        onDragPreview(preview)
                    }
                },
        )
        if (selected) {
            Box(
                Modifier
                    .align(Alignment.TopEnd)
                    .padding(5.dp)
                    .size(30.dp)
                    .clip(CircleShape)
                    .background(DeckRed)
                    .semantics { contentDescription = "Remove ${tileTitle(tile)}" }
                    .clickable(onClick = onRemove),
                contentAlignment = Alignment.Center,
            ) {
                Text("×", color = Color.White, fontSize = 17.sp, fontWeight = FontWeight.Bold)
            }
            Box(
                Modifier
                    .align(Alignment.BottomEnd)
                    .size(42.dp)
                    .semantics { contentDescription = "Resize ${tileTitle(tile)}" }
                    .pointerInput(tile.id, page, draft, metrics.width, metrics.height) {
                        val pitchX = with(density) { metrics.pitchX.toPx() }
                        val pitchY = with(density) { metrics.pitchY.toPx() }
                        var dx = 0f
                        var dy = 0f
                        var resized = layout
                        detectDragGestures(
                            onDragStart = {
                                dx = 0f
                                dy = 0f
                                resized = layout
                            },
                            onDragEnd = { onResizeDone(resized) },
                            onDragCancel = { onResizePreview(null, false) },
                        ) { change, amount ->
                            change.consume()
                            dx += amount.x
                            dy += amount.y
                            val wantedWidth = tile.rect.width + (dx / pitchX).roundToInt()
                            val wantedHeight = tile.rect.height + (dy / pitchY).roundToInt()
                            resized = resizeTile(layout, tile.id, wantedWidth, wantedHeight)
                            val got = resized.tile(tile.id)?.rect
                            onResizePreview(
                                resized,
                                got?.width != wantedWidth || got.height != wantedHeight,
                            )
                        }
                    },
                contentAlignment = Alignment.Center,
            ) {
                Box(
                    Modifier
                        .size(28.dp)
                        .clip(CircleShape)
                        .background(tokens.accent),
                    contentAlignment = Alignment.Center,
                ) {
                    Text(
                        "↘",
                        color = tokens.onAccent,
                        fontSize = 15.sp,
                        fontWeight = FontWeight.Bold,
                    )
                }
            }
        }
    }
}

@Composable
private fun EditorButton(
    label: String,
    selected: Boolean = false,
    primary: Boolean = false,
    enabled: Boolean = true,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val filled = selected || primary
    Box(
        Modifier
            .height(32.dp)
            .clip(CircleShape)
            .background(
                when {
                    !enabled -> Color(0x0AFFFFFF)
                    filled -> tokens.accent
                    else -> Color(0x14FFFFFF)
                },
            )
            .border(1.dp, tokens.cardBorder, CircleShape)
            .clickable(enabled = enabled, onClick = onClick)
            .padding(horizontal = 13.dp),
        contentAlignment = Alignment.Center,
    ) {
        Text(
            label,
            color = when {
                !enabled -> TextMuted
                filled -> tokens.onAccent
                else -> TextSoft
            },
            fontSize = 12.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
    }
}

/** The launch tiles a phone-picked logo may dress. */
private val TileKind.hasCustomLogo: Boolean
    get() = this == TileKind.ACTION || this == TileKind.PC_APP || this == TileKind.COMMAND

/**
 * Add a tile, configured before it is placed. Every built-in card,
 * whole, on every page — a card already placed stays on offer,
 * because placing it again is exactly as welcome, and only the room
 * left on the grid can say no — then the custom kinds, likewise
 * whole: every fixed action with the user's label and icon or a logo
 * picked on the phone, a stat in a style its metric can wear, a note,
 * the programs chosen at the PC, wearing their real icons, and the
 * commands set up there. What the PC offers is the one real limit
 * here: its drives, its chosen programs and its commands, never a
 * count of what this page already holds. No shell, no path, no URL,
 * no hotkey spelled out here — custom means configured instances of
 * safe kinds, plus what the PC itself approved, by opaque id.
 * The sheet takes neither the page nor its layout, so there is
 * nothing here that could offer one page less than another.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun AddTileSheet(
    drives: List<String>,
    pcApps: PcAppsState,
    commands: CommandsState,
    logoStore: TileLogoStore,
    onCustomLogo: (String, ImageBitmap) -> Unit,
    onDismiss: () -> Unit,
    onAdd: (TileKind, TileConfig) -> Boolean,
) {
    val tokens = LocalDeckTokens.current
    var error by remember { mutableStateOf<String?>(null) }
    var actionId by remember { mutableStateOf(Actions.catalogue.first().id) }
    var actionLabel by remember { mutableStateOf("") }
    var actionIcon by remember { mutableStateOf<String?>(null) }
    var actionLogoId by remember { mutableStateOf<String?>(null) }
    var actionLogo by remember { mutableStateOf<ImageBitmap?>(null) }
    val pickActionLogo = rememberLogoPicker(
        logoStore,
        onPicked = { id, image ->
            actionLogoId = id
            actionLogo = image
            onCustomLogo(id, image)
        },
        onError = { error = "That image could not be read as a logo." },
    )
    var metric by remember { mutableStateOf(StatMetric.CPU) }
    var style by remember { mutableStateOf(StatStyle.NUMBER) }
    var drive by remember(drives) { mutableStateOf(drives.firstOrNull()) }
    var note by remember { mutableStateOf("") }

    fun add(kind: TileKind, config: TileConfig) {
        if (!onAdd(kind, config)) {
            error = "No room on this page yet. Shrink or remove a tile first."
        }
    }

    Sheet("Add tile", onDismiss) {
        error?.let {
            Text(it, color = DeckPink, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.height(10.dp))
        }
        CardLabel("Prebuilt cards")
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            BUILT_IN_TILE_KINDS.forEach { kind ->
                // The catalogue name, which tells the two Memory and
                // Network drawings apart; the card itself keeps its
                // plain title once placed. A new Shortcuts card starts
                // from the shipped four, its own from there: choosing
                // its shortcuts never touches a card already placed.
                EditorChip(builtInCatalogueLabel(kind), false) {
                    add(
                        kind,
                        if (kind == TileKind.SHORTCUTS) {
                            TileConfig(shortcutIds = Actions.defaultHomeShortcutIds)
                        } else {
                            TileConfig()
                        },
                    )
                }
            }
        }
        Spacer(Modifier.height(20.dp))

        CardLabel("Action tile")
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            Actions.catalogue.forEach { action ->
                EditorChip(action.title, actionId == action.id) { actionId = action.id }
            }
        }
        Spacer(Modifier.height(8.dp))
        DeckField(
            value = actionLabel,
            onValueChange = { actionLabel = it.take(MAX_TILE_LABEL_LENGTH) },
            placeholder = "Your label (optional)",
            keyboardType = KeyboardType.Text,
            enabled = true,
            capitalization = KeyboardCapitalization.Words,
        )
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            EditorChip("Own icon", actionIcon == null) { actionIcon = null }
            TILE_ICON_NAMES.forEach { name ->
                EditorChip(iconLabel(name), actionIcon == name) { actionIcon = name }
            }
        }
        Spacer(Modifier.height(8.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            actionLogo?.let { logo ->
                Image(
                    logo,
                    contentDescription = null,
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .size(36.dp)
                        .clip(RoundedCornerShape(10.dp)),
                )
                Spacer(Modifier.width(8.dp))
            }
            EditorChip(
                if (actionLogoId == null) "Pick a logo…" else "Replace logo…",
                actionLogoId != null,
            ) { pickActionLogo() }
            if (actionLogoId != null) {
                Spacer(Modifier.width(7.dp))
                EditorChip("No custom logo", false) {
                    actionLogoId = null
                    actionLogo = null
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        Text(
            "Your own image, copied in square, wins over the drawn icons. " +
                "It can be changed later from the selected tile.",
            color = TextMuted,
            fontSize = 11.sp,
        )
        Spacer(Modifier.height(8.dp))
        SheetButton("Add action tile") {
            add(
                TileKind.ACTION,
                TileConfig(
                    actionId = actionId,
                    label = cleanTileText(actionLabel, MAX_TILE_LABEL_LENGTH),
                    icon = actionIcon,
                    logoId = actionLogoId,
                ),
            )
        }
        Spacer(Modifier.height(20.dp))

        CardLabel("Stat tile")
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            StatMetric.entries.forEach { choice ->
                EditorChip(statLabel(choice), metric == choice) {
                    metric = choice
                    if (style !in statStyles(choice)) style = StatStyle.NUMBER
                }
            }
        }
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            statStyles(metric).forEach { choice ->
                EditorChip(
                    choice.name.lowercase().replaceFirstChar { it.uppercase() },
                    style == choice,
                ) { style = choice }
            }
            if (metric == StatMetric.DRIVE) {
                drives.forEach { name ->
                    EditorChip(name, drive == name) { drive = name }
                }
            }
        }
        if (metric == StatMetric.DRIVE && drives.isEmpty()) {
            Spacer(Modifier.height(6.dp))
            SubText("The PC is not reporting a drive to choose.")
        }
        Spacer(Modifier.height(8.dp))
        SheetButton(
            "Add stat tile",
            enabled = metric != StatMetric.DRIVE || drive != null,
        ) {
            add(
                TileKind.STAT,
                TileConfig(
                    stat = metric,
                    style = style,
                    drive = drive.takeIf { metric == StatMetric.DRIVE },
                ),
            )
        }
        Spacer(Modifier.height(20.dp))

        CardLabel("Note tile")
        Spacer(Modifier.height(8.dp))
        DeckField(
            value = note,
            onValueChange = { note = it.take(MAX_NOTE_LENGTH) },
            placeholder = "Your text",
            keyboardType = KeyboardType.Text,
            enabled = true,
            capitalization = KeyboardCapitalization.Sentences,
            multiline = true,
        )
        Spacer(Modifier.height(6.dp))
        Text(
            "Start a line with \u201c- \u201d for a bullet.",
            color = TextMuted,
            fontSize = 11.sp,
        )
        Spacer(Modifier.height(8.dp))
        SheetButton(
            "Add note tile",
            enabled = cleanTileText(note, MAX_NOTE_LENGTH, allowNewlines = true) != null,
        ) {
            add(TileKind.NOTE, TileConfig(note = note))
        }
        Spacer(Modifier.height(20.dp))

        CardLabel("PC app tile")
        Spacer(Modifier.height(8.dp))
        when (pcApps) {
            PcAppsState.Loading -> SubText("Asking the PC…")
            PcAppsState.Unsupported -> Text(
                "The PC agent is too old for PC app tiles. Update it, then " +
                    "choose programs in its window. Everything above still works.",
                color = TextMuted,
                fontSize = 12.sp,
                lineHeight = 16.sp,
            )
            PcAppsState.Unavailable -> SubText("The PC could not be asked just now.")
            is PcAppsState.Ready -> if (pcApps.apps.isEmpty()) {
                Text(
                    "No programs chosen yet. In the agent window on the PC, " +
                        "use “Add a PC app…”, then come back here.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
            } else {
                ChipFlow {
                    pcApps.apps.forEach { app ->
                        EditorChip(app.label, false) {
                            add(
                                TileKind.PC_APP,
                                TileConfig(appId = app.id, appLabel = app.label),
                            )
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        Text(
            "Apps are approved on the PC first; the phone only ever sends " +
                "an id the agent issued. A tile shows the program's real " +
                "logo when the agent has one, and the selected tile's " +
                "Logo… can override it with your own image.",
            color = TextMuted,
            fontSize = 11.sp,
        )
        Spacer(Modifier.height(20.dp))

        CardLabel("Command tile")
        Spacer(Modifier.height(8.dp))
        when (commands) {
            CommandsState.Loading -> SubText("Asking the PC…")
            CommandsState.Unsupported -> Text(
                "The PC agent is too old for command tiles. Update it, then " +
                    "set commands up in its window. Everything above still works.",
                color = TextMuted,
                fontSize = 12.sp,
                lineHeight = 16.sp,
            )
            CommandsState.Unavailable -> SubText("The PC could not be asked just now.")
            is CommandsState.Ready -> if (commands.commands.isEmpty()) {
                Text(
                    "No commands on offer yet. In the agent window on the PC, " +
                        "set up a built-in Windows shortcut or a custom " +
                        "hotkey, then come back here.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
            } else {
                ChipFlow {
                    commands.commands.forEach { command ->
                        EditorChip(command.label, false) {
                            add(
                                TileKind.COMMAND,
                                TileConfig(
                                    commandId = command.id,
                                    commandLabel = command.label,
                                    commandDetail = command.detail,
                                    icon = command.icon,
                                ),
                            )
                        }
                    }
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        Text(
            "Commands are set up on the PC first — built-in Windows " +
                "shortcuts and custom hotkeys — and a tile runs one the " +
                "moment it is tapped. The phone only ever sends an id " +
                "the agent issued, never a shell command, a path or a " +
                "hotkey spelled out here. The selected tile's Logo… " +
                "can dress it in your own image.",
            color = TextMuted,
            fontSize = 11.sp,
        )
    }
}

private fun iconLabel(name: String): String =
    name.lowercase().replace('_', ' ').replaceFirstChar { it.uppercase() }

/**
 * The system photo picker for one logo: one image the user chooses,
 * no storage permission and no library access, copied into the app's
 * private storage off the main thread (data/TileLogoStore.kt).
 * Cancelling the picker is nothing at all.
 */
@Composable
private fun rememberLogoPicker(
    logoStore: TileLogoStore,
    onPicked: (String, ImageBitmap) -> Unit,
    onError: () -> Unit,
): () -> Unit {
    val scope = rememberCoroutineScope()
    val launcher = rememberLauncherForActivityResult(
        ActivityResultContracts.PickVisualMedia(),
    ) { uri ->
        if (uri != null) {
            scope.launch {
                val stored = withContext(Dispatchers.IO) { logoStore.store(uri) }
                if (stored == null) {
                    onError()
                } else {
                    onPicked(stored.first, stored.second.asImageBitmap())
                }
            }
        }
    }
    return {
        launcher.launch(
            PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly),
        )
    }
}

/**
 * One launch tile's logo, changed on the tile itself: pick an image
 * from the phone, replace it, or take it off and go back to the PC's
 * real icon or the drawing. Stat and note tiles have no logo to
 * change; the Shortcuts card's small drawings stay drawn.
 */
@Composable
private fun LogoSheet(
    tile: PanelTile,
    customLogo: ImageBitmap?,
    pcLogo: ImageBitmap?,
    logoStore: TileLogoStore,
    onCustomLogo: (String, ImageBitmap) -> Unit,
    onDismiss: () -> Unit,
    onSave: (String?) -> Unit,
) {
    var error by remember { mutableStateOf<String?>(null) }
    val pick = rememberLogoPicker(
        logoStore,
        onPicked = { id, image ->
            onCustomLogo(id, image)
            onSave(id)
        },
        onError = { error = "That image could not be read as a logo." },
    )
    Sheet("${tileTitle(tile)} logo", onDismiss) {
        error?.let {
            Text(it, color = DeckPink, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
            Spacer(Modifier.height(10.dp))
        }
        val shown = customLogo ?: pcLogo
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (shown != null) {
                Image(
                    shown,
                    contentDescription = null,
                    contentScale = ContentScale.Fit,
                    modifier = Modifier
                        .size(64.dp)
                        .clip(RoundedCornerShape(16.dp)),
                )
                Spacer(Modifier.width(12.dp))
            }
            Text(
                when {
                    customLogo != null -> "Showing your own image."
                    tile.config.logoId != null ->
                        "Your image could not be read, so the tile is " +
                            "showing its usual icon."
                    pcLogo != null -> "Showing the program's real logo from the PC."
                    tile.kind == TileKind.PC_APP ->
                        "The PC has no logo for this program, or its agent " +
                            "is too old to send one, so the tile is drawn."
                    else -> "Showing the drawn icon."
                },
                color = TextMuted,
                fontSize = 12.sp,
                lineHeight = 16.sp,
                modifier = Modifier.weight(1f),
            )
        }
        Spacer(Modifier.height(12.dp))
        Text(
            "Pick any image on this phone. It is copied into the app, " +
                "centre-cropped square at logo size — no photo permission, " +
                "and the original is untouched.",
            color = TextMuted,
            fontSize = 11.sp,
            lineHeight = 15.sp,
        )
        Spacer(Modifier.height(12.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            SheetButton(
                if (tile.config.logoId == null) "Pick an image…" else "Replace image…",
            ) { pick() }
            if (tile.config.logoId != null) {
                Spacer(Modifier.width(8.dp))
                EditorChip("Remove custom logo", false) { onSave(null) }
            }
        }
    }
}

/** The Shortcuts card's four, chosen on the card instead of in Settings. */
@Composable
private fun ShortcutsSheet(
    initial: List<String>,
    onDismiss: () -> Unit,
    onSave: (List<String>) -> Unit,
) {
    var chosen by remember { mutableStateOf(initial) }
    Sheet("Shortcuts", onDismiss) {
        Text(
            "Choose exactly $HOME_SHORTCUT_COUNT, in the order they should sit.",
            color = TextMuted,
            fontSize = 12.sp,
        )
        Spacer(Modifier.height(10.dp))
        ChipFlow {
            Actions.catalogue.forEach { action ->
                val place = chosen.indexOf(action.id)
                EditorChip(
                    if (place >= 0) "${place + 1}. ${action.title}" else action.title,
                    place >= 0,
                ) {
                    chosen = toggleTileId(chosen, action.id, HOME_SHORTCUT_COUNT)
                }
            }
        }
        Spacer(Modifier.height(12.dp))
        SheetButton("Save shortcuts", enabled = chosen.size == HOME_SHORTCUT_COUNT) {
            onSave(chosen)
        }
    }
}

@Composable
private fun Sheet(
    title: String,
    onDismiss: () -> Unit,
    content: @Composable () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    BackHandler(onBack = onDismiss)
    Box(
        Modifier
            .fillMaxSize()
            .background(Color(0xCC000000))
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {}
            .imePadding()
            .padding(18.dp),
        contentAlignment = Alignment.Center,
    ) {
        Column(
            Modifier
                .fillMaxWidth(0.78f)
                .clip(RoundedCornerShape(20.dp))
                .background(tokens.dialog)
                .border(1.dp, tokens.cardBorder, RoundedCornerShape(20.dp))
                .padding(18.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    title,
                    color = Color.White,
                    fontSize = 17.sp,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.weight(1f),
                )
                EditorButton("Close") { onDismiss() }
            }
            Spacer(Modifier.height(12.dp))
            Column(Modifier.verticalScroll(rememberScrollState())) { content() }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ChipFlow(content: @Composable () -> Unit) {
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(7.dp),
        verticalArrangement = Arrangement.spacedBy(7.dp),
    ) { content() }
}

@Composable
private fun EditorChip(label: String, selected: Boolean, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .clip(CircleShape)
            .background(if (selected) tokens.accent else Color(0x14FFFFFF))
            .border(1.dp, tokens.cardBorder, CircleShape)
            .clickable(onClick = onClick)
            .padding(horizontal = 13.dp, vertical = 7.dp),
    ) {
        Text(
            label,
            color = if (selected) tokens.onAccent else TextSoft,
            fontSize = 12.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
    }
}

@Composable
private fun SheetButton(label: String, enabled: Boolean = true, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Button(
        onClick = onClick,
        enabled = enabled,
        shape = RoundedCornerShape(12.dp),
        colors = ButtonDefaults.buttonColors(
            containerColor = tokens.accent,
            contentColor = tokens.onAccent,
        ),
    ) { Text(label, fontWeight = FontWeight.Bold) }
}
