package com.rayed.deck.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.data.TileLogoStore
import com.rayed.deck.model.Actions
import com.rayed.deck.util.ElementCells
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.ElementPositionCells
import com.rayed.deck.util.MeasuredElement
import com.rayed.deck.util.elementOffsetForPosition
import com.rayed.deck.util.elementPositionCells
import com.rayed.deck.util.elementPositionText
import com.rayed.deck.util.parseElementPosition
import com.rayed.deck.util.MAX_ELEMENT_HEIGHT_CELLS_CENTI
import com.rayed.deck.util.MAX_ELEMENT_WIDTH_CELLS_CENTI
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.SLIDER_TILE_KINDS
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.cleanElementOffsets
import com.rayed.deck.util.cleanShortcutLogoIds
import com.rayed.deck.util.cleanTileColour
import com.rayed.deck.util.defaultSliderOrientation
import com.rayed.deck.util.elementCellSizeText
import com.rayed.deck.util.elementCellsText
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.hardwareNameApplies
import com.rayed.deck.util.hardwareNameLabel
import com.rayed.deck.util.hardwareNameOverride
import com.rayed.deck.util.parseElementCells
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.readableTileText
import com.rayed.deck.util.sanitizeHomeShortcutIds
import com.rayed.deck.util.tileTitle

/**
 * One tile, edited separately: the tile itself, large, with its elements
 * draggable wherever they are wanted, its own colours, and its icons.
 *
 * The replica is exact because it is not a replica at all — it is the
 * panel's own [TileContent] for this instance, at the size the grid gave
 * it, over the report the layout editor froze, drawn larger with a
 * graphics layer. Nothing here re-draws a card, so nothing here can
 * disagree with the panel about what a tile looks like. Each contract
 * element (ui/TileElements.kt) wears its outline and name and drags as
 * a whole; the drag layer consumes every touch, so a slider, seek bar or
 * button being arranged can never fire, and the clamp keeps part of
 * every element inside the card. Offsets are permille of the tile, so
 * the arrangement survives a resize and syncs to the PC editor as the
 * same arrangement.
 *
 * Everything is a draft with undo: Done hands the config back to the
 * layout editor's own draft, Cancel and Back drop it whole. While the
 * PC is away there is no report to draw the tile from, so its shell
 * stands here and colours and icons still edit; elements wait for the
 * tile itself rather than being arranged on a diagram of it.
 */
@Composable
fun TileEditor(
    tile: PanelTile,
    tileWidth: Dp,
    tileHeight: Dp,
    cellWidth: Dp = 20.dp,
    cellHeight: Dp = 15.dp,
    context: TileContext?,
    shellLogo: ImageBitmap?,
    customLogos: Map<String, ImageBitmap>,
    logoStore: TileLogoStore,
    onCustomLogo: (String, ImageBitmap) -> Unit,
    onDismiss: () -> Unit,
    onSave: (TileConfig) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var draft by remember(tile.id) { mutableStateOf(tile.config) }
    var history by remember(tile.id) { mutableStateOf<List<TileConfig>>(emptyList()) }
    var error by remember { mutableStateOf<String?>(null) }
    // Which logo the picker is for: a Shortcuts button place, or -1 for
    // the tile's own.
    var pickTarget by remember { mutableStateOf<Int?>(null) }
    var lastElement by remember(tile.id) { mutableStateOf<String?>(null) }
    // Each element's measured size in cells, as the replica places
    // it (ui/TileElements.kt): the stored absolute size exactly, or
    // the default/legacy visual size measured on this phone.
    var measured by remember(tile.id) {
        mutableStateOf<Map<String, MeasuredElement>>(emptyMap())
    }
    val sideScroll = rememberScrollState()
    // Hick's law in the inspector: position and size first, the theme
    // folded below unless this tile already wears one of its own.
    var themeOpen by remember(tile.id) {
        mutableStateOf(
            tile.config.themeAccent != null || tile.config.themeBackground != null ||
                tile.config.themeText != null,
        )
    }
    // The same tile, growing into its editor: one brief entrance of
    // the tile itself, not a new screen's diagram. A true shared
    // element would need the grid tile and this replica in one
    // measured transition, which the full-screen editor does not
    // have; this is the closest honest continuity, and it stands
    // still with animations off.
    val entranceStill = reducedMotion()
    val entrance = remember(tile.id) { Animatable(if (entranceStill) 1f else 0.94f) }
    // Remounted once it lands, so element measurements are taken at
    // the final scale and never 6% out from the entrance.
    var entranceDone by remember(tile.id) { mutableStateOf(entranceStill) }
    LaunchedEffect(tile.id) {
        if (!entranceStill) {
            entrance.animateTo(1f, tween(180))
            entranceDone = true
        }
    }
    // Picking an element brings its size fields, at the top of the
    // scrolling column, back into view; the tile beside the column
    // does not move, so a drag that did the picking is not disturbed.
    LaunchedEffect(lastElement) {
        if (lastElement != null) sideScroll.scrollTo(0)
    }

    fun record() {
        history = (history + draft).takeLast(40)
    }

    fun change(next: TileConfig) {
        if (next != draft) {
            record()
            draft = next
        }
    }

    val pickLogo = rememberLogoPicker(
        logoStore,
        onPicked = { id, image ->
            onCustomLogo(id, image)
            when (val target = pickTarget) {
                null -> Unit
                -1 -> change(draft.copy(logoId = id))
                else -> {
                    val logos = (draft.shortcutLogoIds + List(4) { "" })
                        .take(4).toMutableList()
                    logos[target] = id
                    change(draft.copy(shortcutLogoIds = cleanShortcutLogoIds(logos)))
                }
            }
            pickTarget = null
        },
        onError = { error = "That image could not be read as a logo." },
    )

    // The picked element and its stored entry, read from the draft on
    // every composition: the size bar and the custom-size fields both
    // answer from these, so a drag, an undo and a reset reach both.
    // No entry is the default place and size.
    val selected = lastElement
    val selectedOffset = selected?.let { id ->
        draft.elementOffsets.firstOrNull { it.id == id }
    }
    val selectedCells = selected?.let { id ->
        val width = selectedOffset?.widthCellsCenti
        val height = selectedOffset?.heightCellsCenti
        if (width != null && height != null) ElementCells(width, height)
        else measured[id]?.cells
    }
    // X/Y from the measured default place and the draft's own offset,
    // so the readout follows a drag live and an undo or reset with it.
    val tileWidthCells = tileWidth.value / cellWidth.value
    val tileHeightCells = tileHeight.value / cellHeight.value
    val selectedMeasured = selected?.let { measured[it] }
    val selectedPosition = selectedMeasured?.let {
        elementPositionCells(it, selectedOffset, tileWidthCells, tileHeightCells)
    }

    BackHandler(onBack = onDismiss)
    Box(
        Modifier
            .fillMaxSize()
            .background(tokens.background)
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {}
            .imePadding(),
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
                Text(
                    tileTitle(tile.copy(config = draft)),
                    color = Color.White,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                EditorButton("Undo", enabled = history.isNotEmpty()) {
                    history.lastOrNull()?.let { previous ->
                        draft = previous
                        history = history.dropLast(1)
                    }
                }
                lastElement?.let { element ->
                    EditorButton(
                        "Reset ${elementLabel(element)}",
                        enabled = draft.elementOffsets.any { it.id == element },
                    ) {
                        change(
                            draft.copy(
                                elementOffsets = draft.elementOffsets.filter { it.id != element },
                            ),
                        )
                    }
                }
                EditorButton(
                    "Reset elements",
                    enabled = draft.elementOffsets.isNotEmpty(),
                ) {
                    change(draft.copy(elementOffsets = emptyList()))
                }
                EditorButton("Done", primary = true) { onSave(draft) }
            }
            Spacer(Modifier.height(6.dp))
            if (context != null) {
                // The selected element's current size (v0.7.7), in its
                // own bar over the tile rather than in the scrolling
                // column beside it, where a scroll could take it off
                // screen mid-drag. It reads the draft itself, which
                // the corner handle rewrites on every drag amount, so
                // the cells follow the finger live; an element
                // with no stored entry is at its default, which is
                // also what a reset, an undo, or a resize back to
                // exactly the default leaves behind. The bar stands
                // here with a hint before anything is picked, at the
                // same type size, so selecting an element does not
                // shrink the tile under the finger that picked it.
                // No line limit: a long name at a large text size
                // wraps instead of being cut off.
                Box(
                    Modifier
                        .fillMaxWidth()
                        .clip(RoundedCornerShape(10.dp))
                        .background(
                            if (selected != null) {
                                tokens.accentContainer
                            } else {
                                tokens.surfaceMuted
                            },
                        )
                        .border(
                            1.dp,
                            if (selected != null) tokens.accent else tokens.cardBorder,
                            RoundedCornerShape(10.dp),
                        )
                        .padding(horizontal = 12.dp, vertical = 7.dp),
                ) {
                    Text(
                        when {
                            selected == null -> "Tap an element to see its size."
                            selectedCells != null -> elementCellSizeText(
                                elementLabel(selected), selectedCells,
                            ) + (selectedPosition?.let {
                                " · X ${elementPositionText(it.xCenti)} · " +
                                    "Y ${elementPositionText(it.yCenti)}"
                            } ?: "")
                            else -> "${elementLabel(selected)} · measuring…"
                        },
                        color = if (selected != null) Color.White else TextMuted,
                        fontSize = 15.sp,
                        lineHeight = 20.sp,
                        fontWeight = if (selected != null) {
                            FontWeight.Bold
                        } else {
                            FontWeight.SemiBold
                        },
                    )
                }
                Spacer(Modifier.height(6.dp))
            }
            Row(Modifier.weight(1f).fillMaxWidth()) {
                BoxWithConstraints(
                    Modifier.weight(1f).fillMaxHeight(),
                    contentAlignment = Alignment.Center,
                ) {
                    // The tile at its grid size, drawn as large as the
                    // room allows and never a different shape.
                    val shown = minOf(
                        maxWidth.value / tileWidth.value,
                        maxHeight.value / tileHeight.value,
                    ).coerceAtLeast(0.1f)
                    val shownTile = tile.copy(config = draft)
                    Box(
                        Modifier.size(tileWidth * shown, tileHeight * shown)
                            .graphicsLayer(
                                scaleX = entrance.value,
                                scaleY = entrance.value,
                                alpha = entrance.value,
                            ),
                        contentAlignment = Alignment.Center,
                    ) {
                        key(entranceDone) {
                        Box(
                            Modifier
                                .size(tileWidth, tileHeight)
                                .graphicsLayer(scaleX = shown, scaleY = shown),
                        ) {
                            if (context != null) {
                                CompositionLocalProvider(
                                    LocalElementEdit provides ElementEdit(
                                        displayScale = shown,
                                        onDragStart = { id -> lastElement = id; record() },
                                        onDrag = { offset ->
                                            draft = draft.copy(
                                                elementOffsets = cleanElementOffsets(
                                                    tile.kind,
                                                    draft.elementOffsets
                                                        .filter { it.id != offset.id } +
                                                        offset,
                                                ),
                                            )
                                        },
                                        onDragEnd = {},
                                        // A tap only picks the element, so
                                        // its size can be read before the
                                        // handle is touched; undo is still
                                        // recorded by a drag alone.
                                        onSelect = { id -> lastElement = id },
                                        onMeasured = { id, cells ->
                                            if (measured[id] != cells) {
                                                measured = measured + (id to cells)
                                            }
                                        },
                                    ),
                                ) {
                                    TileContent(
                                        shownTile,
                                        context.copy(customLogos = customLogos),
                                        tileWidth,
                                        tileHeight,
                                        Modifier.fillMaxSize(),
                                        cellWidth = cellWidth,
                                        cellHeight = cellHeight,
                                    )
                                }
                            } else {
                                TileShell(shownTile, Modifier.fillMaxSize(), shellLogo)
                            }
                        }
                        }
                    }
                }
                Spacer(Modifier.width(14.dp))
                Column(
                    Modifier
                        .width(264.dp)
                        .fillMaxHeight()
                        .verticalScroll(sideScroll)
                        .padding(end = 2.dp, bottom = 10.dp),
                ) {
                    if (context != null && selected != null &&
                        selectedPosition != null
                    ) {
                        ElementPositionFields(selected, selectedPosition) { position ->
                            val next = elementOffsetForPosition(
                                selectedOffset ?: ElementOffset(selected, 0, 0),
                                position,
                                // The size on screen, absolute included.
                                selectedMeasured.copy(
                                    cells = selectedCells ?: selectedMeasured.cells,
                                ),
                                tileWidthCells,
                                tileHeightCells,
                            )
                            if (next == null) {
                                "That would leave no part of the element in " +
                                    "the tile, or pass what its stored offset " +
                                    "can hold. Nothing changed."
                            } else {
                                change(
                                    draft.copy(
                                        elementOffsets = cleanElementOffsets(
                                            tile.kind,
                                            draft.elementOffsets
                                                .filter { it.id != selected } + next,
                                        ),
                                    ),
                                )
                                null
                            }
                        }
                        Spacer(Modifier.height(14.dp))
                    }
                    if (context != null && selected != null && selectedCells != null) {
                        ElementSizeFields(selected, selectedCells) { width, height ->
                            // The place is kept, only the size is asked
                            // for, and it lands through the same draft
                            // and undo as a drag. A typed size is always
                            // absolute cells with the legacy scales reset,
                            // even at the size already measured, so the
                            // element keeps that box in any tile; Reset
                            // removes the whole entry, as it always has.
                            change(
                                draft.copy(
                                    elementOffsets = cleanElementOffsets(
                                        tile.kind,
                                        draft.elementOffsets
                                            .filter { it.id != selected } +
                                            ElementOffset(
                                                selected,
                                                selectedOffset?.x ?: 0,
                                                selectedOffset?.y ?: 0,
                                                widthCellsCenti = width,
                                                heightCellsCenti = height,
                                            ),
                                    ),
                                ),
                            )
                        }
                        Spacer(Modifier.height(14.dp))
                    }
                    error?.let {
                        Text(
                            it,
                            color = DeckPink,
                            fontSize = 12.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                        Spacer(Modifier.height(8.dp))
                    }
                    hardwareNameLabel(tile.kind, draft.stat)?.let { label ->
                        HardwareNameFields(
                            label = label,
                            automatic = if (label.startsWith("CPU")) {
                                context?.state?.cpuName
                            } else {
                                context?.state?.gpu?.adapterName
                            },
                            override = draft.titleOverride,
                            sample = context?.staticEditorPreview == true,
                        ) { change(draft.copy(titleOverride = it)) }
                        Spacer(Modifier.height(14.dp))
                    }
                    Text(
                        if (context != null) {
                            "Sample data. Drag any outlined element, or its " +
                                "corner handle to resize it. Part of it always " +
                                "stays inside the tile."
                        } else {
                            "The PC is away, so this is the tile's shell. " +
                                "Colours and icons edit here; elements can be " +
                                "arranged when the tile itself is back."
                        },
                        color = TextMuted,
                        fontSize = 11.sp,
                        lineHeight = 15.sp,
                    )
                    if (tile.kind in SLIDER_TILE_KINDS) {
                        Spacer(Modifier.height(14.dp))
                        CardLabel("Slider orientation")
                        Spacer(Modifier.height(7.dp))
                        ChipFlow {
                            EditorChip("Default", draft.sliderOrientation == null) {
                                change(draft.copy(sliderOrientation = null))
                            }
                            EditorChip(
                                "Horizontal",
                                draft.sliderOrientation == SliderOrientation.HORIZONTAL,
                            ) {
                                change(
                                    draft.copy(
                                        sliderOrientation = SliderOrientation.HORIZONTAL,
                                    ),
                                )
                            }
                            EditorChip(
                                "Vertical",
                                draft.sliderOrientation == SliderOrientation.VERTICAL,
                            ) {
                                change(
                                    draft.copy(
                                        sliderOrientation = SliderOrientation.VERTICAL,
                                    ),
                                )
                            }
                        }
                        Spacer(Modifier.height(5.dp))
                        Text(
                            "This tile's default is " +
                                if (defaultSliderOrientation(tile.kind) ==
                                    SliderOrientation.VERTICAL
                                ) {
                                    "vertical."
                                } else {
                                    "horizontal."
                                },
                            color = TextMuted,
                            fontSize = 11.sp,
                            lineHeight = 15.sp,
                        )
                    }
                    Spacer(Modifier.height(14.dp))
                    EditorChip(
                        if (themeOpen) "Tile theme \u2304" else "Tile theme \u203a",
                        themeOpen,
                    ) { themeOpen = !themeOpen }
                    Spacer(Modifier.height(4.dp))
                    if (themeOpen) {
                    TileColourRow(
                        "Accent",
                        draft.themeAccent,
                        ACCENT_PRESETS,
                    ) { change(draft.copy(themeAccent = it)) }
                    TileColourRow(
                        "Background",
                        draft.themeBackground,
                        BACKGROUND_PRESETS,
                    ) { change(draft.copy(themeBackground = it)) }
                    TileColourRow(
                        "Text",
                        draft.themeText,
                        TEXT_PRESETS,
                    ) { change(draft.copy(themeText = it)) }
                    val chosenText = parseHexColour(draft.themeText)
                    val background = parseHexColour(draft.themeBackground)
                        ?: (0xFF000000L or
                            ((tokens.card.value shr 32).toLong() and 0xFFFFFFL))
                    if (chosenText != null &&
                        readableTileText(background, chosenText) != chosenText
                    ) {
                        Text(
                            "That text cannot be read on this background, so " +
                                "it is drawn in a readable colour instead. " +
                                "Your choice is kept and comes back if the " +
                                "background changes.",
                            color = DeckAmber,
                            fontSize = 11.sp,
                            lineHeight = 15.sp,
                        )
                        Spacer(Modifier.height(6.dp))
                    }
                    if (draft.themeAccent != null || draft.themeBackground != null ||
                        draft.themeText != null
                    ) {
                        EditorChip("Reset to deck theme", false) {
                            change(
                                draft.copy(
                                    themeAccent = null,
                                    themeBackground = null,
                                    themeText = null,
                                ),
                            )
                        }
                        Spacer(Modifier.height(6.dp))
                    }
                    }
                    if (tile.kind in ICON_KINDS) {
                        Spacer(Modifier.height(10.dp))
                        CardLabel("Icons")
                        Spacer(Modifier.height(7.dp))
                        ChipFlow {
                            EditorChip("Themed", draft.iconThemed) {
                                change(draft.copy(iconThemed = true))
                            }
                            EditorChip("Original colours", !draft.iconThemed) {
                                change(draft.copy(iconThemed = false))
                            }
                        }
                        Spacer(Modifier.height(5.dp))
                        Text(
                            "Themed dresses a picked logo or the PC's icon in " +
                                "this tile's accent, keeping its shape and " +
                                "shading.",
                            color = TextMuted,
                            fontSize = 11.sp,
                            lineHeight = 15.sp,
                        )
                    }
                    if (tile.kind in LAUNCH_KINDS) {
                        Spacer(Modifier.height(10.dp))
                        ChipFlow {
                            EditorChip(
                                if (draft.logoId == null) {
                                    "Pick a logo…"
                                } else {
                                    "Replace logo…"
                                },
                                draft.logoId != null,
                            ) {
                                pickTarget = -1
                                pickLogo()
                            }
                            if (draft.logoId != null) {
                                EditorChip("Remove logo", false) {
                                    change(draft.copy(logoId = null))
                                }
                            }
                        }
                    }
                    if (tile.kind == TileKind.SHORTCUTS) {
                        Spacer(Modifier.height(12.dp))
                        CardLabel("Button icons")
                        sanitizeHomeShortcutIds(draft.shortcutIds)
                            .forEachIndexed { place, actionId ->
                                val title = draft.shortcutLabels.getOrNull(place)
                                    ?.takeIf { it.isNotBlank() }
                                    ?: Actions.catalogue
                                        .firstOrNull { it.id == actionId }?.title
                                    ?: actionId
                                val logoId = draft.shortcutLogoIds
                                    .getOrNull(place)?.takeIf { it.isNotEmpty() }
                                Spacer(Modifier.height(8.dp))
                                Text(
                                    title,
                                    color = TextSoft,
                                    fontSize = 12.sp,
                                    fontWeight = FontWeight.SemiBold,
                                    maxLines = 1,
                                    overflow = TextOverflow.Ellipsis,
                                )
                                Spacer(Modifier.height(4.dp))
                                ChipFlow {
                                    EditorChip(
                                        if (logoId == null) {
                                            "Pick icon…"
                                        } else {
                                            "Replace icon…"
                                        },
                                        logoId != null,
                                    ) {
                                        pickTarget = place
                                        pickLogo()
                                    }
                                    if (logoId != null) {
                                        EditorChip("Remove", false) {
                                            val logos = (draft.shortcutLogoIds +
                                                List(4) { "" }).take(4).toMutableList()
                                            logos[place] = ""
                                            change(
                                                draft.copy(
                                                    shortcutLogoIds =
                                                        cleanShortcutLogoIds(logos),
                                                ),
                                            )
                                        }
                                    }
                                }
                            }
                    }
                }
            }
        }
    }
}

private val ICON_KINDS = setOf(
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND, TileKind.SHORTCUTS,
    TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
)
private val LAUNCH_KINDS = setOf(
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND,
    TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
)

private val ACCENT_PRESETS = listOf(
    0xFF2997FFL, 0xFF30D158L, 0xFFFF6482L, 0xFFBF5AF2L,
    0xFFFF9F0AL, 0xFFFFD60AL, 0xFF64D2FFL, 0xFFFFFFFFL,
)
private val BACKGROUND_PRESETS = listOf(
    0xFF121218L, 0xFF000000L, 0xFF1C1C22L, 0xFF14202EL,
    0xFF221319L, 0xFF10231AL, 0xFFF2F2F7L, 0xFFFFFFFFL,
)
private val TEXT_PRESETS = listOf(
    0xFFFFFFFFL, 0xFFC7C7CFL, 0xFFFFD60AL, 0xFF64D2FFL,
    0xFF30D158L, 0xFFFF6482L, 0xFF1C1C22L, 0xFF000000L,
)

/**
 * One tile colour: the deck's until a swatch or a plain #RRGGBB says
 * otherwise, and back to the deck's in one tap. Hex that is not a colour
 * is never applied, so the draft always holds a real one or none.
 */
@Composable
private fun TileColourRow(
    label: String,
    value: String?,
    presets: List<Long>,
    onChange: (String?) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var hex by remember(label, value) { mutableStateOf(value.orEmpty()) }
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(
            label,
            color = TextSoft,
            fontSize = 12.sp,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier.weight(1f),
        )
        EditorChip("Deck", value == null) { onChange(null) }
    }
    Spacer(Modifier.height(6.dp))
    ChipFlow {
        presets.forEach { preset ->
            val spelled = formatHexColour(preset)
            Box(
                Modifier
                    .size(36.dp)
                    .clip(CircleShape)
                    .background(Color(preset))
                    .border(
                        if (value == spelled) 3.dp else 1.dp,
                        if (value == spelled) tokens.accent else tokens.cardBorder,
                        CircleShape,
                    )
                    .clickable { onChange(spelled) }
                    .semantics { contentDescription = "$label $spelled" },
            )
        }
    }
    Spacer(Modifier.height(6.dp))
    DeckField(
        value = hex,
        onValueChange = { typed ->
            hex = typed
            cleanTileColour(typed)?.let(onChange)
        },
        placeholder = "#RRGGBB",
        keyboardType = KeyboardType.Text,
        enabled = true,
    )
    if (hex.isNotEmpty() && cleanTileColour(hex) == null) {
        Spacer(Modifier.height(4.dp))
        Text(
            "Use #RRGGBB; the colour above is unchanged.",
            color = TextMuted,
            fontSize = 11.sp,
        )
    }
    Spacer(Modifier.height(12.dp))
}

/**
 * The picked element's custom size (v0.7.8): width and height in
 * decimal cells of the page grid, the same numbers the size bar
 * shows — measured on this phone for a default or legacy element,
 * the stored absolute size exactly for a resized one — so 6.25
 * typed here is 6.25 cells stored, in any tile.
 *
 * The typed words are keyed to the element and the size they were
 * filled from. Typing moves neither, so no recomposition can reset
 * a field under the finger typing in it; a corner drag, an undo, a
 * reset or picking another element moves the size, and the fields
 * refill from the draft instead of keeping a size the element no
 * longer wears. Nothing is applied while typing: Apply takes both
 * fields together, and a field that is not a size inside the stored
 * bounds with at most two decimal places says so and changes
 * nothing — never a silent clamp or rounding. The fields live in
 * the scrolling column beside the tile, so their coming and going
 * never resizes the tile or fights its drag gestures.
 */
@Composable
private fun ElementSizeFields(
    elementId: String,
    cells: ElementCells,
    onApply: (Int, Int) -> Unit,
) {
    var widthText by remember(elementId, cells) {
        mutableStateOf(elementCellsText(cells.widthCenti))
    }
    var heightText by remember(elementId, cells) {
        mutableStateOf(elementCellsText(cells.heightCenti))
    }
    var problem by remember(elementId, cells) {
        mutableStateOf<String?>(null)
    }
    CardLabel("Element size")
    Spacer(Modifier.height(4.dp))
    Text(
        "Grid cells, the same in any tile. Width 0.1–48, " +
            "height 0.1–24, two decimal places.",
        color = TextMuted,
        fontSize = 11.sp,
        lineHeight = 15.sp,
    )
    Spacer(Modifier.height(8.dp))
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Column(Modifier.weight(1f)) {
            Text(
                "Width cells",
                color = TextSoft,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
            )
            Spacer(Modifier.height(4.dp))
            DeckField(
                value = widthText,
                onValueChange = {
                    widthText = it
                    problem = null
                },
                placeholder = "Width",
                keyboardType = KeyboardType.Decimal,
                enabled = true,
            )
        }
        Column(Modifier.weight(1f)) {
            Text(
                "Height cells",
                color = TextSoft,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
            )
            Spacer(Modifier.height(4.dp))
            DeckField(
                value = heightText,
                onValueChange = {
                    heightText = it
                    problem = null
                },
                placeholder = "Height",
                keyboardType = KeyboardType.Decimal,
                enabled = true,
            )
        }
    }
    problem?.let {
        Spacer(Modifier.height(6.dp))
        Text(
            it,
            color = DeckPink,
            fontSize = 12.sp,
            lineHeight = 16.sp,
            fontWeight = FontWeight.SemiBold,
        )
    }
    Spacer(Modifier.height(8.dp))
    EditorButton("Apply size", primary = true) {
        val width = parseElementCells(widthText, MAX_ELEMENT_WIDTH_CELLS_CENTI)
        val height = parseElementCells(heightText, MAX_ELEMENT_HEIGHT_CELLS_CENTI)
        if (width == null || height == null) {
            problem = when {
                width == null && height == null ->
                    "Width 0.1–48 and height 0.1–24 cells, at most " +
                        "two decimal places. Nothing changed."
                width == null ->
                    "Width: 0.1–48 cells, at most two decimal " +
                        "places. Nothing changed."
                else ->
                    "Height: 0.1–24 cells, at most two decimal " +
                        "places. Nothing changed."
            }
        } else {
            problem = null
            widthText = elementCellsText(width)
            heightText = elementCellsText(height)
            onApply(width, height)
        }
    }
}

/**
 * The picked element's top-left in decimal layout cells from the
 * tile's top-left, two decimals — the numbers the bar above the tile
 * shows live during a drag, and the WinUI editor's contract. Storage
 * stays the shipped permille-of-tile offset, so a typed value lands
 * on the nearest permille and the readout may differ by a few
 * hundredths in a large tile; that is said here, not hidden. Keyed
 * like the size fields: typing is never reset, a drag or undo refills.
 */
@Composable
private fun ElementPositionFields(
    elementId: String,
    position: ElementPositionCells,
    onApply: (ElementPositionCells) -> String?,
) {
    var xText by remember(elementId, position) {
        mutableStateOf(elementPositionText(position.xCenti))
    }
    var yText by remember(elementId, position) {
        mutableStateOf(elementPositionText(position.yCenti))
    }
    var problem by remember(elementId, position) { mutableStateOf<String?>(null) }
    CardLabel("Element position")
    Spacer(Modifier.height(4.dp))
    Text(
        "Top-left in grid cells from the tile's top-left, two decimal " +
            "places. Stored to the nearest 0.1% of the tile, so the " +
            "readout may differ by a few hundredths in a large tile.",
        color = TextMuted,
        fontSize = 11.sp,
        lineHeight = 15.sp,
    )
    Spacer(Modifier.height(8.dp))
    Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Column(Modifier.weight(1f)) {
            Text(
                "X cells",
                color = TextSoft,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
            )
            Spacer(Modifier.height(4.dp))
            DeckField(
                value = xText,
                onValueChange = {
                    xText = it
                    problem = null
                },
                placeholder = "X",
                keyboardType = KeyboardType.Decimal,
                enabled = true,
            )
        }
        Column(Modifier.weight(1f)) {
            Text(
                "Y cells",
                color = TextSoft,
                fontSize = 12.sp,
                fontWeight = FontWeight.SemiBold,
            )
            Spacer(Modifier.height(4.dp))
            DeckField(
                value = yText,
                onValueChange = {
                    yText = it
                    problem = null
                },
                placeholder = "Y",
                keyboardType = KeyboardType.Decimal,
                enabled = true,
            )
        }
    }
    problem?.let {
        Spacer(Modifier.height(6.dp))
        Text(
            it,
            color = DeckPink,
            fontSize = 12.sp,
            lineHeight = 16.sp,
            fontWeight = FontWeight.SemiBold,
        )
    }
    Spacer(Modifier.height(8.dp))
    EditorButton("Apply position", primary = true) {
        val x = parseElementPosition(xText)
        val y = parseElementPosition(yText)
        problem = if (x == null || y == null) {
            "X and Y in cells, at most two decimal places. Nothing changed."
        } else {
            onApply(ElementPositionCells(x, y))
        }
    }
}

/**
 * The CPU or GPU name, explicit in the phone editor: the automatic
 * name as the placeholder and helper, a typed name stored as the one
 * `titleOverride` every render path honours, and blank or Reset
 * automatic back to what Windows gives. Nothing applies while
 * typing, and a name storage would drop is refused in words.
 */
@Composable
private fun HardwareNameFields(
    label: String,
    automatic: String?,
    override: String?,
    sample: Boolean = false,
    onChange: (String?) -> Unit,
) {
    var typed by remember(label, override) { mutableStateOf(override.orEmpty()) }
    var refused by remember(label, override) { mutableStateOf(false) }
    CardLabel(label)
    Spacer(Modifier.height(6.dp))
    DeckField(
        value = typed,
        onValueChange = {
            typed = it
            refused = false
        },
        placeholder = automatic?.takeIf { it.isNotBlank() } ?: "Automatic",
        keyboardType = KeyboardType.Text,
        enabled = true,
    )
    Spacer(Modifier.height(4.dp))
    Text(
        when {
            refused -> "Up to 32 characters; the name above is unchanged."
            automatic.isNullOrBlank() ->
                "Blank keeps the name Windows gives this PC."
            sample -> "Sample: $automatic. Blank keeps the real " +
                "name Windows gives."
            else -> "Automatic: $automatic. Blank keeps it."
        },
        color = if (refused) DeckPink else TextMuted,
        fontSize = 11.sp,
        lineHeight = 15.sp,
    )
    Spacer(Modifier.height(8.dp))
    ChipFlow {
        EditorChip("Apply name", false) {
            if (hardwareNameApplies(typed)) {
                onChange(hardwareNameOverride(typed))
            } else {
                refused = true
            }
        }
        if (override != null) {
            EditorChip("Reset automatic", false) { onChange(null) }
        }
    }
}
