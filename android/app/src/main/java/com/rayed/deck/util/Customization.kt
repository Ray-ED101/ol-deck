package com.rayed.deck.util

/**
 * The small customization pack's choices, as pure values with no Compose
 * in them: the settings screen offers exactly these, storage keeps their
 * names, and anything stored that is not one of them — another version,
 * a corrupt preference — falls back to the shipped default instead of
 * reaching the panel. Every default is the panel as it shipped in
 * v0.3.2, so upgrading changes nothing until something is picked.
 *
 * The stress colours are the one free colour choice here: any opaque
 * #RRGGBB, defaulting to the shipped amber and red. The green connected
 * dot and the unrelated error and destructive reds never move.
 */

/** The accent: name dot, graphs, sliders, selected states, active dot. */
enum class AccentColour(val label: String, val argb: Long) {
    BLUE("Blue", 0xFF2997FF),
    GREEN("Green", 0xFF30D158),
    PINK("Pink", 0xFFFF6482),
    PURPLE("Purple", 0xFFBF5AF2),
    ORANGE("Orange", 0xFFFF9F0A),
    WHITE("White", 0xFFFFFFFF),
}

/** Backgrounds, cards and borders; [BLACK] is the shipped palette exactly. */
enum class DeckThemeChoice(val label: String) {
    BLACK("Black"),
    SOFT_DARK("Soft dark"),
    OLED_MINIMAL("OLED minimal"),
}

/** Card corners; [DEFAULT] is the shipped radius. */
enum class CardCorners(val label: String) {
    SHARP("Sharp"),
    DEFAULT("Default"),
    ROUND("Round"),
}

/**
 * Text size as a multiplier on the phone's own font scale, so a system
 * accessibility setting is respected rather than replaced. The steps are
 * deliberately modest: the grid is tuned tight, and a bigger jump would
 * clip the media and process cards instead of helping anyone read them.
 */
enum class PanelTextSize(val label: String, val fontScale: Float) {
    SMALL("Small", 0.9f),
    DEFAULT("Default", 1.0f),
    LARGE("Large", 1.1f),
}

/**
 * How dim the idle panel goes, as a window brightness. [DARK] is the
 * shipped 0.05: faintly there in a dark room, never black. Only matters
 * while a dim timeout is on.
 */
enum class IdleDimLevel(val label: String, val brightness: Float) {
    VERY_DARK("Very dark", 0.01f),
    DARK("Dark", 0.05f),
    MEDIUM("Medium", 0.15f),
    LIGHT("Light", 0.30f),
}

/**
 * The sustained CPU/memory banner's level. [OFF] has no percentage at
 * all, so nothing can raise the banner; the rest keep the thirty
 * continuous seconds and clear five points below where they raised.
 */
enum class AlertThreshold(val label: String, val percent: Double?) {
    EIGHTY("80%", 80.0),
    NINETY("90%", 90.0),
    NINETY_FIVE("95%", 95.0),
    OFF("Off", null),
}

/** "System", "Home" or "Controls", for the start-page chips. */
fun panelPageLabel(page: PanelPage): String = when (page) {
    PanelPage.SYSTEM -> "System"
    PanelPage.HOME -> "Home"
    PanelPage.CONTROLS -> "Controls"
}

/** Where [page] sits in swipe order, which is where the pager opens. */
fun panelPageIndex(page: PanelPage): Int = PanelPage.entries.indexOf(page)

/**
 * One stored choice made safe: the enum entry its name means, or
 * [default] for a missing, unknown or corrupt value. Names are matched
 * exactly, because storage only ever writes them exactly.
 */
fun <T : Enum<T>> storedChoice(stored: String?, entries: List<T>, default: T): T =
    entries.firstOrNull { it.name == stored } ?: default

/** The shipped stress colours, as opaque ARGB: amber high, red critical. */
const val DEFAULT_WARNING_ARGB = 0xFFFF9F0AL
const val DEFAULT_CRITICAL_ARGB = 0xFFFF453AL

/**
 * One custom stress colour typed or stored as "#RRGGBB" (the hash may be
 * left off when typing), as opaque ARGB, or null for anything else.
 * Six hex digits exactly: no alpha to make a warning invisible, no
 * shorthand to guess at, and no colour rejected for its taste.
 */
fun parseHexColour(text: String?): Long? {
    val digits = text?.trim()?.removePrefix("#") ?: return null
    if (digits.length != 6 || digits.any { it !in '0'..'9' && it !in 'a'..'f' && it !in 'A'..'F' }) {
        return null
    }
    return 0xFF000000L or digits.toLong(16)
}

/** "#FF9F0A", the one spelling storage and the settings field share. */
fun formatHexColour(argb: Long): String =
    "#%06X".format(argb and 0xFFFFFFL)

/** A stored stress colour, or [default] for a missing or corrupt value. */
fun storedStressColour(stored: String?, default: Long): Long =
    parseHexColour(stored) ?: default

/**
 * A stress colour already in settings made safe: opaque ARGB in range,
 * or [default]. Storage only ever writes [formatHexColour], so this is
 * the belt to that braces for a value built some other way.
 */
fun safeStressColour(argb: Long, default: Long): Long =
    if (argb in 0xFF000000L..0xFFFFFFFFL) argb else default

/** One 0-255 channel of an ARGB colour, for the settings sliders. */
fun colourChannel(argb: Long, shift: Int): Int = ((argb shr shift) and 0xFFL).toInt()

/** [argb] with one channel replaced, clamped; alpha stays opaque. */
fun withColourChannel(argb: Long, shift: Int, value: Int): Long =
    (argb and (0xFFL shl shift).inv()) or (value.coerceIn(0, 255).toLong() shl shift)

/**
 * Black or white on a filled [argb], whichever really contrasts more
 * (WCAG relative luminance). A custom accent can be any #RRGGBB, so
 * the text on a button or selected chip wearing it is computed, not
 * guessed from the nearest preset. The presets keep their shipped
 * pairings in the theme; this is only for a colour nobody here chose.
 */
fun readableOnColour(argb: Long): Long {
    fun linear(channel: Int): Double {
        val value = channel / 255.0
        return if (value <= 0.04045) {
            value / 12.92
        } else {
            Math.pow((value + 0.055) / 1.055, 2.4)
        }
    }
    val luminance = 0.2126 * linear(colourChannel(argb, 16)) +
        0.7152 * linear(colourChannel(argb, 8)) +
        0.0722 * linear(colourChannel(argb, 0))
    // Contrast against white is 1.05 / (L + 0.05), against black
    // (L + 0.05) / 0.05; white wins exactly while the first is larger.
    return if ((luminance + 0.05) * (luminance + 0.05) < 1.05 * 0.05) {
        0xFFFFFFFFL
    } else {
        0xFF000000L
    }
}
