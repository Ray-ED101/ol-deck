package com.rayed.deck.util

import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckAction

/**
 * The tile picker rules, pure so they can be unit tested: exactly
 * [CONTROL_TILE_COUNT] Controls tiles and exactly
 * [HOME_SHORTCUT_COUNT] Home shortcuts, each from the one fixed
 * catalogue, each in the order the user put them in. A selection is an
 * ordered list of fixed ids, never a free-form tile, so nothing here
 * can invent an action the agent does not have.
 *
 * A selection stored before tiles could be reordered was written in
 * catalogue order, and that is exactly the order it keeps: stored
 * order is honoured as written, so upgrading loses nothing and moves
 * nothing.
 */
const val CONTROL_TILE_COUNT = 8
const val HOME_SHORTCUT_COUNT = 4

private val catalogueById: Map<String, DeckAction> =
    Actions.catalogue.associateBy { it.id }

/** The known ids in the order given, unknown and duplicate ids dropped. */
fun knownTileIds(ids: Collection<String>): List<String> =
    ids.filter { it in catalogueById }.distinct()

/** The chosen Controls ids in their own order, junk dropped. */
fun orderedControlIds(ids: Collection<String>): List<String> = knownTileIds(ids)

/** The tiles themselves, in the order their ids were chosen in. */
fun tileActions(ids: Collection<String>): List<DeckAction> =
    knownTileIds(ids).mapNotNull { catalogueById[it] }

/** The chosen Controls tiles, in the user's order. */
fun controlTiles(ids: Collection<String>): List<DeckAction> = tileActions(ids)

/** The chosen Home shortcuts, in the user's order. */
fun homeShortcutTiles(ids: Collection<String>): List<DeckAction> = tileActions(ids)

/**
 * A stored selection made safe. Unknown ids (a tile a later version
 * removed, say) and duplicates are dropped; anything that is not then
 * exactly the right number of real tiles falls back to the default
 * whole, rather than padding a half-remembered grid with tiles nobody
 * chose. A selection that is right keeps its stored order exactly.
 */
private fun sanitizeTileIds(
    stored: Collection<String>?,
    count: Int,
    defaults: List<String>,
): List<String> {
    val known = knownTileIds(stored.orEmpty())
    return if (known.size == count) known else defaults
}

fun sanitizeControlIds(stored: Collection<String>?): List<String> =
    sanitizeTileIds(stored, CONTROL_TILE_COUNT, Actions.defaultControlIds)

fun sanitizeHomeShortcutIds(stored: Collection<String>?): List<String> =
    sanitizeTileIds(stored, HOME_SHORTCUT_COUNT, Actions.defaultHomeShortcutIds)

/**
 * One tap in a picker. A chosen tile comes off and the rest keep their
 * relative order; an unchosen one goes on only while there is room,
 * appended after the tiles already ordered, so picking a replacement
 * never shuffles what was arranged. Unknown ids change nothing. While
 * editing, fewer than the full count is a normal state; only exactly
 * the full count can be saved.
 */
fun toggleTileId(selected: List<String>, id: String, count: Int): List<String> {
    val known = knownTileIds(selected)
    return when {
        id !in catalogueById -> known
        id in known -> known - id
        known.size >= count -> known
        else -> known + id
    }
}

fun toggleControlId(selected: List<String>, id: String): List<String> =
    toggleTileId(selected, id, CONTROL_TILE_COUNT)

fun toggleHomeShortcutId(selected: List<String>, id: String): List<String> =
    toggleTileId(selected, id, HOME_SHORTCUT_COUNT)

/**
 * One tile moved [delta] places (the settings arrows move one), the
 * rest keeping their relative order. A tile at the end it is pushed
 * towards, or one not chosen at all, simply stays.
 */
fun moveTileId(selected: List<String>, id: String, delta: Int): List<String> {
    val known = knownTileIds(selected)
    val from = known.indexOf(id)
    if (from < 0 || delta == 0) return known
    val to = (from + delta).coerceIn(0, known.lastIndex)
    if (to == from) return known
    return known.toMutableList().apply { add(to, removeAt(from)) }
}

/** Whether an editing selection can be saved at its full count. */
fun isCompleteTileSelection(selected: Collection<String>, count: Int): Boolean =
    knownTileIds(selected).size == count

fun isCompleteControlSelection(selected: Collection<String>): Boolean =
    isCompleteTileSelection(selected, CONTROL_TILE_COUNT)

fun isCompleteHomeShortcutSelection(selected: Collection<String>): Boolean =
    isCompleteTileSelection(selected, HOME_SHORTCUT_COUNT)
