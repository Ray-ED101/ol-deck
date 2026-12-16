package com.rayed.deck.util

/**
 * The proper hardware name a card or stat tile wears (v0.7.8), pure
 * so the precedence can be unit tested: the user's own title
 * override wins over everything, then the real name Windows gave
 * (the processor name, the graphics adapter's), and the generic
 * "CPU" or "GPU" only when Windows gave no name at all — an older
 * agent included. The drawing ellipsises a long name to the tile it
 * is on; the name itself is never shortened here, so a bigger tile
 * simply shows more of the same real name. Editor samples carry
 * clearly sample names (util/EditorSample.kt), never a guess at the
 * user's hardware.
 */
fun hardwareTitle(titleOverride: String?, realName: String?, fallback: String): String =
    titleOverride?.takeIf { it.isNotBlank() }
        ?: realName?.trim()?.takeIf { it.isNotEmpty() }
        ?: fallback

/**
 * Which tiles wear a hardware name, and what its editor field is
 * called: the CPU cards, the GPU card and the CPU/GPU stat tiles.
 * The field edits the one stored `titleOverride` every render path
 * already honours through [hardwareTitle] — live, the phone's sample
 * render and the stat tile alike — never a second name field the
 * sides could disagree about. Null for every other tile, whose title
 * is not a piece of hardware.
 */
fun hardwareNameLabel(kind: TileKind, stat: StatMetric?): String? = when {
    kind == TileKind.CPU || kind == TileKind.CPU_HISTORY -> "CPU name"
    kind == TileKind.GPU -> "GPU name"
    kind == TileKind.STAT && stat == StatMetric.CPU -> "CPU name"
    kind == TileKind.STAT && stat == StatMetric.GPU -> "GPU name"
    else -> null
}

/**
 * A typed hardware name as stored: blank is automatic (no override,
 * so the real name Windows gives stands again), and anything else
 * goes through the title override's own cleaning and length, so the
 * editor can refuse what storage would drop instead of saving a name
 * that quietly vanishes.
 */
fun hardwareNameOverride(typed: String): String? =
    cleanTileText(typed, MAX_TITLE_OVERRIDE_LENGTH)

/** Whether [typed] may be applied: blank (automatic) or a storable name. */
fun hardwareNameApplies(typed: String): Boolean =
    typed.isBlank() || hardwareNameOverride(typed) != null
