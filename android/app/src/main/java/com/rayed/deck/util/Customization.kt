package com.rayed.deck.util

/**
 * The small customization pack's choices, as pure values with no Compose
 * in them: the settings screen offers exactly these, storage keeps their
 * names, and anything stored that is not one of them — another version,
 * a corrupt preference — falls back to the shipped default instead of
 * reaching the panel. Every default is the panel as it shipped in
 * v0.3.2, so upgrading changes nothing until something is picked.
 *
 * Warning colours are deliberately not here. Amber and red for a full
 * disk or hot memory, and the green connected dot, mean the same thing
 * whatever accent is chosen.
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
