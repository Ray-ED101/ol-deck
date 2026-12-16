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
import androidx.compose.foundation.horizontalScroll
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
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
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
import com.rayed.deck.model.WindowsControls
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
import com.rayed.deck.util.MAX_PAGES
import com.rayed.deck.util.MAX_PAGE_NAME_LENGTH
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TILE_ICON_NAMES
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.TileSizeResult
import com.rayed.deck.util.applyTilePosition
import com.rayed.deck.util.applyTileSize
import com.rayed.deck.util.addTile
import com.rayed.deck.util.renamePage
import com.rayed.deck.util.moveExtraPage
import com.rayed.deck.util.deletePage
import com.rayed.deck.util.addExtraPage
import com.rayed.deck.util.builtInCatalogueLabel
import com.rayed.deck.util.cleanTileText
import com.rayed.deck.util.configureTile
import com.rayed.deck.util.moveTile
import com.rayed.deck.util.removeTile
import com.rayed.deck.util.resizeTile
import com.rayed.deck.util.statLabel
import com.rayed.deck.util.statStyles
import com.rayed.deck.util.tileLimits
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
 * a swap keeps each card's own shape — one big card with a cluster
 * of small ones included — with a contiguous band the one bounded
 * reflow, the corner resize clamps at the first neighbour, a typed
 * size applies exactly or is refused with the reason, and empty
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
    var page by remember {
        mutableStateOf(if ("home" in initial.pageKeys()) "home" else initial.pageKeys().first())
    }
    var selectedId by remember { mutableStateOf<String?>(null) }
    var hint by remember {
        mutableStateOf("Sample data. Tap a tile, drag to move or swap, drag its corner to resize.")
    }
    var addOpen by remember { mutableStateOf(false) }
    var resetOpen by remember { mutableStateOf(false) }
    var shortcutsOpen by remember { mutableStateOf(false) }
    var logoOpen by remember { mutableStateOf(false) }
    var tileEditorOpen by remember { mutableStateOf(false) }
    var tileSizeOpen by remember { mutableStateOf(false) }
    var tilePositionOpen by remember { mutableStateOf(false) }
    var pagesOpen by remember { mutableStateOf(false) }
    // The grid's measured metrics, so the tile editor can draw the
    // selected tile at the size this grid really gave it.
    var gridMetrics by remember { mutableStateOf<GridMetrics?>(null) }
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
        commit(draft.withLayoutKey(page, next), message)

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
                Modifier.fillMaxWidth().height(40.dp),
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                EditorButton("Cancel") { onDismiss() }
                Row(
                    Modifier.weight(1f).horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    draft.pageKeys().forEach { choice ->
                        EditorButton(draft.pageName(choice), selected = page == choice) {
                            page = choice
                            selectedId = null
                            hint = "Sample data. Tap a tile, drag to move or swap, " +
                                "drag its corner to resize."
                        }
                    }
                }
                EditorButton("Pages…") { pagesOpen = true }
                EditorButton("Undo", enabled = history.isNotEmpty()) {
                    history.lastOrNull()?.let { previous ->
                        draft = previous
                        if (page !in previous.pageKeys()) page = previous.pageKeys().first()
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
            val layout = resizePreview ?: draft.layoutOrFirst(page)
            GridBox(Modifier.weight(1f).fillMaxWidth()) { metrics ->
                SideEffect { gridMetrics = metrics }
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
                                ?: tile.config.appId?.let { pcAppIcons[it] }
                                ?: tile.config.taskbarId?.let { shownContext?.taskbarIcons?.get(it) },
                            metrics = metrics,
                            selected = selectedId == tile.id,
                            // Stage focus: the rest of the page steps
                            // back while one tile is being worked on.
                            dimmed = selectedId != null && selectedId != tile.id,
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
                                        if (result.layout == draft.layoutOrFirst(page)) {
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
                                        } else if (result.clusterIds.size >= 2) {
                                            "Swapped one tile with " +
                                                "${result.clusterIds.size} small tiles; " +
                                                "each kept its own size."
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
                                    if (resized == draft.layoutOrFirst(page)) {
                                        "Resize stopped at a neighbour or a size limit."
                                    } else {
                                        "Resized. Shrink or remove a neighbour to grow further."
                                    },
                                )
                            },
                            onRemove = {
                                selectedId = null
                                commitPage(
                                    removeTile(draft.layoutOrFirst(page), tile.id),
                                    "${tileTitle(tile)} removed. Add tile can bring it back.",
                                )
                            },
                        )
                    }
                }
                // Ghosts over the tiles, at the shapes the cards will
                // actually keep: every card a swap would move — the
                // whole cluster of small tiles included — in the
                // accent when it may and red when it may not.
                drag?.let { preview ->
                    when (val result = preview.result) {
                        is MoveResult.Moved -> Ghost(metrics, preview.proposed, tokens.accent)
                        is MoveResult.Swapped -> result.layout.tiles
                            .filter { draft.layoutOrFirst(page).tile(it.id)?.rect != it.rect }
                            .forEach { key(it.id) { Ghost(metrics, it.rect, tokens.accent) } }
                        MoveResult.Invalid -> Ghost(metrics, preview.proposed, DeckRed)
                    }
                }
            }
            Spacer(Modifier.height(6.dp))
            Row(
                Modifier.fillMaxWidth().height(36.dp),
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
                // From the layout on screen, so a resize preview counts;
                // a drag's own result below says where it would land.
                val selected = selectedId?.let { layout.tile(it) }
                if (selected != null) {
                    Spacer(Modifier.width(10.dp))
                    // Exact top-left on the 48 by 24 grid, live: while
                    // dragging, the rectangle the engine would really
                    // land it in (a swap's own landing included), or
                    // the snapped proposal in red when it would refuse.
                    val preview = drag?.takeIf { it.id == selected.id }
                    val liveRect = when (val result = preview?.result) {
                        is MoveResult.Moved -> result.layout.tile(selected.id)?.rect
                        is MoveResult.Swapped -> result.layout.tile(selected.id)?.rect
                        MoveResult.Invalid -> preview?.proposed
                        null -> null
                    } ?: selected.rect
                    Text(
                        "X ${liveRect.column} · Y ${liveRect.row}…",
                        color = if (preview?.result == MoveResult.Invalid) {
                            DeckRed
                        } else {
                            tokens.accent
                        },
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { tilePositionOpen = true }
                            .padding(horizontal = 10.dp, vertical = 9.dp),
                    )
                    Spacer(Modifier.width(10.dp))
                    // The current size in the label itself, so it is
                    // read at a glance and is already the new one
                    // after a corner drag or another selection.
                    Text(
                        "Size ${selected.rect.width}×${selected.rect.height}…",
                        color = tokens.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { tileSizeOpen = true }
                            .padding(horizontal = 10.dp, vertical = 9.dp),
                    )
                    Spacer(Modifier.width(10.dp))
                    Text(
                        "Edit tile…",
                        color = tokens.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { tileEditorOpen = true }
                            .padding(horizontal = 10.dp, vertical = 9.dp),
                    )
                }
                if (selected?.kind?.hasCustomLogo == true) {
                    Spacer(Modifier.width(10.dp))
                    Text(
                        "Logo…",
                        color = tokens.accent,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.Bold,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { logoOpen = true }
                            .padding(horizontal = 10.dp, vertical = 9.dp),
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
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { shortcutsOpen = true }
                            .padding(horizontal = 10.dp, vertical = 9.dp),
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
                    val next = addTile(draft.layoutOrFirst(page), id, kind, config)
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
            val tile = selectedId?.let { draft.layoutOrFirst(page).tile(it) }
                ?.takeIf { it.kind == TileKind.SHORTCUTS }
            if (tile == null) {
                shortcutsOpen = false
            } else {
                ShortcutsSheet(
                    initial = tile.config.shortcutIds,
                    onDismiss = { shortcutsOpen = false },
                    onSave = { ids ->
                        configureTile(
                            draft.layoutOrFirst(page),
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
                                shortcutLogoIds = if (ids == tile.config.shortcutIds) {
                                    tile.config.shortcutLogoIds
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
            val tile = selectedId?.let { draft.layoutOrFirst(page).tile(it) }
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
                            draft.layoutOrFirst(page),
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

        if (tileSizeOpen) {
            val tile = selectedId?.let { draft.layoutOrFirst(page).tile(it) }
            if (tile == null) {
                tileSizeOpen = false
            } else {
                TileSizeSheet(
                    tile = tile,
                    onDismiss = { tileSizeOpen = false },
                    onApply = { width, height ->
                        when (
                            val result = applyTileSize(
                                draft.layoutOrFirst(page),
                                tile.id,
                                width,
                                height,
                            )
                        ) {
                            is TileSizeResult.Applied -> {
                                val rect = result.layout.tile(tile.id)?.rect ?: tile.rect
                                commitPage(
                                    result.layout,
                                    "Resized to ${rect.width} × ${rect.height} cells.",
                                )
                                tileSizeOpen = false
                                null
                            }
                            // The sheet stays open over the unchanged
                            // layout, with the engine's reason in it.
                            is TileSizeResult.Refused -> result.message
                        }
                    },
                )
            }
        }

        if (tilePositionOpen) {
            val tile = selectedId?.let { draft.layoutOrFirst(page).tile(it) }
            if (tile == null) {
                tilePositionOpen = false
            } else {
                TilePositionSheet(
                    tile = tile,
                    onDismiss = { tilePositionOpen = false },
                    onApply = { x, y ->
                        when (
                            val result = applyTilePosition(
                                draft.layoutOrFirst(page),
                                tile.id,
                                x,
                                y,
                            )
                        ) {
                            is TileSizeResult.Applied -> {
                                val rect = result.layout.tile(tile.id)?.rect ?: tile.rect
                                // Through commit, so Undo takes it back.
                                commitPage(
                                    result.layout,
                                    "Moved to X ${rect.column} · Y ${rect.row}.",
                                )
                                tilePositionOpen = false
                                null
                            }
                            is TileSizeResult.Refused -> result.message
                        }
                    },
                )
            }
        }

        if (tileEditorOpen) {
            val tile = selectedId?.let { draft.layoutOrFirst(page).tile(it) }
            val metrics = gridMetrics
            if (tile == null || metrics == null) {
                tileEditorOpen = false
            } else {
                TileEditor(
                    tile = tile,
                    tileWidth = metrics.tileWidth(tile.rect),
                    tileHeight = metrics.tileHeight(tile.rect),
                    cellWidth = metrics.pitchX,
                    cellHeight = metrics.pitchY,
                    context = shownContext,
                    shellLogo = tile.config.logoId?.let { customLogos[it] }
                        ?: tile.config.appId?.let { pcAppIcons[it] }
                                ?: tile.config.taskbarId?.let { shownContext?.taskbarIcons?.get(it) },
                    customLogos = customLogos,
                    logoStore = logoStore,
                    onCustomLogo = onCustomLogo,
                    onDismiss = { tileEditorOpen = false },
                    onSave = { config ->
                        configureTile(draft.layoutOrFirst(page), tile.id, config)?.let {
                            commitPage(it, "${tileTitle(tile)} updated.")
                        }
                        tileEditorOpen = false
                    },
                )
            }
        }

        if (pagesOpen) {
            PagesSheet(
                draft = draft,
                current = page,
                onDismiss = { pagesOpen = false },
                onChange = { next, message, goTo ->
                    commit(next, message)
                    page = goTo?.takeIf { it in next.pageKeys() }
                        ?: page.takeIf { it in next.pageKeys() } ?: next.pageKeys().first()
                    selectedId = null
                },
            )
        }

        if (resetOpen) {
            AlertDialog(
                onDismissRequest = { resetOpen = false },
                containerColor = tokens.dialog,
                shape = RoundedCornerShape(12.dp),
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
                            commitPage(
                                defaults.layoutForKey(page) ?: PageLayout(emptyList()),
                                "${draft.pageName(page)} reset.",
                            )
                        }) {
                            Text("Reset ${draft.pageName(page)}", color = tokens.accent)
                        }
                        TextButton(onClick = {
                            resetOpen = false
                            selectedId = null
                            page = "home"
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
    page: String,
    draft: PanelLayouts,
    context: TileContext?,
    shellLogo: ImageBitmap?,
    metrics: GridMetrics,
    selected: Boolean,
    dimmed: Boolean = false,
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
    val layout = draft.layoutOrFirst(page)
    Box(
        Modifier
            .gridRect(metrics, tile.rect)
            .offset {
                IntOffset(
                    drag?.dx?.roundToInt() ?: 0,
                    drag?.dy?.roundToInt() ?: 0,
                )
            }
            .zIndex(if (drag != null || selected) 2f else 1f)
            .alpha(if (dimmed && drag == null) 0.55f else 1f),
    ) {
        if (context != null) {
            TileContent(
                tile,
                context,
                metrics.tileWidth(tile.rect),
                metrics.tileHeight(tile.rect),
                Modifier.fillMaxSize(),
                cellWidth = metrics.pitchX,
                cellHeight = metrics.pitchY,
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
                    .size(36.dp)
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
                    .size(48.dp)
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
fun EditorButton(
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
            .height(36.dp)
            .clip(RoundedCornerShape(10.dp))
            .background(
                when {
                    !enabled -> Color(0x0AFFFFFF)
                    filled -> tokens.accent
                    else -> Color(0x14FFFFFF)
                },
            )
            .border(1.dp, tokens.cardBorder, RoundedCornerShape(10.dp))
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
    get() = this in setOf(TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND, TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL)

/**
 * A selected tile's custom size, typed in grid cells. A sheet, like
 * every other editor extra, so the grid being judged keeps its size
 * and the fields never sit under a drag gesture. Prefilled from the
 * tile as it stands when the sheet opens — after a corner drag or a
 * new selection, that is the current size — with the units, the
 * kind's minimum and the page said plainly. Apply is the pure
 * engine's exact-or-refused rule: a refusal stays here as the
 * reason, over a layout nothing has touched.
 */
@Composable
private fun TileSizeSheet(
    tile: PanelTile,
    onDismiss: () -> Unit,
    onApply: (String, String) -> String?,
) {
    var width by remember(tile.id, tile.rect) { mutableStateOf(tile.rect.width.toString()) }
    var height by remember(tile.id, tile.rect) { mutableStateOf(tile.rect.height.toString()) }
    var error by remember(tile.id, tile.rect) { mutableStateOf<String?>(null) }
    val limits = tileLimits(tile.kind)
    Sheet("${tileTitle(tile)} size", onDismiss) {
        Text(
            "Width × height in layout grid cells. The page is " +
                "$LAYOUT_COLUMNS × $LAYOUT_ROWS cells; this tile needs at least " +
                "${limits.minWidth} × ${limits.minHeight}, and at most " +
                "${limits.maxWidth} × ${limits.maxHeight}. A typed size is " +
                "applied exactly where the tile stands, or not at all.",
            color = TextMuted,
            fontSize = 12.sp,
            lineHeight = 16.sp,
        )
        Spacer(Modifier.height(14.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                CardLabel("Width (cells)")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = width,
                    onValueChange = { width = it },
                    placeholder = "Width",
                    keyboardType = KeyboardType.Number,
                    enabled = true,
                )
            }
            Text(
                "×",
                color = TextMuted,
                fontSize = 16.sp,
                modifier = Modifier.padding(horizontal = 10.dp),
            )
            Column(Modifier.weight(1f)) {
                CardLabel("Height (cells)")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = height,
                    onValueChange = { height = it },
                    placeholder = "Height",
                    keyboardType = KeyboardType.Number,
                    enabled = true,
                )
            }
        }
        error?.let {
            Spacer(Modifier.height(10.dp))
            Text(it, color = DeckPink, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
        }
        Spacer(Modifier.height(16.dp))
        SheetButton("Apply size") { error = onApply(width, height) }
    }
}

/**
 * A selected tile's exact top-left, typed in grid cells: X is the
 * column and Y the row on the 48 by 24 page, both from 0, the same
 * numbers the footer shows live during a drag and the WinUI editor
 * shows. Applied exactly or refused with the reason — a typed
 * position never swaps or clamps; dragging is still how tiles trade.
 */
@Composable
private fun TilePositionSheet(
    tile: PanelTile,
    onDismiss: () -> Unit,
    onApply: (String, String) -> String?,
) {
    var x by remember(tile.id, tile.rect) { mutableStateOf(tile.rect.column.toString()) }
    var y by remember(tile.id, tile.rect) { mutableStateOf(tile.rect.row.toString()) }
    var error by remember(tile.id, tile.rect) { mutableStateOf<String?>(null) }
    Sheet("${tileTitle(tile)} position", onDismiss) {
        Text(
            "Top-left in layout grid cells. The page is " +
                "$LAYOUT_COLUMNS × $LAYOUT_ROWS; this ${tile.rect.width} × " +
                "${tile.rect.height} tile can sit at X 0–" +
                "${LAYOUT_COLUMNS - tile.rect.width}, Y 0–" +
                "${LAYOUT_ROWS - tile.rect.height}. A typed position is " +
                "applied exactly, or not at all; drag to swap.",
            color = TextMuted,
            fontSize = 12.sp,
            lineHeight = 16.sp,
        )
        Spacer(Modifier.height(14.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                CardLabel("X (cells)")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = x,
                    onValueChange = { x = it },
                    placeholder = "X",
                    keyboardType = KeyboardType.Number,
                    enabled = true,
                )
            }
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                CardLabel("Y (cells)")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = y,
                    onValueChange = { y = it },
                    placeholder = "Y",
                    keyboardType = KeyboardType.Number,
                    enabled = true,
                )
            }
        }
        error?.let {
            Spacer(Modifier.height(10.dp))
            Text(it, color = DeckPink, fontSize = 12.sp, fontWeight = FontWeight.SemiBold)
        }
        Spacer(Modifier.height(16.dp))
        SheetButton("Apply position") { error = onApply(x, y) }
    }
}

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
        CardLabel("Cards · live, with their graphs and bars")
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

        CardLabel("Action tile · a button, no graph")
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

        CardLabel("Stat tile · one number, in the style you pick")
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
        Spacer(Modifier.height(6.dp))
        Text(
            "Graph and meter appear only where the PC sends real history " +
                "or a real whole; the style you pick is the style it wears.",
            color = TextMuted,
            fontSize = 11.sp,
        )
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

        CardLabel("PC app tile · a button")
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
                "an id the agent issued. A tile is highlighted while the " +
                "app runs; one tap opens it, or closes it gracefully — " +
                "never a force-kill. A tile shows the program's real " +
                "logo when the agent has one, and the selected tile's " +
                "Logo… can override it with your own image.",
            color = TextMuted,
            fontSize = 11.sp,
        )
        Spacer(Modifier.height(20.dp))

        CardLabel("Command tile · a button")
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
        Spacer(Modifier.height(20.dp))

        CardLabel("Windows control tile")
        Spacer(Modifier.height(8.dp))
        ChipFlow {
            WindowsControls.catalogue.forEach { control ->
                EditorChip(control.title, false) {
                    add(TileKind.WINDOWS_CONTROL, TileConfig(controlId = control.id))
                }
            }
        }
        Spacer(Modifier.height(6.dp))
        Text(
            "Location, Night light, VPN and Focus assist are real toggles " +
                "when Windows allows them, highlighted while on. All " +
                "settings, Connect, Project and Screen snip are actions. " +
                "Network stays unavailable rather than risking the " +
                "connection carrying ol-deck.",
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
fun rememberLogoPicker(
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
                        .clip(RoundedCornerShape(12.dp)),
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
                .clip(RoundedCornerShape(12.dp))
                .background(tokens.dialog)
                .border(1.dp, tokens.cardBorder, RoundedCornerShape(12.dp))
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
fun ChipFlow(content: @Composable () -> Unit) {
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(7.dp),
        verticalArrangement = Arrangement.spacedBy(7.dp),
    ) { content() }
}

@Composable
fun EditorChip(label: String, selected: Boolean, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .clip(RoundedCornerShape(10.dp))
            .background(if (selected) tokens.accent else Color(0x14FFFFFF))
            .border(1.dp, tokens.cardBorder, RoundedCornerShape(10.dp))
            .clickable(onClick = onClick)
            .padding(horizontal = 14.dp, vertical = 10.dp),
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
fun SheetButton(label: String, enabled: Boolean = true, onClick: () -> Unit) {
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

/**
 * Pages: any page can be renamed or deleted, System, Home and
 * Controls included, with at least one page always left and at most
 * [MAX_PAGES] visible. Deleting asks first and clears that page's
 * tiles; everything here is the layout draft, so Undo, Cancel and
 * Done mean what they always have. Extra pages still reorder among
 * themselves; the visible core pages keep their order.
 */
@Composable
private fun PagesSheet(
    draft: PanelLayouts,
    current: String,
    onDismiss: () -> Unit,
    onChange: (PanelLayouts, String, String?) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var newName by remember { mutableStateOf("Page ${draft.pageKeys().size + 1}") }
    var rename by remember(current) { mutableStateOf(draft.pageName(current)) }
    var confirmDelete by remember { mutableStateOf<String?>(null) }
    Sheet("Pages", onDismiss) {
        Text(
            "Any page can be renamed or deleted. At least one page " +
                "stays, and $MAX_PAGES pages is the most.",
            color = TextMuted,
            fontSize = 12.sp,
            lineHeight = 16.sp,
        )
        Spacer(Modifier.height(12.dp))
        draft.pageKeys().forEach { key ->
            val extraIndex = draft.extraPages.indexOfFirst { it.id == key }
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    draft.pageName(key),
                    color = Color.White,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                if (extraIndex >= 0) {
                    EditorChip("‹", false) {
                        if (extraIndex > 0) {
                            onChange(
                                moveExtraPage(draft, key, -1),
                                "${draft.pageName(key)} moved.",
                                null,
                            )
                        }
                    }
                    Spacer(Modifier.width(6.dp))
                    EditorChip("›", false) {
                        if (extraIndex < draft.extraPages.size - 1) {
                            onChange(
                                moveExtraPage(draft, key, 1),
                                "${draft.pageName(key)} moved.",
                                null,
                            )
                        }
                    }
                    Spacer(Modifier.width(6.dp))
                }
                if (draft.pageKeys().size > 1) {
                    EditorChip("Delete", false) { confirmDelete = key }
                }
            }
            Spacer(Modifier.height(8.dp))
        }
        if (draft.pageKeys().size <= 1) {
            Text(
                "This is the only page, so it cannot be deleted.",
                color = TextMuted,
                fontSize = 12.sp,
            )
            Spacer(Modifier.height(8.dp))
        }
        Spacer(Modifier.height(6.dp))
        CardLabel("Rename this page")
        Spacer(Modifier.height(8.dp))
        DeckField(
            value = rename,
            onValueChange = { rename = it.take(MAX_PAGE_NAME_LENGTH) },
            placeholder = "Page name",
            keyboardType = KeyboardType.Text,
            enabled = true,
            capitalization = KeyboardCapitalization.Words,
        )
        Spacer(Modifier.height(8.dp))
        SheetButton(
            "Rename",
            enabled = cleanTileText(rename, MAX_PAGE_NAME_LENGTH) != null,
        ) { onChange(renamePage(draft, current, rename), "Page renamed.", current) }
        Spacer(Modifier.height(16.dp))
        CardLabel("New page")
        Spacer(Modifier.height(8.dp))
        DeckField(
            value = newName,
            onValueChange = { newName = it.take(MAX_PAGE_NAME_LENGTH) },
            placeholder = "Page name",
            keyboardType = KeyboardType.Text,
            enabled = draft.pageKeys().size < MAX_PAGES,
            capitalization = KeyboardCapitalization.Words,
        )
        Spacer(Modifier.height(8.dp))
        SheetButton(
            if (draft.pageKeys().size < MAX_PAGES) "Add page" else "$MAX_PAGES pages is the most",
            enabled = draft.pageKeys().size < MAX_PAGES &&
                cleanTileText(newName, MAX_PAGE_NAME_LENGTH) != null,
        ) {
            val id = "page-" + UUID.randomUUID().toString().replace("-", "").take(12)
            onChange(addExtraPage(draft, id, newName), "Page added. Add tiles to it.", id)
            onDismiss()
        }
    }
    confirmDelete?.let { key ->
        AlertDialog(
            onDismissRequest = { confirmDelete = null },
            containerColor = tokens.dialog,
            shape = RoundedCornerShape(12.dp),
            title = {
                Text(
                    "Delete ${draft.pageName(key)}?",
                    color = Color.White,
                    fontWeight = FontWeight.Bold,
                )
            },
            text = {
                Text(
                    "The page and its tiles go. Undo can still take it " +
                        "back until Done.",
                    color = TextMuted,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    confirmDelete = null
                    val next = deletePage(draft, key)
                    onChange(
                        next,
                        "${draft.pageName(key)} deleted.",
                        if (key == current) next.pageKeys().first() else null,
                    )
                }) { Text("Delete", color = DeckRed) }
            },
            dismissButton = {
                TextButton(onClick = { confirmDelete = null }) {
                    Text("Cancel", color = TextSoft)
                }
            },
        )
    }
}
