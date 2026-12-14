package com.rayed.deck.util

import com.rayed.deck.model.Actions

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
    ACTION, STAT, NOTE, PC_APP, COMMAND,
}

/** What a stat tile may show. Every one is a number the panel really has. */
enum class StatMetric { CPU, MEMORY, NETWORK, PING, BATTERY, UPTIME, DRIVE }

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
)

data class PanelTile(
    val id: String,
    val kind: TileKind,
    val rect: GridRect,
    val config: TileConfig = TileConfig(),
)

data class PageLayout(val tiles: List<PanelTile>) {
    fun tile(id: String): PanelTile? = tiles.firstOrNull { it.id == id }
}

data class PanelLayouts(
    val system: PageLayout,
    val home: PageLayout,
    val controls: PageLayout,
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
}

/** Every phone-picked logo a saved layout names, page by page. */
fun PanelLayouts.tileLogoIds(): Set<String> =
    listOf(system, home, controls)
        .flatMap { it.tiles }
        .mapNotNull { it.config.logoId }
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
)

val CUSTOM_TILE_KINDS = listOf(
    TileKind.ACTION, TileKind.STAT, TileKind.NOTE, TileKind.PC_APP, TileKind.COMMAND,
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

fun tileLimits(kind: TileKind): TileLimits = when (kind) {
    TileKind.CLOCK -> TileLimits(10, 8, 28, 18)
    TileKind.CPU -> TileLimits(8, 8, 24, 18)
    TileKind.MEMORY -> TileLimits(8, 8, 20, 16)
    TileKind.NETWORK -> TileLimits(9, 8, 28, 18)
    TileKind.MEDIA -> TileLimits(19, 10, 40, 18)
    TileKind.SHORTCUTS -> TileLimits(10, 10, 20, 16)
    TileKind.VOLUME -> TileLimits(10, 9, 24, 14)
    TileKind.CPU_HISTORY -> TileLimits(16, 8, 48, 18)
    TileKind.SYSTEM_MEMORY -> TileLimits(10, 8, 24, 18)
    TileKind.STORAGE -> TileLimits(13, 9, 32, 18)
    TileKind.SYSTEM_NETWORK -> TileLimits(10, 8, 28, 18)
    TileKind.PROCESSES -> TileLimits(13, 9, 32, 20)
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND -> TileLimits(8, 8, 24, 16)
    TileKind.STAT -> TileLimits(8, 8, 24, 16)
    TileKind.NOTE -> TileLimits(8, 8, 32, 18)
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
    TileKind.ACTION, TileKind.PC_APP, TileKind.COMMAND -> 12 to 12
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
    TileKind.CPU_HISTORY -> "CPU history"
    TileKind.STORAGE -> "Storage"
    TileKind.PROCESSES -> "Top processes"
    TileKind.ACTION -> "Action"
    TileKind.STAT -> "Stat"
    TileKind.NOTE -> "Note"
    TileKind.PC_APP -> "PC app"
    TileKind.COMMAND -> "Command"
}

/**
 * A built-in card's name in the add catalogue only. Memory and
 * Network each shipped in two drawings, one per page, and a catalogue
 * offering both everywhere has to tell them apart; on the panel each
 * card keeps the plain title it always had ([prebuiltLabel]), so
 * choosing the detailed one never renames anything already placed.
 */
fun builtInCatalogueLabel(kind: TileKind): String = when (kind) {
    TileKind.SYSTEM_MEMORY -> "Memory (detailed)"
    TileKind.SYSTEM_NETWORK -> "Network (large)"
    else -> prebuiltLabel(kind)
}

fun statLabel(metric: StatMetric?, drive: String? = null): String = when (metric) {
    StatMetric.CPU -> "CPU"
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
 * which the PC sends for CPU and network download only; a meter needs
 * a real whole, which ping and uptime do not have. Nothing is drawn
 * from numbers nobody measured.
 */
fun statStyles(metric: StatMetric): List<StatStyle> = when (metric) {
    StatMetric.CPU -> listOf(StatStyle.NUMBER, StatStyle.METER, StatStyle.GRAPH)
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
     * Two tiles traded places, each at its own size. [reflowed] is
     * true only for the one bounded exception to "nothing else
     * moves": a contiguous row or column band whose cards between
     * the two shifted to make the trade fit.
     */
    data class Swapped(
        val layout: PageLayout,
        val otherId: String,
        val reflowed: Boolean = false,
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
 * The search is deliberately small and deterministic. First the two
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
 * cards between keeping their order and sizes. Anything else is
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
    val other = swapTarget(target, hit) ?: return MoveResult.Invalid
    twoCardSwap(layout, tile, other)?.let {
        return MoveResult.Swapped(it, other.id)
    }
    bandReflow(layout, tile, other)?.let {
        return MoveResult.Swapped(it, other.id, reflowed = true)
    }
    return MoveResult.Invalid
}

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
