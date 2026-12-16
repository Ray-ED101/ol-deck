package com.rayed.deck.util

import com.rayed.deck.model.Actions
import com.rayed.deck.model.WindowsControls

/**
 * The panel layout, as pure data and pure rules.
 *
 * Every page is a 48 by 24 grid. The units are deliberately fine: a
 * phone-launcher grid cannot preserve the shipped panel, whose cards
 * were weighted rather than counted, while 48 columns land every
 * shipped seam within about a percentage point and still give a finger
 * a snap it can feel. Nothing here knows about Compose, pixels or
 * storage, so every collision rule is unit tested without a phone.
 *
 * Tiles are instances, not slots. A prebuilt card, an action the user
 * labelled, a stat, a note, a PC app and a PC command are all one
 * [PanelTile] with a stable instance id, a kind, a small validated
 * config and a rectangle.
 * That is what lets Controls stop being exactly eight, lets two ping
 * tiles sit on one page, and keeps the editor one mechanism instead of
 * three. No kind belongs to a page and no kind is used up by being
 * placed: any card or tile may sit on any page as many times as the
 * grid has room for, each instance with its own id and config. The
 * page a layout is on is therefore not a validation input at all.
 */

const val LAYOUT_COLUMNS = 48
const val LAYOUT_ROWS = 24
const val LAYOUT_VERSION = 1

/**
 * A safety bound on a stored or synced page, never a placement limit
 * anyone can reach: every kind is at least 8 by 8 cells, so the
 * 48 by 24 grid holds at most eighteen tiles however they are packed
 * (1152 cells, at least 64 each), and this sits well above that.
 */
const val MAX_TILES_PER_PAGE = 32
const val MAX_TILE_LABEL_LENGTH = 24
const val MAX_NOTE_LENGTH = 140
const val MAX_PC_APP_LABEL_LENGTH = 40
const val MAX_COMMAND_LABEL_LENGTH = 40
const val MAX_COMMAND_DETAIL_LENGTH = 48
const val MAX_TITLE_OVERRIDE_LENGTH = 32
const val MAX_SUBTITLE_OVERRIDE_LENGTH = 48
const val MAX_SHORTCUT_LABEL_LENGTH = 24

/** One rectangle on the grid, in cells. */
data class GridRect(val column: Int, val row: Int, val width: Int, val height: Int) {
    val right: Int get() = column + width
    val bottom: Int get() = row + height

    /** Edge contact is not overlap; tiled cards share every seam. */
    fun overlaps(other: GridRect): Boolean =
        column < other.right && right > other.column &&
            row < other.bottom && bottom > other.row

    fun insideGrid(): Boolean =
        column >= 0 && row >= 0 && width > 0 && height > 0 &&
            right <= LAYOUT_COLUMNS && bottom <= LAYOUT_ROWS
}

/** The smallest and largest a kind of tile may be, in cells. */
data class TileLimits(
    val minWidth: Int,
    val minHeight: Int,
    val maxWidth: Int,
    val maxHeight: Int,
) {
    fun allows(rect: GridRect): Boolean =
        rect.width in minWidth..maxWidth && rect.height in minHeight..maxHeight
}

enum class TileKind {
    CLOCK, CPU, MEMORY, NETWORK, MEDIA, SHORTCUTS, VOLUME,
    CPU_HISTORY, SYSTEM_MEMORY, STORAGE, SYSTEM_NETWORK, PROCESSES,
    GPU, APP_VOLUME,
    ACTION, STAT, NOTE, PC_APP, COMMAND,
    BRIGHTNESS, TASKBAR_APP, WINDOWS_CONTROL, BRIGHTNESS_MIXER,
}

/** Which way a slider tile's sliders run (v0.7.8). */
enum class SliderOrientation { HORIZONTAL, VERTICAL }

/** The only kinds that may carry a slider orientation. */
val SLIDER_TILE_KINDS = setOf(
    TileKind.VOLUME, TileKind.APP_VOLUME,
    TileKind.BRIGHTNESS, TileKind.BRIGHTNESS_MIXER,
)

/**
 * A slider kind's shipped orientation, or null for a kind with no
 * slider tile of its own. Media seek is part of the media card, not
 * a slider tile, so it is deliberately not here. An absent stored
 * orientation means this, so old layouts draw exactly as they did.
 */
fun defaultSliderOrientation(kind: TileKind): SliderOrientation? = when (kind) {
    TileKind.VOLUME, TileKind.BRIGHTNESS -> SliderOrientation.HORIZONTAL
    TileKind.APP_VOLUME, TileKind.BRIGHTNESS_MIXER -> SliderOrientation.VERTICAL
    else -> null
}

/** The orientation a tile really draws: its choice, else the shipped one. */
fun effectiveSliderOrientation(
    kind: TileKind,
    chosen: SliderOrientation?,
): SliderOrientation? =
    chosen?.takeIf { kind in SLIDER_TILE_KINDS } ?: defaultSliderOrientation(kind)

/** What a stat tile may show. Every one is a number the panel really has. */
enum class StatMetric { CPU, GPU, MEMORY, NETWORK, PING, BATTERY, UPTIME, DRIVE }

enum class StatStyle { NUMBER, METER, GRAPH }

/**
 * A tile's configuration, one flat shape so storage stays one codec.
 * Only the fields its kind uses are set, and [validTile] is the boundary
 * that says so: a stored layout from another version, or a hand-edited
 * one, can never put a command, a path or an unknown action on screen.
 *
 * [appId] is an opaque id the PC issued and [appLabel] the label chosen
 * there. The phone never learns a path, in storage or anywhere else.
 * [commandId] is the same idea for a command set up on the PC — a
 * built-in Windows shortcut or a custom hotkey stored agent-side —
 * with only its [commandLabel] and a display [commandDetail] such as
 * "Win+Shift+S" beside it. No shell text, path, argument or key
 * sequence the phone could send has a field here; a tap names the
 * opaque id and nothing else.
 */
data class TileConfig(
    val actionId: String? = null,
    val label: String? = null,
    /** A drawn-icon name, or null for the action's own drawing. */
    val icon: String? = null,
    /**
     * A phone-picked logo for a launch tile, as an opaque id only
     * (see [isTileLogoId]). The image lives in the app's private
     * storage under a name derived from this id; no file name, path
     * or content URI is ever stored in a layout.
     */
    val logoId: String? = null,
    val stat: StatMetric? = null,
    val style: StatStyle? = null,
    /** The drive name the PC reported, for a drive stat. */
    val drive: String? = null,
    val note: String? = null,
    val appId: String? = null,
    val appLabel: String? = null,
    /** A PC-set-up command, by opaque id, with its PC label and detail. */
    val commandId: String? = null,
    val commandLabel: String? = null,
    val commandDetail: String? = null,
    /** The Shortcuts card's four fixed actions, in the user's order. */
    val shortcutIds: List<String> = emptyList(),
    /**
     * Text the user renamed in the PC editor, on any tile. A title
     * override wins over every default name — a prebuilt card's label,
     * an action's [label] or catalogue title, a PC app's current PC
     * label and [appLabel], a command's [commandLabel], a stat's
     * metric name, "Note" — because it
     * is the last, most deliberate name the tile was given. A subtitle
     * override replaces the card's secondary detail line, or stands as
     * one small line on a card that had none; which line that is, card
     * by card, is documented where the cards are drawn (ui/Pages.kt,
     * ui/PanelGrid.kt). Live measured values, the time, a song and its
     * artist, process and drive names and percentages, and an honest
     * unavailable or removed state are never overridden: renamed text
     * must not be able to pass itself off as a measurement.
     */
    val titleOverride: String? = null,
    val subtitleOverride: String? = null,
    /**
     * The Shortcuts card's button names, at most four, in button order;
     * a blank entry keeps that button's default. Only the Shortcuts
     * card carries them.
     */
    val shortcutLabels: List<String> = emptyList(),
    /**
     * This instance's own colours, each a plain "#RRGGBB" or null for
     * the deck theme's. An invalid stored colour is dropped to the
     * deck theme by [validTile], never the page. A chosen text colour
     * that cannot be read on the chosen background is replaced at
     * draw time only (util/Customization.kt), so the stored choice
     * survives a later background change.
     */
    val themeAccent: String? = null,
    val themeBackground: String? = null,
    val themeText: String? = null,
    /**
     * Whether external icons (a picked logo, the PC's extracted icon)
     * wear the accent duotone. True unless the user asked for the
     * original colours; meaningful only where an icon exists, but it
     * may ride any tile so both editors store one shape.
     */
    val iconThemed: Boolean = true,
    /**
     * The Shortcuts card's per-button logo ids, at most four, in button
     * order; a blank entry keeps that button drawn. Only the Shortcuts
     * card carries them.
     */
    val shortcutLogoIds: List<String> = emptyList(),
    /** v0.7.5: a brightness tile's optional display, opaque id + label. */
    val displayId: String? = null,
    val displayLabel: String? = null,
    /** A pinned taskbar app, by opaque id, with its PC label. */
    val taskbarId: String? = null,
    val taskbarLabel: String? = null,
    /** One of the nine fixed Windows control ids. */
    val controlId: String? = null,
    /**
     * v0.7.8: this slider tile's orientation, or null for the
     * kind's shipped one. Valid only for [SLIDER_TILE_KINDS];
     * validation drops it from every other kind.
     */
    val sliderOrientation: SliderOrientation? = null,
    /** Where this instance's elements sit, away from their defaults. */
    val elementOffsets: List<ElementOffset> = emptyList(),
)

/**
 * One element moved or resized from its default, in permille of the
 * tile's width and height, so the same arrangement survives a resize
 * and a different phone. [id] is one of the kind's elements
 * ([tileElementIds]); x and y stay inside -900..900, [scaleX] and
 * [scaleY] are the legacy permille of the element's own size
 * (1000 = default, 400..3000), and [widthCellsCenti] and
 * [heightCellsCenti] are v0.7.8's absolute outer size in hundredths
 * of a cell of the same 48 by 24 page grid, both or neither. When
 * the cells are present they win over the legacy scales, so the same
 * typed size is the same visual size in any tile; when they are
 * absent the legacy scales are honoured exactly, so an older layout
 * is visually unchanged. An entry is stored only when the offset is
 * nonzero, a scale is not the default, or an absolute size is set.
 * Uneven sizes may distort text; that is the user's choice, made
 * with the corner handle or the size fields.
 */
data class ElementOffset(
    val id: String,
    val x: Int,
    val y: Int,
    val scaleX: Int = DEFAULT_ELEMENT_SCALE,
    val scaleY: Int = DEFAULT_ELEMENT_SCALE,
    /** Absolute outer width in hundredths of a grid cell, with the height. */
    val widthCellsCenti: Int? = null,
    val heightCellsCenti: Int? = null,
)

const val MAX_ELEMENT_OFFSET_PERMILLE = 900
const val MAX_ELEMENT_OFFSETS = 24
const val DEFAULT_ELEMENT_SCALE = 1000
const val MIN_ELEMENT_SCALE = 400
const val MAX_ELEMENT_SCALE = 3000

/** Absolute element bounds: 0.10..48.00 cells wide, 0.10..24.00 high. */
const val MIN_ELEMENT_CELLS_CENTI = 10
const val MAX_ELEMENT_WIDTH_CELLS_CENTI = LAYOUT_COLUMNS * 100
const val MAX_ELEMENT_HEIGHT_CELLS_CENTI = LAYOUT_ROWS * 100

/** Both absolute fields inside their bounds, or neither of them. */
fun hasValidElementCells(offset: ElementOffset): Boolean {
    val width = offset.widthCellsCenti
    val height = offset.heightCellsCenti
    return if (width == null || height == null) {
        width == null && height == null
    } else {
        width in MIN_ELEMENT_CELLS_CENTI..MAX_ELEMENT_WIDTH_CELLS_CENTI &&
            height in MIN_ELEMENT_CELLS_CENTI..MAX_ELEMENT_HEIGHT_CELLS_CENTI
    }
}

/** Every element id any kind may carry, the shared contract's whole set. */
val TILE_ELEMENT_IDS: List<String> =
    TileKind.entries.flatMap { tileElementIds(it) }.distinct()

/**
 * The elements one kind is drawn from, identical on the PC (v0.7.5,
 * ungrouped). The tile editor drags and resizes exactly these, the
 * panel transforms exactly these, and an offset naming anything else
 * is dropped rather than stored. Rows and channels are by visible
 * slot, so dynamic content flows through the slot it lands in.
 * Honest remainder: inside a row its name and numbers, inside a
 * fader its label, track and mute, a note's lines and a graph's own
 * drawing stay together — they are one reading, not loose parts.
 */
fun tileElementIds(kind: TileKind): List<String> = when (kind) {
    TileKind.CLOCK -> listOf("title", "value", "date", "detail", "ci")
    TileKind.CPU -> listOf("title", "value", "temperature", "graph", "detail")
    TileKind.MEMORY -> listOf("title", "value", "bar", "detail", "extra")
    TileKind.NETWORK -> listOf("title", "ping", "graph", "down", "up", "detail")
    TileKind.MEDIA -> listOf(
        "title", "artwork", "track", "artist", "subtitle", "progress",
        "previous", "play", "next", "switch",
    )
    TileKind.SHORTCUTS -> listOf(
        "title", "subtitle", "button1", "button2", "button3", "button4",
    )
    TileKind.VOLUME -> listOf(
        "title", "value", "mute", "detail", "slider", "output", "input",
    )
    TileKind.CPU_HISTORY -> listOf("title", "value", "temperature", "graph")
    TileKind.SYSTEM_MEMORY -> listOf("title", "value", "bar", "detail", "extra")
    TileKind.STORAGE -> listOf(
        "title", "subtitle", "row1", "row2", "row3", "row4", "more",
    )
    TileKind.SYSTEM_NETWORK -> listOf("title", "ping", "value", "graph", "detail")
    TileKind.PROCESSES -> listOf(
        "title", "subtitle", "sort",
        "row1", "row2", "row3", "row4", "row5", "row6",
    )
    TileKind.GPU -> listOf(
        "title", "value", "temperature", "graph", "bar", "barValue", "detail",
    )
    TileKind.APP_VOLUME -> listOf("title", "master") +
        (1..9).map { "channel$it" } + "paging"
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND,
    TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
    -> listOf("icon", "title", "subtitle")
    // Graph and bar are each rendered only in that style.
    TileKind.STAT -> listOf("title", "value", "graph", "bar", "detail")
    TileKind.NOTE -> listOf("title", "body")
    TileKind.BRIGHTNESS -> listOf("title", "value", "slider", "detail", "selector")
    TileKind.BRIGHTNESS_MIXER -> listOf("title") +
        (1..8).map { "display$it" } + listOf("paging", "detail")
}

/** Pre-v0.7.5 grouped ids and the individuals each one expands to. */
fun legacyElementGroups(kind: TileKind): Map<String, List<String>> = when (kind) {
    TileKind.MEDIA -> mapOf(
        "body" to listOf("track", "artist", "subtitle"),
        "controls" to listOf("previous", "play", "next"),
    )
    TileKind.SHORTCUTS -> mapOf(
        "controls" to listOf("button1", "button2", "button3", "button4"),
    )
    TileKind.VOLUME -> mapOf("controls" to listOf("slider"))
    TileKind.STORAGE -> mapOf(
        "list" to listOf("row1", "row2", "row3", "row4", "more"),
    )
    TileKind.PROCESSES -> mapOf(
        "controls" to listOf("sort"),
        "list" to listOf("row1", "row2", "row3", "row4", "row5", "row6"),
    )
    TileKind.APP_VOLUME -> mapOf(
        "controls" to listOf("master"),
        "list" to (1..9).map { "channel$it" } + "paging",
    )
    else -> emptyMap()
}

/**
 * Stored element transforms made safe for [kind]: at most
 * [MAX_ELEMENT_OFFSETS] entries are even read, the first valid entry
 * for an element wins, an element the kind does not have, a duplicate,
 * an out-of-range offset or scale are dropped, and a wholly default
 * entry is never stored. A legacy grouped entry, when none of its
 * individuals is stored, expands its x/y (never a scale) to them, so
 * an arrangement made before v0.7.5 keeps its place.
 */
fun cleanElementOffsets(kind: TileKind, raw: List<ElementOffset>): List<ElementOffset> {
    val known = tileElementIds(kind)
    val legacy = legacyElementGroups(kind)
    val first = LinkedHashMap<String, ElementOffset>()
    raw.take(MAX_ELEMENT_OFFSETS).forEach { offset ->
        if ((offset.id in known || offset.id in legacy) &&
            offset.x in -MAX_ELEMENT_OFFSET_PERMILLE..MAX_ELEMENT_OFFSET_PERMILLE &&
            offset.y in -MAX_ELEMENT_OFFSET_PERMILLE..MAX_ELEMENT_OFFSET_PERMILLE &&
            offset.scaleX in MIN_ELEMENT_SCALE..MAX_ELEMENT_SCALE &&
            offset.scaleY in MIN_ELEMENT_SCALE..MAX_ELEMENT_SCALE &&
            hasValidElementCells(offset) &&
            offset.id !in first
        ) {
            first[offset.id] = offset
        }
    }
    val kept = mutableListOf<ElementOffset>()
    fun keep(offset: ElementOffset) {
        if ((offset.x != 0 || offset.y != 0 ||
                offset.scaleX != DEFAULT_ELEMENT_SCALE ||
                offset.scaleY != DEFAULT_ELEMENT_SCALE ||
                offset.widthCellsCenti != null) &&
            kept.none { it.id == offset.id }
        ) {
            kept += offset
        }
    }
    first.values.filter { it.id in known }.forEach(::keep)
    legacy.forEach { (group, individuals) ->
        val stored = first[group]
        if (stored != null && individuals.none { it in first }) {
            individuals.forEach { keep(ElementOffset(it, stored.x, stored.y)) }
        }
    }
    return kept.take(MAX_ELEMENT_OFFSETS)
}

/**
 * A corner-handle drag in the contract's terms: the corner moved
 * [dxPx]/[dyPx] tile pixels from where the drag began, so each scale
 * grows by that share of the element's unscaled size, held to
 * 400..3000 permille. The offset itself never moves while resizing.
 */
fun resizedElementOffset(
    start: ElementOffset,
    dxPx: Float,
    dyPx: Float,
    elementWidthPx: Float,
    elementHeightPx: Float,
): ElementOffset {
    fun axis(scale: Int, delta: Float, size: Float): Int =
        if (size <= 0f) {
            scale
        } else {
            (scale + delta / size * 1000f).toInt()
                .coerceIn(MIN_ELEMENT_SCALE, MAX_ELEMENT_SCALE)
        }
    return start.copy(
        scaleX = axis(start.scaleX, dxPx, elementWidthPx),
        scaleY = axis(start.scaleY, dyPx, elementHeightPx),
        widthCellsCenti = null,
        heightCellsCenti = null,
    )
}

/**
 * A dragged element held where it can still be found: inside the
 * contract's permille bounds, and — from the element's measured
 * default place and size, in pixels — with at least [minVisiblePx] of
 * it inside the tile on each axis, so no drag can lose an element
 * behind the card's clip. Reset is still one tap away in the editor;
 * this is what makes it a choice rather than a rescue.
 */
fun clampElementOffset(
    id: String,
    xPermille: Int,
    yPermille: Int,
    tileWidthPx: Float,
    tileHeightPx: Float,
    defaultLeftPx: Float,
    defaultTopPx: Float,
    elementWidthPx: Float,
    elementHeightPx: Float,
    minVisiblePx: Float,
    scaleX: Int = DEFAULT_ELEMENT_SCALE,
    scaleY: Int = DEFAULT_ELEMENT_SCALE,
    widthCellsCenti: Int? = null,
    heightCellsCenti: Int? = null,
): ElementOffset {
    fun axis(
        wanted: Int,
        tilePx: Float,
        defaultPx: Float,
        elementPx: Float,
    ): Int {
        val bounded = wanted.coerceIn(
            -MAX_ELEMENT_OFFSET_PERMILLE,
            MAX_ELEMENT_OFFSET_PERMILLE,
        )
        if (tilePx <= 0f || elementPx <= 0f) return bounded
        val visible = minOf(minVisiblePx, elementPx, tilePx)
        // The element's left edge may go as far as visible short of
        // either tile edge, and no further.
        val lowPx = visible - elementPx - defaultPx
        val highPx = tilePx - visible - defaultPx
        val wantedPx = bounded / 1000f * tilePx
        val clampedPx = if (lowPx <= highPx) wantedPx.coerceIn(lowPx, highPx) else wantedPx
        return (clampedPx / tilePx * 1000f).toInt().coerceIn(
            -MAX_ELEMENT_OFFSET_PERMILLE,
            MAX_ELEMENT_OFFSET_PERMILLE,
        )
    }
    return ElementOffset(
        id,
        axis(xPermille, tileWidthPx, defaultLeftPx, elementWidthPx),
        axis(yPermille, tileHeightPx, defaultTopPx, elementHeightPx),
        scaleX.coerceIn(MIN_ELEMENT_SCALE, MAX_ELEMENT_SCALE),
        scaleY.coerceIn(MIN_ELEMENT_SCALE, MAX_ELEMENT_SCALE),
        widthCellsCenti,
        heightCellsCenti,
    )
}

/** A tile colour in the one stored spelling, or null for anything else. */
fun cleanTileColour(raw: String?): String? {
    val text = raw ?: return null
    if (text.length != 7 || !text.startsWith("#")) return null
    val digits = text.drop(1)
    if (digits.any { it !in '0'..'9' && it !in 'a'..'f' && it !in 'A'..'F' }) return null
    return "#" + digits.uppercase()
}

/**
 * Shortcut button logos made safe, mirroring the button names: at most
 * four, an entry that is not a logo id blanked to the drawing, and
 * trailing blanks dropped.
 */
fun cleanShortcutLogoIds(raw: List<String>): List<String> =
    raw.take(HOME_SHORTCUT_COUNT)
        .map { if (isTileLogoId(it)) it else "" }
        .dropLastWhile { it.isEmpty() }

data class PanelTile(
    val id: String,
    val kind: TileKind,
    val rect: GridRect,
    val config: TileConfig = TileConfig(),
)

data class PageLayout(val tiles: List<PanelTile>) {
    fun tile(id: String): PanelTile? = tiles.firstOrNull { it.id == id }
}

/** One user page past the core three (v0.7.5), by stable id. */
data class ExtraPage(val id: String, val name: String, val layout: PageLayout)

const val MAX_EXTRA_PAGES = 8
const val MAX_PAGES = 8
const val MAX_PAGE_NAME_LENGTH = 24

private val EXTRA_PAGE_ID = Regex("^page-[a-z0-9]{8,24}$")

fun isExtraPageId(raw: String?): Boolean = raw != null && EXTRA_PAGE_ID.matches(raw)

/** Page keys on the wire and in the editors: core names, then extra ids. */
val CORE_PAGE_KEYS = listOf("system", "home", "controls")

fun PanelPage.key(): String = name.lowercase()

data class PanelLayouts(
    val system: PageLayout,
    val home: PageLayout,
    val controls: PageLayout,
    /** Extra pages in swipe order after the visible core pages. */
    val extraPages: List<ExtraPage> = emptyList(),
    /** Core keys the user deleted; their stored tiles are cleared. */
    val deletedCorePages: Set<String> = emptySet(),
    /** Custom core names by core key; absent is the shipped name. */
    val corePageNames: Map<String, String> = emptyMap(),
) {
    fun page(page: PanelPage): PageLayout = when (page) {
        PanelPage.SYSTEM -> system
        PanelPage.HOME -> home
        PanelPage.CONTROLS -> controls
    }

    fun withPage(page: PanelPage, layout: PageLayout): PanelLayouts = when (page) {
        PanelPage.SYSTEM -> copy(system = layout)
        PanelPage.HOME -> copy(home = layout)
        PanelPage.CONTROLS -> copy(controls = layout)
    }

    /** Every visible page key in panel order; deleted core pages never show. */
    fun pageKeys(): List<String> =
        CORE_PAGE_KEYS.filter { it !in deletedCorePages } + extraPages.map { it.id }

    fun layoutForKey(key: String): PageLayout? = when {
        key in deletedCorePages -> null
        key == "system" -> system
        key == "home" -> home
        key == "controls" -> controls
        else -> extraPages.firstOrNull { it.id == key }?.layout
    }

    /** [key]'s layout, or the first visible page's when it is gone. */
    fun layoutOrFirst(key: String): PageLayout =
        layoutForKey(key) ?: pageKeys().firstOrNull()?.let(::layoutForKey)
            ?: PageLayout(emptyList())

    fun withLayoutKey(key: String, layout: PageLayout): PanelLayouts = when {
        key in deletedCorePages -> this
        key == "system" -> copy(system = layout)
        key == "home" -> copy(home = layout)
        key == "controls" -> copy(controls = layout)
        else -> copy(
            extraPages = extraPages.map {
                if (it.id == key) it.copy(layout = layout) else it
            },
        )
    }

    fun pageName(key: String): String = corePageNames[key] ?: when (key) {
        "system" -> "System"
        "home" -> "Home"
        "controls" -> "Controls"
        else -> extraPages.firstOrNull { it.id == key }?.name ?: "Page"
    }
}

/**
 * The page structure whole, or null: deleted core keys and custom
 * core names name only core pages, names follow the extra-page rules,
 * extras are valid, and 1..[MAX_PAGES] pages are visible (extras at
 * most [MAX_EXTRA_PAGES]; the total cap governs). A deleted core
 * page's tiles are cleared here, so no reader can resurrect them.
 */
fun validPageStructure(layouts: PanelLayouts): PanelLayouts? {
    if (!CORE_PAGE_KEYS.containsAll(layouts.deletedCorePages)) return null
    if (!CORE_PAGE_KEYS.containsAll(layouts.corePageNames.keys)) return null
    val names = layouts.corePageNames.mapValues { (_, name) ->
        cleanTileText(name, MAX_PAGE_NAME_LENGTH) ?: return null
    }
    val extras = validExtraPages(layouts.extraPages) ?: return null
    val visible = CORE_PAGE_KEYS.size - layouts.deletedCorePages.size + extras.size
    if (visible !in 1..MAX_PAGES) return null
    var result = layouts.copy(extraPages = extras, corePageNames = names)
    layouts.deletedCorePages.forEach { key ->
        result = when (key) {
            "system" -> result.copy(system = PageLayout(emptyList()))
            "home" -> result.copy(home = PageLayout(emptyList()))
            else -> result.copy(controls = PageLayout(emptyList()))
        }
    }
    return result
}

/** Extra pages made safe whole, or null: bounded, unique valid ids. */
fun validExtraPages(raw: List<ExtraPage>): List<ExtraPage>? {
    if (raw.size > MAX_EXTRA_PAGES) return null
    if (raw.map { it.id }.toSet().size != raw.size) return null
    return raw.map { page ->
        if (!isExtraPageId(page.id)) return null
        val name = cleanTileText(page.name, MAX_PAGE_NAME_LENGTH) ?: return null
        val layout = validPageLayout(page.layout.tiles) ?: return null
        ExtraPage(page.id, name, layout)
    }
}

/** A new empty extra page, or these layouts when full or unusable. */
fun addExtraPage(layouts: PanelLayouts, id: String, name: String): PanelLayouts {
    val clean = cleanTileText(name, MAX_PAGE_NAME_LENGTH) ?: return layouts
    if (!isExtraPageId(id) || layouts.pageKeys().size >= MAX_PAGES ||
        layouts.extraPages.size >= MAX_EXTRA_PAGES ||
        layouts.extraPages.any { it.id == id }
    ) {
        return layouts
    }
    return layouts.copy(
        extraPages = layouts.extraPages + ExtraPage(id, clean, PageLayout(emptyList())),
    )
}

fun renameExtraPage(layouts: PanelLayouts, id: String, name: String): PanelLayouts {
    val clean = cleanTileText(name, MAX_PAGE_NAME_LENGTH) ?: return layouts
    return layouts.copy(
        extraPages = layouts.extraPages.map {
            if (it.id == id) it.copy(name = clean) else it
        },
    )
}

/** Only an extra id goes here, and never the last visible page. */
fun deleteExtraPage(layouts: PanelLayouts, id: String): PanelLayouts =
    if (layouts.pageKeys().size <= 1) {
        layouts
    } else {
        layouts.copy(extraPages = layouts.extraPages.filter { it.id != id })
    }

/** Any visible page renamed; core names ride [PanelLayouts.corePageNames]. */
fun renamePage(layouts: PanelLayouts, key: String, name: String): PanelLayouts {
    val clean = cleanTileText(name, MAX_PAGE_NAME_LENGTH) ?: return layouts
    if (key !in layouts.pageKeys()) return layouts
    return if (key in CORE_PAGE_KEYS) {
        layouts.copy(corePageNames = layouts.corePageNames + (key to clean))
    } else {
        renameExtraPage(layouts, key, clean)
    }
}

/**
 * Any visible page deleted, minimum one: an extra is removed, a core
 * page has its tiles cleared and is marked deleted (the pages object
 * stays for migration). Callers confirm first; editor undo restores
 * the draft whole.
 */
fun deletePage(layouts: PanelLayouts, key: String): PanelLayouts {
    if (key !in layouts.pageKeys() || layouts.pageKeys().size <= 1) return layouts
    if (key !in CORE_PAGE_KEYS) return deleteExtraPage(layouts, key)
    val marked = layouts.copy(deletedCorePages = layouts.deletedCorePages + key)
    return validPageStructure(marked) ?: layouts
}

/** One extra page moved one place among the extras, or unchanged. */
fun moveExtraPage(layouts: PanelLayouts, id: String, delta: Int): PanelLayouts {
    val pages = layouts.extraPages.toMutableList()
    val from = pages.indexOfFirst { it.id == id }
    val to = from + delta
    if (from < 0 || to !in pages.indices) return layouts
    pages.add(to, pages.removeAt(from))
    return layouts.copy(extraPages = pages)
}

/**
 * Where the panel opens: the named extra page when it still exists,
 * otherwise the core start page — a deleted start page falls back,
 * never to a blank or a crash.
 */
fun startPageIndex(layouts: PanelLayouts, core: PanelPage, startPageId: String?): Int {
    val keys = layouts.pageKeys()
    val extra = startPageId?.takeIf(::isExtraPageId)?.let { keys.indexOf(it) } ?: -1
    if (extra >= 0) return extra
    val coreIndex = keys.indexOf(core.key())
    return if (coreIndex >= 0) coreIndex else 0
}

/** Every phone-picked logo a saved layout names, page by page. */
fun PanelLayouts.tileLogoIds(): Set<String> =
    pageKeys().mapNotNull(::layoutForKey)
        .flatMap { it.tiles }
        .flatMap { tile ->
            listOfNotNull(tile.config.logoId) +
                tile.config.shortcutLogoIds.filter { it.isNotEmpty() }
        }
        .toSet()

/**
 * Every built-in card, in kind order, offered whole on every page.
 * A card already on the page — once or five times — stays in the
 * catalogue, because placing it again is exactly as welcome; only
 * the room left on the grid can say no. The C# editor mirrors this
 * catalogue and its labels, so both editors offer the same cards in
 * the same order under the same names.
 */
val BUILT_IN_TILE_KINDS = listOf(
    TileKind.CLOCK, TileKind.CPU, TileKind.MEMORY, TileKind.NETWORK,
    TileKind.MEDIA, TileKind.SHORTCUTS, TileKind.VOLUME,
    TileKind.CPU_HISTORY, TileKind.SYSTEM_MEMORY, TileKind.STORAGE,
    TileKind.SYSTEM_NETWORK, TileKind.PROCESSES,
    TileKind.GPU, TileKind.APP_VOLUME, TileKind.BRIGHTNESS,
    TileKind.BRIGHTNESS_MIXER,
)

val CUSTOM_TILE_KINDS = listOf(
    TileKind.ACTION, TileKind.STAT, TileKind.NOTE, TileKind.PC_APP, TileKind.COMMAND,
    TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
)

/**
 * Drawn icons a custom action or command may wear; names, so this file
 * stays pure. The command drawings — camera, record, keyboard,
 * clipboard, desktop and search — are generic line icons in
 * ui/Icons.kt, never a product's logo.
 */
val TILE_ICON_NAMES = listOf(
    "BROWSER", "CODE", "FOLDER", "FILM", "IMAGE", "NOTE", "CALCULATOR",
    "ACTIVITY", "GEAR", "MUSIC", "LOCK", "MOON", "DISPLAY_OFF", "SPEAKER",
    "CAMERA", "RECORD", "KEYBOARD", "CLIPBOARD", "DESKTOP", "SEARCH",
)

/**
 * The minimums each kind shipped with, and no maximum of its own: the
 * 48 by 24 grid is the only cap, so any tile may take a whole page and
 * its content scales to the room (ui/PanelGrid.kt). The minimum is what
 * keeps a card honest — below it its important lines could not fit.
 */
fun tileLimits(kind: TileKind): TileLimits {
    val (minWidth, minHeight) = when (kind) {
        TileKind.CLOCK -> 10 to 8
        TileKind.CPU -> 8 to 8
        TileKind.MEMORY -> 8 to 8
        TileKind.NETWORK -> 9 to 8
        TileKind.MEDIA -> 19 to 10
        TileKind.SHORTCUTS -> 10 to 10
        TileKind.VOLUME -> 10 to 9
        TileKind.CPU_HISTORY -> 16 to 8
        TileKind.SYSTEM_MEMORY -> 10 to 8
        TileKind.STORAGE -> 13 to 9
        TileKind.SYSTEM_NETWORK -> 10 to 8
        TileKind.PROCESSES -> 13 to 9
        TileKind.GPU -> 10 to 8
        TileKind.APP_VOLUME -> 14 to 10
        TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND,
        TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
        -> 8 to 8
        TileKind.BRIGHTNESS -> 10 to 8
        TileKind.BRIGHTNESS_MIXER -> 14 to 10
        TileKind.STAT -> 8 to 8
        TileKind.NOTE -> 8 to 8
    }
    return TileLimits(minWidth, minHeight, LAYOUT_COLUMNS, LAYOUT_ROWS)
}

/** The size a tile asks for first when it is added. */
fun defaultTileSize(kind: TileKind): Pair<Int, Int> = when (kind) {
    TileKind.CLOCK -> 14 to 13
    TileKind.CPU, TileKind.MEMORY -> 11 to 13
    TileKind.NETWORK -> 12 to 13
    TileKind.MEDIA -> 25 to 11
    TileKind.SHORTCUTS -> 11 to 11
    TileKind.VOLUME -> 12 to 11
    TileKind.CPU_HISTORY -> 32 to 13
    TileKind.SYSTEM_MEMORY, TileKind.PROCESSES -> 16 to 11
    TileKind.STORAGE -> 18 to 11
    TileKind.SYSTEM_NETWORK -> 14 to 11
    TileKind.GPU -> 16 to 11
    TileKind.APP_VOLUME -> 20 to 13
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND,
    TileKind.TASKBAR_APP, TileKind.WINDOWS_CONTROL,
    -> 12 to 12
    TileKind.BRIGHTNESS -> 16 to 11
    TileKind.BRIGHTNESS_MIXER -> 20 to 13
    TileKind.STAT -> 11 to 11
    TileKind.NOTE -> 12 to 11
}

/** A tile's name in the editor, the add sheet and a screen reader. */
fun tileTitle(tile: PanelTile): String = tile.config.titleOverride ?: when (tile.kind) {
    TileKind.ACTION -> tile.config.label
        ?: Actions.catalogue.firstOrNull { it.id == tile.config.actionId }?.title
        ?: "Action"
    TileKind.STAT -> statLabel(tile.config.stat, tile.config.drive)
    TileKind.NOTE -> "Note"
    TileKind.PC_APP -> tile.config.appLabel ?: "PC app"
    TileKind.COMMAND -> tile.config.commandLabel ?: "Command"
    TileKind.TASKBAR_APP -> tile.config.taskbarLabel ?: "Taskbar app"
    TileKind.WINDOWS_CONTROL ->
        WindowsControls.byId(tile.config.controlId)?.title ?: "Windows control"
    else -> prebuiltLabel(tile.kind)
}

fun prebuiltLabel(kind: TileKind): String = when (kind) {
    TileKind.CLOCK -> "Clock"
    TileKind.CPU -> "CPU"
    TileKind.MEMORY, TileKind.SYSTEM_MEMORY -> "Memory"
    TileKind.NETWORK, TileKind.SYSTEM_NETWORK -> "Network"
    TileKind.MEDIA -> "Now playing"
    TileKind.SHORTCUTS -> "Shortcuts"
    TileKind.VOLUME -> "Volume"
    TileKind.CPU_HISTORY -> "CPU"
    TileKind.STORAGE -> "Storage"
    TileKind.PROCESSES -> "Top processes"
    TileKind.GPU -> "GPU"
    TileKind.APP_VOLUME -> "App volume"
    TileKind.ACTION -> "Action"
    TileKind.STAT -> "Stat"
    TileKind.NOTE -> "Note"
    TileKind.PC_APP -> "PC app"
    TileKind.COMMAND -> "Command"
    TileKind.BRIGHTNESS -> "Brightness"
    TileKind.BRIGHTNESS_MIXER -> "Brightness mixer"
    TileKind.TASKBAR_APP -> "Taskbar app"
    TileKind.WINDOWS_CONTROL -> "Windows control"
}

/**
 * A built-in card's name in the add catalogue only. Memory and
 * Network each shipped in two drawings, one per page, and a catalogue
 * offering both everywhere has to tell them apart; on the panel each
 * card keeps the plain title it always had ([prebuiltLabel]), so
 * choosing the detailed one never renames anything already placed.
 */
fun builtInCatalogueLabel(kind: TileKind): String = when (kind) {
    TileKind.CPU -> "CPU · number + graph"
    TileKind.MEMORY -> "Memory · number + bar"
    TileKind.NETWORK -> "Network · graph"
    TileKind.SHORTCUTS -> "Shortcuts · 4 buttons"
    TileKind.VOLUME -> "Master volume"
    TileKind.CPU_HISTORY -> "CPU · wide preset, same card"
    TileKind.SYSTEM_MEMORY -> "Memory detailed · bar + totals"
    TileKind.STORAGE -> "Storage · drive bars"
    TileKind.SYSTEM_NETWORK -> "Network large · number + graph"
    TileKind.GPU -> "GPU · graph + VRAM bar"
    TileKind.APP_VOLUME -> "App volume · mixer"
    TileKind.BRIGHTNESS -> "Brightness · display slider"
    TileKind.BRIGHTNESS_MIXER -> "Brightness mixer · all displays"
    else -> prebuiltLabel(kind)
}

/**
 * The one-line detail a built-in card is catalogued under, where the
 * shared contract gives it one: the C# library shows it beside the
 * label, and on the phone the GPU card keeps it as its quiet line
 * when the PC names nothing more specific. Null for a card whose
 * label was always the whole catalogue entry.
 */
fun builtInCatalogueDetail(kind: TileKind): String? = when (kind) {
    TileKind.GPU -> "Graphics"
    TileKind.APP_VOLUME -> "Per-app mixer"
    TileKind.BRIGHTNESS_MIXER -> "Per-display mixer"
    else -> null
}

fun statLabel(metric: StatMetric?, drive: String? = null): String = when (metric) {
    StatMetric.CPU -> "CPU"
    StatMetric.GPU -> "GPU"
    StatMetric.MEMORY -> "Memory"
    StatMetric.NETWORK -> "Network"
    StatMetric.PING -> "Ping"
    StatMetric.BATTERY -> "Phone battery"
    StatMetric.UPTIME -> "PC uptime"
    StatMetric.DRIVE -> drive?.takeIf { it.isNotBlank() }?.let { "Drive $it" } ?: "Drive"
    null -> "Stat"
}

/**
 * The styles a metric can honestly wear. A graph needs real history,
 * which the PC sends for CPU, GPU and network download only; a meter
 * needs a real whole, which ping and uptime do not have. Nothing is
 * drawn from numbers nobody measured, and a GPU the PC is not
 * reporting says so in every style.
 */
fun statStyles(metric: StatMetric): List<StatStyle> = when (metric) {
    StatMetric.CPU, StatMetric.GPU ->
        listOf(StatStyle.NUMBER, StatStyle.METER, StatStyle.GRAPH)
    StatMetric.NETWORK -> listOf(StatStyle.NUMBER, StatStyle.GRAPH)
    StatMetric.MEMORY, StatMetric.BATTERY, StatMetric.DRIVE ->
        listOf(StatStyle.NUMBER, StatStyle.METER)
    StatMetric.PING, StatMetric.UPTIME -> listOf(StatStyle.NUMBER)
}

/** Trimmed printable text within [limit], or null when nothing usable is left. */
fun cleanTileText(raw: String?, limit: Int, allowNewlines: Boolean = false): String? {
    val cleaned = raw
        ?.filter { !it.isISOControl() || (allowNewlines && it == '\n') }
        ?.trim()
        ?: return null
    return cleaned.takeIf { it.isNotEmpty() && it.length <= limit }
}

/** An opaque PC app id: exactly what the agent issues, nothing else. */
fun isPcAppId(raw: String?): Boolean =
    raw != null && raw.length == 32 && raw.all { it in '0'..'9' || it in 'a'..'f' }

/**
 * An opaque command id: 32 lowercase hex characters, exactly what the
 * agent issues for a command set up on the PC. A shell line, a path, a
 * hotkey spelled out or an id in any other shape is simply not a
 * command this phone will store or send.
 */
fun isCommandId(raw: String?): Boolean =
    raw != null && raw.length == 32 && raw.all { it in '0'..'9' || it in 'a'..'f' }

/**
 * A phone-picked logo id: 32 lowercase hex characters, the shape the
 * logo store issues and the only shape a private file name is ever
 * derived from. Anything else — a path, a traversal, a name with an
 * extension — is simply not a logo, and the tile keeps its drawn or
 * PC icon instead of losing the whole page.
 */
fun isTileLogoId(raw: String?): Boolean =
    raw != null && raw.length == 32 && raw.all { it in '0'..'9' || it in 'a'..'f' }

/**
 * Shortcut button names made safe: at most four, each bounded printable
 * text, an unusable entry blanked to its default rather than costing
 * the card, and trailing blanks dropped so a layout that renamed
 * nothing stores nothing.
 */
fun cleanShortcutLabels(raw: List<String>): List<String> =
    raw.take(HOME_SHORTCUT_COUNT)
        .map { cleanTileText(it, MAX_SHORTCUT_LABEL_LENGTH).orEmpty() }
        .dropLastWhile { it.isEmpty() }

/**
 * One tile made safe, or null. Every kind may sit on every page, so
 * what is checked is the tile itself: the rectangle must fit the grid
 * and the kind's limits, and the config
 * must be exactly what the kind uses: a fixed catalogue action, a stat
 * style its metric can wear, bounded text, an opaque PC app or command
 * id. Fields another kind owns are dropped, as they always have been,
 * so no other tile can carry command fields and a command tile can
 * carry nothing but its id, label, detail, icon and logo. There is no
 * shape here shell text or a path could arrive in.
 */
fun validTile(tile: PanelTile): PanelTile? {
    if (tile.id.isBlank() || tile.id.length > 64 || tile.id.any { it.isISOControl() }) return null
    if (!tile.rect.insideGrid() || !tileLimits(tile.kind).allows(tile.rect)) return null
    val config = tile.config
    val safe = when (tile.kind) {
        TileKind.ACTION -> {
            val actionId = config.actionId?.takeIf { id ->
                Actions.catalogue.any { it.id == id }
            } ?: return null
            TileConfig(
                actionId = actionId,
                label = config.label?.let {
                    cleanTileText(it, MAX_TILE_LABEL_LENGTH) ?: return null
                },
                icon = config.icon?.takeIf { it in TILE_ICON_NAMES },
                logoId = config.logoId?.takeIf(::isTileLogoId),
            )
        }
        TileKind.STAT -> {
            val metric = config.stat ?: return null
            val style = config.style?.takeIf { it in statStyles(metric) }
                ?: StatStyle.NUMBER
            val drive = if (metric == StatMetric.DRIVE) {
                cleanTileText(config.drive, 16) ?: return null
            } else {
                null
            }
            TileConfig(stat = metric, style = style, drive = drive)
        }
        TileKind.NOTE -> TileConfig(
            note = cleanTileText(config.note, MAX_NOTE_LENGTH, allowNewlines = true)
                ?: return null,
        )
        TileKind.PC_APP -> {
            if (!isPcAppId(config.appId)) return null
            TileConfig(
                appId = config.appId,
                appLabel = cleanTileText(config.appLabel, MAX_PC_APP_LABEL_LENGTH)
                    ?: return null,
                logoId = config.logoId?.takeIf(::isTileLogoId),
            )
        }
        TileKind.COMMAND -> {
            if (!isCommandId(config.commandId)) return null
            TileConfig(
                commandId = config.commandId,
                commandLabel = cleanTileText(config.commandLabel, MAX_COMMAND_LABEL_LENGTH)
                    ?: return null,
                // A detail that is present must be the bounded display
                // text the PC issued, like an action's own label; an
                // unknown icon or logo id is dropped to the drawing.
                commandDetail = config.commandDetail?.let {
                    cleanTileText(it, MAX_COMMAND_DETAIL_LENGTH) ?: return null
                },
                icon = config.icon?.takeIf { it in TILE_ICON_NAMES },
                logoId = config.logoId?.takeIf(::isTileLogoId),
            )
        }
        TileKind.BRIGHTNESS -> {
            // No display named is the first controllable one; an
            // unusable id is dropped to that, never costing the page.
            val displayId = config.displayId?.takeIf(::isPcAppId)
            TileConfig(
                displayId = displayId,
                displayLabel = displayId?.let {
                    cleanTileText(config.displayLabel, MAX_PC_APP_LABEL_LENGTH)
                },
            )
        }
        TileKind.TASKBAR_APP -> {
            if (!isPcAppId(config.taskbarId)) return null
            TileConfig(
                taskbarId = config.taskbarId,
                taskbarLabel = cleanTileText(config.taskbarLabel, MAX_PC_APP_LABEL_LENGTH)
                    ?: return null,
                icon = config.icon?.takeIf { it in TILE_ICON_NAMES },
                logoId = config.logoId?.takeIf(::isTileLogoId),
            )
        }
        TileKind.WINDOWS_CONTROL -> {
            val control = WindowsControls.byId(config.controlId) ?: return null
            TileConfig(
                controlId = control.id,
                icon = config.icon?.takeIf { it in TILE_ICON_NAMES },
                logoId = config.logoId?.takeIf(::isTileLogoId),
            )
        }
        TileKind.SHORTCUTS -> {
            val ids = sanitizeHomeShortcutIds(config.shortcutIds)
            TileConfig(shortcutIds = ids)
        }
        else -> TileConfig()
    }
    // Renamed text rides on any kind, cleaned like a logo id: an
    // over-long or unprintable override is dropped to the default
    // rather than costing the page. Button names belong to the
    // Shortcuts card alone, so no other tile can carry them.
    return tile.copy(
        config = safe.copy(
            titleOverride = cleanTileText(config.titleOverride, MAX_TITLE_OVERRIDE_LENGTH),
            subtitleOverride = cleanTileText(
                config.subtitleOverride,
                MAX_SUBTITLE_OVERRIDE_LENGTH,
            ),
            shortcutLabels = if (tile.kind == TileKind.SHORTCUTS) {
                cleanShortcutLabels(config.shortcutLabels)
            } else {
                emptyList()
            },
            // A tile's own colours, icon treatment and moved elements
            // ride on any kind, each dropped to the deck's or the
            // default place when unusable, never costing the page.
            // Button logos belong to the Shortcuts card alone.
            themeAccent = cleanTileColour(config.themeAccent),
            themeBackground = cleanTileColour(config.themeBackground),
            themeText = cleanTileColour(config.themeText),
            iconThemed = config.iconThemed,
            shortcutLogoIds = if (tile.kind == TileKind.SHORTCUTS) {
                cleanShortcutLogoIds(config.shortcutLogoIds)
            } else {
                emptyList()
            },
            sliderOrientation = config.sliderOrientation
                ?.takeIf { tile.kind in SLIDER_TILE_KINDS },
            elementOffsets = cleanElementOffsets(tile.kind, config.elementOffsets),
        ),
    )
}

/**
 * A whole page made safe, or null: bounded, unique instance ids,
 * every tile valid, no two overlapping. Duplicates of any kind are
 * welcome — two Clocks are two instances with two ids, not a layout
 * to distrust — so the id is the only thing that must be one of one.
 */
fun validPageLayout(tiles: List<PanelTile>): PageLayout? {
    if (tiles.size > MAX_TILES_PER_PAGE) return null
    val safe = tiles.map { validTile(it) ?: return null }
    if (safe.map { it.id }.toSet().size != safe.size) return null
    safe.forEachIndexed { index, tile ->
        if (safe.drop(index + 1).any { it.rect.overlaps(tile.rect) }) return null
    }
    return PageLayout(safe)
}

/**
 * The shipped panel on the grid, with the user's old picker choices
 * migrated in: the eight Controls become eight action tiles in their
 * order, and the four Home shortcuts stay in their card. Seams land
 * within about a percentage point of the weighted rows they replace
 * (System's bottom row gives up a little height); from here the layout
 * is the user's, and the old pickers are gone from Settings.
 */
fun defaultPanelLayouts(
    controlIds: List<String> = Actions.defaultControlIds,
    homeShortcutIds: List<String> = Actions.defaultHomeShortcutIds,
): PanelLayouts = PanelLayouts(
    system = PageLayout(
        listOf(
            PanelTile("system.cpu-history", TileKind.CPU_HISTORY, GridRect(0, 0, 32, 13)),
            PanelTile("system.memory", TileKind.SYSTEM_MEMORY, GridRect(32, 0, 16, 13)),
            PanelTile("system.storage", TileKind.STORAGE, GridRect(0, 13, 18, 11)),
            PanelTile("system.network", TileKind.SYSTEM_NETWORK, GridRect(18, 13, 14, 11)),
            PanelTile("system.processes", TileKind.PROCESSES, GridRect(32, 13, 16, 11)),
        ),
    ),
    home = PageLayout(
        listOf(
            PanelTile("home.clock", TileKind.CLOCK, GridRect(0, 0, 14, 13)),
            PanelTile("home.cpu", TileKind.CPU, GridRect(14, 0, 11, 13)),
            PanelTile("home.memory", TileKind.MEMORY, GridRect(25, 0, 11, 13)),
            PanelTile("home.network", TileKind.NETWORK, GridRect(36, 0, 12, 13)),
            PanelTile("home.media", TileKind.MEDIA, GridRect(0, 13, 25, 11)),
            PanelTile(
                "home.shortcuts",
                TileKind.SHORTCUTS,
                GridRect(25, 13, 11, 11),
                TileConfig(shortcutIds = sanitizeHomeShortcutIds(homeShortcutIds)),
            ),
            PanelTile("home.volume", TileKind.VOLUME, GridRect(36, 13, 12, 11)),
        ),
    ),
    controls = PageLayout(
        sanitizeControlIds(controlIds).mapIndexed { index, actionId ->
            PanelTile(
                id = "controls.$index",
                kind = TileKind.ACTION,
                rect = GridRect((index % 4) * 12, (index / 4) * 12, 12, 12),
                config = TileConfig(actionId = actionId),
            )
        },
    ),
)

/** What a drag would do, decided before anything moves. */
sealed interface MoveResult {
    data class Moved(val layout: PageLayout) : MoveResult

    /**
     * Tiles traded places, each at its own size. [clusterIds] names
     * every tile the dragged one traded with, in reading order — one
     * for an ordinary swap, several when a big tile swapped with a
     * cluster of small ones — and [otherId] stays the first of them,
     * as it always has. [reflowed] is true only for the one bounded
     * exception to "nothing else moves": a contiguous row or column
     * band whose cards between the two shifted to make the trade fit.
     */
    data class Swapped(
        val layout: PageLayout,
        val otherId: String,
        val reflowed: Boolean = false,
        val clusterIds: List<String> = listOf(otherId),
    ) : MoveResult

    data object Invalid : MoveResult
}

/**
 * Move or swap, and a card's shape is its own.
 *
 * Into empty cells is a move. Onto another tile is a swap in which
 * each card keeps exactly its width and height — the shapes visibly
 * trade places, never the contents inside fixed rectangles. The
 * target is the tile the drag covers most, once the cover reaches
 * half of the smaller card, so a wide card can be dropped on a
 * narrow one at the edge (its centre could never get there) and a
 * glancing overlap is still just a snap-back.
 *
 * The search is deliberately small and deterministic. A big card
 * dropped over several smaller ones can trade with the whole
 * cluster ([clusterSwap]): the small cards take its old rectangle,
 * in their own arrangement where that fits, and it takes their
 * place, nobody outside the cluster touched. Otherwise the two
 * cards alone: every placement of the dragged card that lands in
 * the target's old area, and of the target in the dragged card's,
 * that touches nobody else, nearest the area it is trading into
 * (top-left first, then a shared edge or centre, then the centre).
 * Neighbours sharing a row and height, or a column and width, always
 * fit this way, because their combined span does not change. If the two
 * alone cannot — a wide card cannot live in a narrow hole across a
 * full page — the one clean exception is a contiguous band: cards
 * sharing a row and height, or a column and width, with no gaps
 * between the two, trade order and repack in the same span, the
 * cards between keeping their order and sizes.
 *
 * One ordering point, on purpose. A drag the band already handled
 * before cluster swaps existed still reflows: Media dragged across
 * the shipped bottom row covers both Shortcuts and Volume whole, so
 * a cluster tried first would quietly change a trade the editor has
 * always made one way (Volume, then Shortcuts, then Media) into
 * another. So the order is an empty move, then that reflow where
 * the two cards alone could not fit and the band could, then the
 * cluster, then the two cards, then refusal. Anything else is
 * invalid and the tile snaps back with the reason in the hint: no
 * push cascade, no compaction, no resizing in secret, and empty
 * space is preserved.
 */
fun moveTile(layout: PageLayout, id: String, proposed: GridRect): MoveResult {
    val tile = layout.tile(id) ?: return MoveResult.Invalid
    val target = proposed.copy(width = tile.rect.width, height = tile.rect.height)
    if (!target.insideGrid()) return MoveResult.Invalid
    if (target == tile.rect) return MoveResult.Moved(layout)
    val hit = layout.tiles.filter { it.id != id && it.rect.overlaps(target) }
    if (hit.isEmpty()) {
        return MoveResult.Moved(replace(layout, tile.copy(rect = target)))
    }
    // No single target is not the end of it: a glancing cover of one
    // huge neighbour can outscore the small tiles a cluster is made
    // of, so the cluster is asked either way.
    val other = swapTarget(target, hit)
    val two = other?.let { twoCardSwap(layout, tile, it) }
    if (other != null && two == null) {
        bandReflow(layout, tile, other)?.let {
            return MoveResult.Swapped(it, other.id, reflowed = true)
        }
    }
    clusterSwap(layout, tile, target, hit)?.let { (next, clusterIds) ->
        return MoveResult.Swapped(next, clusterIds.first(), clusterIds = clusterIds)
    }
    if (other != null && two != null) {
        return MoveResult.Swapped(two, other.id)
    }
    return MoveResult.Invalid
}

/**
 * One big tile traded with several small ones, or null.
 *
 * The cluster is what the drag plainly means: every tile the
 * proposed rectangle covers at least half of, each strictly smaller
 * than the dragged tile, at least two of them. A neighbour only
 * glancingly covered is not swallowed, and neither is a tile the
 * dragged one's own size or bigger — that is an ordinary swap's
 * business. So the drag has to cover at least half of each small
 * tile it wants; a cluster spread wider than that reach is refused
 * rather than guessed at.
 *
 * The small tiles must fit entirely inside the dragged tile's old
 * rectangle, at their exact sizes: first as a rigid group, their
 * relative arrangement and the gaps in it preserved, the group's
 * bounding box aligned to the old rectangle's top-left, when the
 * box fits; otherwise a deterministic backtracking pack, tiles in
 * reading order and positions in reading order, so the same drag
 * always lands the same way on the phone and the PC. The big tile
 * then takes a placement of its exact size that overlaps the
 * cluster's bounding box — the place it is trading into — touches
 * nobody outside the cluster and does not overlap the small tiles'
 * new rectangles, nearest that box by the same placement cost an
 * ordinary swap uses. No fit on either side is no cluster swap:
 * nothing is pushed, shrunk or moved in secret to make one.
 */
private fun clusterSwap(
    layout: PageLayout,
    tile: PanelTile,
    proposed: GridRect,
    hit: List<PanelTile>,
): Pair<PageLayout, List<String>>? {
    val cluster = hit.filter {
        it.rect.area() < tile.rect.area() &&
            overlapArea(proposed, it.rect) * 2 >= it.rect.area()
    }.sortedWith(
        compareBy<PanelTile> { it.rect.row }
            .thenBy { it.rect.column }
            .thenBy { it.id },
    )
    if (cluster.size < 2) return null
    val left = cluster.minOf { it.rect.column }
    val top = cluster.minOf { it.rect.row }
    val box = GridRect(
        left,
        top,
        cluster.maxOf { it.rect.right } - left,
        cluster.maxOf { it.rect.bottom } - top,
    )
    val old = tile.rect
    val smalls = if (box.width <= old.width && box.height <= old.height) {
        cluster.associate { small ->
            small.id to small.rect.copy(
                column = old.column + small.rect.column - box.column,
                row = old.row + small.rect.row - box.row,
            )
        }
    } else {
        packCluster(cluster, old) ?: return null
    }
    val rest = layout.tiles.filter { it.id != tile.id && it.id !in smalls }
    val rect = placements(old, box, rest)
        .firstOrNull { (place, _) -> smalls.values.none { it.overlaps(place) } }
        ?.first ?: return null
    val next = PageLayout(
        layout.tiles.map {
            when {
                it.id == tile.id -> it.copy(rect = rect)
                it.id in smalls -> it.copy(rect = smalls.getValue(it.id))
                else -> it
            }
        },
    )
    return next to cluster.map { it.id }
}

/**
 * The cluster packed inside [old] by backtracking, or null: tiles
 * in the reading order they arrived in, each tried at every cell
 * of the old rectangle in reading order, so a greedy first fit
 * that strands a later tile is undone and the next arrangement
 * tried. An area the old rectangle cannot hold is refused before
 * the search starts, which with the kinds' minimum sizes keeps a
 * drag preview cheap.
 */
private fun packCluster(cluster: List<PanelTile>, old: GridRect): Map<String, GridRect>? {
    if (cluster.sumOf { it.rect.area() } > old.area()) return null
    val placed = mutableListOf<Pair<String, GridRect>>()
    fun place(index: Int): Boolean {
        if (index == cluster.size) return true
        val small = cluster[index]
        for (row in old.row..old.bottom - small.rect.height) {
            for (column in old.column..old.right - small.rect.width) {
                val rect = GridRect(column, row, small.rect.width, small.rect.height)
                if (placed.none { it.second.overlaps(rect) }) {
                    placed += small.id to rect
                    if (place(index + 1)) return true
                    placed.removeAt(placed.lastIndex)
                }
            }
        }
        return false
    }
    return if (place(0)) placed.toMap() else null
}

private fun GridRect.area(): Int = width * height

/**
 * The tile a drag is dropping on: the greatest covered area, at
 * least half of the smaller card, ties settled in reading order so
 * the same drag always means the same tile.
 */
private fun swapTarget(proposed: GridRect, hit: List<PanelTile>): PanelTile? {
    val best = hit.minWithOrNull(
        compareByDescending<PanelTile> { overlapArea(proposed, it.rect) }
            .thenBy { it.rect.row }
            .thenBy { it.rect.column }
            .thenBy { it.id },
    ) ?: return null
    val smaller = minOf(
        proposed.width * proposed.height,
        best.rect.width * best.rect.height,
    )
    return best.takeIf { overlapArea(proposed, it.rect) * 2 >= smaller }
}

private fun overlapArea(a: GridRect, b: GridRect): Int =
    (minOf(a.right, b.right) - maxOf(a.column, b.column)).coerceAtLeast(0) *
        (minOf(a.bottom, b.bottom) - maxOf(a.row, b.row)).coerceAtLeast(0)

/**
 * The two cards traded with nobody else touched, or null. Each
 * placement must land in the other card's old area — that is what
 * makes it a swap rather than a shuffle into empty space somewhere
 * else — and the pair chosen is the nearest to the two areas, so a
 * card keeps the seams of the place it moved into where it can.
 */
private fun twoCardSwap(
    layout: PageLayout,
    tile: PanelTile,
    other: PanelTile,
): PageLayout? {
    val rest = layout.tiles.filter { it.id != tile.id && it.id != other.id }
    val dragged = placements(tile.rect, other.rect, rest)
    val traded = placements(other.rect, tile.rect, rest)
    if (dragged.isEmpty() || traded.isEmpty()) return null
    var best: Pair<GridRect, GridRect>? = null
    var bestCost = Long.MAX_VALUE
    // Both lists are nearest first, so a pair that cannot beat the
    // one in hand ends its loop; a drag preview stays cheap even on
    // an almost empty page.
    for ((rect, cost) in dragged) {
        if (cost + traded.first().second > bestCost) break
        for ((otherRect, otherCost) in traded) {
            if (cost + otherCost > bestCost) break
            if (!rect.overlaps(otherRect) && cost + otherCost < bestCost) {
                best = rect to otherRect
                bestCost = cost + otherCost
            }
        }
    }
    val (rect, otherRect) = best ?: return null
    return PageLayout(
        layout.tiles.map {
            when (it.id) {
                tile.id -> it.copy(rect = rect)
                other.id -> it.copy(rect = otherRect)
                else -> it
            }
        },
    )
}

/**
 * Every place a card of [size]'s shape can sit in [desired]'s old
 * area without touching [rest], nearest first. Nearest is the
 * top-left it is trading into, then sharing an edge or a centre
 * with that area, then its centre; reading order settles the rest.
 */
private fun placements(
    size: GridRect,
    desired: GridRect,
    rest: List<PanelTile>,
): List<Pair<GridRect, Long>> {
    val columns = maxOf(0, desired.column - size.width + 1)..
        minOf(LAYOUT_COLUMNS - size.width, desired.right - 1)
    val rows = maxOf(0, desired.row - size.height + 1)..
        minOf(LAYOUT_ROWS - size.height, desired.bottom - 1)
    return columns.flatMap { column ->
        rows.map { row -> GridRect(column, row, size.width, size.height) }
    }.filter { rect -> rest.none { it.rect.overlaps(rect) } }
        .map { it to placementCost(it, desired) }
        .sortedWith(
            compareBy<Pair<GridRect, Long>> { it.second }
                .thenBy { it.first.row }
                .thenBy { it.first.column },
        )
}

private fun placementCost(rect: GridRect, desired: GridRect): Long {
    fun square(value: Int): Long = value.toLong() * value
    val topLeft = square(rect.column - desired.column) + square(rect.row - desired.row)
    val alignedAcross = rect.column == desired.column || rect.right == desired.right ||
        rect.column * 2 + rect.width == desired.column * 2 + desired.width
    val alignedDown = rect.row == desired.row || rect.bottom == desired.bottom ||
        rect.row * 2 + rect.height == desired.row * 2 + desired.height
    val unaligned = (if (alignedAcross) 0 else 1) + (if (alignedDown) 0 else 1)
    val centre = square(rect.column * 2 + rect.width - desired.column * 2 - desired.width) +
        square(rect.row * 2 + rect.height - desired.row * 2 - desired.height)
    // The weights keep the order strict: no centre can outvote a
    // nearer top-left, and no alignment a nearer one either.
    return topLeft * 1_000_000 + unaligned * 100_000L + centre
}

/**
 * The one reflow: a contiguous band with no gaps. Cards sharing a
 * row and height (a full top row, say) or a column and width trade
 * the two in their order and repack in exactly the span they already
 * owned, so the total is unchanged and nobody outside the band can
 * be touched. A gap, a different height or a diagonal is not a
 * band, and the swap is refused instead of pushed.
 */
private fun bandReflow(
    layout: PageLayout,
    tile: PanelTile,
    other: PanelTile,
): PageLayout? {
    val horizontal = tile.rect.row == other.rect.row &&
        tile.rect.height == other.rect.height
    val vertical = tile.rect.column == other.rect.column &&
        tile.rect.width == other.rect.width
    if (!horizontal && !vertical) return null
    val band = layout.tiles.filter {
        if (horizontal) {
            it.rect.row == tile.rect.row && it.rect.height == tile.rect.height
        } else {
            it.rect.column == tile.rect.column && it.rect.width == tile.rect.width
        }
    }.sortedBy { if (horizontal) it.rect.column else it.rect.row }
    val places = listOf(
        band.indexOfFirst { it.id == tile.id },
        band.indexOfFirst { it.id == other.id },
    )
    val chain = band.subList(places.min(), places.max() + 1)
    val contiguous = chain.zipWithNext().all { (a, b) ->
        if (horizontal) a.rect.right == b.rect.column else a.rect.bottom == b.rect.row
    }
    if (!contiguous || chain.size < 3) return null
    val order = chain.map {
        when (it.id) {
            tile.id -> other
            other.id -> tile
            else -> it
        }
    }
    var next = if (horizontal) chain.first().rect.column else chain.first().rect.row
    val moved = order.associate { card ->
        val rect = if (horizontal) {
            card.rect.copy(column = next).also { next = it.right }
        } else {
            card.rect.copy(row = next).also { next = it.bottom }
        }
        card.id to rect
    }
    val result = PageLayout(
        layout.tiles.map { moved[it.id]?.let { rect -> it.copy(rect = rect) } ?: it },
    )
    // The span arithmetic already guarantees this; a layout that
    // somehow overlaps is refused rather than shown.
    val clean = result.tiles.all { it.rect.insideGrid() } &&
        result.tiles.withIndex().all { (index, card) ->
            result.tiles.drop(index + 1).none { it.rect.overlaps(card.rect) }
        }
    return result.takeIf { clean }
}

/**
 * A resize clamped at the grid edge, the kind's limits and the first
 * neighbour contact. Shrinking always applies; growing walks one cell
 * at a time, width first, so the result is the largest rectangle the
 * finger asked for that touches nobody.
 */
fun resizeTile(layout: PageLayout, id: String, width: Int, height: Int): PageLayout {
    val tile = layout.tile(id) ?: return layout
    val limits = tileLimits(tile.kind)
    val wantedWidth = width.coerceIn(
        limits.minWidth,
        minOf(limits.maxWidth, LAYOUT_COLUMNS - tile.rect.column),
    )
    val wantedHeight = height.coerceIn(
        limits.minHeight,
        minOf(limits.maxHeight, LAYOUT_ROWS - tile.rect.row),
    )
    fun free(rect: GridRect): Boolean =
        rect.insideGrid() &&
            layout.tiles.none { it.id != id && it.rect.overlaps(rect) }
    var rect = tile.rect.copy(
        width = minOf(tile.rect.width, wantedWidth),
        height = minOf(tile.rect.height, wantedHeight),
    )
    while (rect.width < wantedWidth && free(rect.copy(width = rect.width + 1))) {
        rect = rect.copy(width = rect.width + 1)
    }
    while (rect.height < wantedHeight && free(rect.copy(height = rect.height + 1))) {
        rect = rect.copy(height = rect.height + 1)
    }
    // Height may have been the blocker for width the other way round;
    // one more width pass keeps a corner drag from feeling stuck.
    while (rect.width < wantedWidth && free(rect.copy(width = rect.width + 1))) {
        rect = rect.copy(width = rect.width + 1)
    }
    return replace(layout, tile.copy(rect = rect))
}

/** What a typed tile size would do, decided before anything changes. */
sealed interface TileSizeResult {
    data class Applied(val layout: PageLayout) : TileSizeResult

    /** The layout is untouched; [message] says plainly why. */
    data class Refused(val message: String) : TileSizeResult
}

/**
 * A custom size typed in grid cells, applied exactly or not at all.
 *
 * The corner drag clamps, because a finger asks roughly; a typed
 * size is a precise ask, so this never does: the numbers must be
 * whole cells, at least the kind's minimum, and the rectangle they
 * make at the tile's current position must stay on the 48 by 24
 * page and touch nobody — edge contact included, so an exact fit
 * against a neighbour or the page edge applies. Anything else is
 * refused with the reason, and the layout is left exactly as it
 * was rather than quietly given the nearest size that fitted.
 */
fun applyTileSize(
    layout: PageLayout,
    id: String,
    widthText: String,
    heightText: String,
): TileSizeResult {
    val tile = layout.tile(id)
        ?: return TileSizeResult.Refused("That tile is no longer on this page.")
    val width = tileSizeNumber(widthText)
    val height = tileSizeNumber(heightText)
    if (width == null || height == null) {
        return TileSizeResult.Refused(
            "Enter whole numbers for width and height, in grid cells.",
        )
    }
    val limits = tileLimits(tile.kind)
    if (width < limits.minWidth || height < limits.minHeight) {
        return TileSizeResult.Refused(
            "Too small — this tile needs at least " +
                "${limits.minWidth} × ${limits.minHeight} cells.",
        )
    }
    val rect = tile.rect.copy(width = width, height = height)
    if (width > limits.maxWidth || height > limits.maxHeight || !rect.insideGrid()) {
        return TileSizeResult.Refused(
            "That size runs past the edge of the " +
                "$LAYOUT_COLUMNS × $LAYOUT_ROWS page from here.",
        )
    }
    if (layout.tiles.any { it.id != id && it.rect.overlaps(rect) }) {
        return TileSizeResult.Refused(
            "That size would overlap a neighbouring tile. " +
                "Move this tile, or move or shrink the neighbour first.",
        )
    }
    return TileSizeResult.Applied(replace(layout, tile.copy(rect = rect)))
}

/**
 * One typed cell count: plain digits, spaces around them forgiven,
 * and nothing else — no sign, no decimal point, no letters. A
 * number far past the page is held at a value still far past it, so
 * a field full of digits is the same honest refusal rather than an
 * overflow.
 */
private fun tileSizeNumber(text: String): Int? {
    val digits = text.trim()
    if (digits.isEmpty() || digits.any { it !in '0'..'9' }) return null
    return digits.fold(0) { value, digit -> minOf(1000, value * 10 + (digit - '0')) }
}

fun removeTile(layout: PageLayout, id: String): PageLayout =
    PageLayout(layout.tiles.filter { it.id != id })

/**
 * The first free rectangle for a new tile, reading order, at its
 * default size and then at its minimum. Null is a full page, said
 * plainly in the editor rather than shrinking a neighbour in secret.
 */
fun firstFit(layout: PageLayout, kind: TileKind): GridRect? {
    val limits = tileLimits(kind)
    val sizes = listOf(
        defaultTileSize(kind),
        limits.minWidth to limits.minHeight,
    ).distinct()
    for ((width, height) in sizes) {
        for (row in 0..LAYOUT_ROWS - height) {
            for (column in 0..LAYOUT_COLUMNS - width) {
                val rect = GridRect(column, row, width, height)
                if (layout.tiles.none { it.rect.overlaps(rect) }) return rect
            }
        }
    }
    return null
}

/**
 * A configured tile placed, or null when the page has no room for it.
 * Room, a fresh instance id and a valid config are the whole test:
 * a kind already on the page is placed again like any other, as many
 * times as the grid holds it.
 */
fun addTile(
    layout: PageLayout,
    id: String,
    kind: TileKind,
    config: TileConfig = TileConfig(),
): PageLayout? {
    if (layout.tiles.size >= MAX_TILES_PER_PAGE || layout.tile(id) != null) return null
    val rect = firstFit(layout, kind) ?: return null
    val tile = validTile(PanelTile(id, kind, rect, config)) ?: return null
    return PageLayout(layout.tiles + tile)
}

private fun replace(layout: PageLayout, tile: PanelTile): PageLayout =
    PageLayout(layout.tiles.map { if (it.id == tile.id) tile else it })

/**
 * One tile's config exchanged, by instance id, when the new one is
 * valid for its kind. A duplicate of the same kind beside it keeps
 * its own config whole.
 */
fun configureTile(
    layout: PageLayout,
    id: String,
    config: TileConfig,
): PageLayout? {
    val tile = layout.tile(id) ?: return null
    val safe = validTile(tile.copy(config = config)) ?: return null
    return replace(layout, safe)
}

/**
 * How much a tile's content grows with the room it was given, from its
 * rectangle against the size it asks for first: the shipped sizes are
 * exactly 1, a whole-page tile is well over half again as large in its
 * text (its graphs, lists and faders already take the leftover room),
 * and a minimum tile eases a little rather than clipping. The growth
 * is held to what each axis really gave, so a tile made only wide does
 * not grow text its height cannot hold.
 */
fun tileContentScale(kind: TileKind, rect: GridRect): Float {
    // CPU, CPU history and GPU share one reference size, so at the
    // same rectangle their shared header is exactly the same size
    // however different their catalogue presets are.
    val (defaultWidth, defaultHeight) = when (kind) {
        TileKind.CPU, TileKind.CPU_HISTORY, TileKind.GPU -> 16 to 11
        else -> defaultTileSize(kind)
    }
    val across = rect.width.toFloat() / defaultWidth
    val down = rect.height.toFloat() / defaultHeight
    val grown = kotlin.math.sqrt(across * down)
    return minOf(grown, across * 1.35f, down * 1.35f).coerceIn(0.82f, 2.4f)
}

/**
 * One thing an editor catalogue offers, named by what it shows. The
 * phone's add sheet and the PC library group these differently — the
 * sheet picks a stat's metric and style in two rows, say — but the
 * entries are one list, so no two can be the same category, label and
 * config wearing two names, and a button is never catalogued as if it
 * drew a graph. PC apps and commands are the PC's own lists and are
 * named here only as the kinds they are.
 */
data class CatalogueEntry(
    val category: String,
    val label: String,
    /** The config choosing it makes, spelled so duplicates can be seen. */
    val configKey: String,
)

fun tileCatalogueEntries(): List<CatalogueEntry> =
    BUILT_IN_TILE_KINDS.map {
        CatalogueEntry("Cards", builtInCatalogueLabel(it), it.name)
    } + Actions.catalogue.map {
        // Actions are buttons: one tap, no graph, and the label's
        // category says so in both editors.
        CatalogueEntry("Actions", it.title, "ACTION:${it.id}")
    } + StatMetric.entries.flatMap { metric ->
        statStyles(metric).map { style ->
            CatalogueEntry(
                "Stats",
                "${statLabel(metric)} stat · " +
                    style.name.lowercase(),
                "STAT:${metric.name}:${style.name}",
            )
        }
    } + listOf(
        CatalogueEntry("Notes", "Note · your text", "NOTE"),
        CatalogueEntry("PC apps", "PC app · button", "PC_APP"),
        CatalogueEntry("Commands", "Command · button", "COMMAND"),
    ) + WindowsControls.catalogue.map {
        CatalogueEntry("Windows controls", it.title, "WINDOWS_CONTROL:${it.id}")
    }
