package com.rayed.deck.util

import com.rayed.deck.model.Actions
import com.rayed.deck.net.parseGitHubRepo
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone

/**
 * Everything the panel settings screen can change, stored on the
 * phone and synced with the paired PC's editor (data/PanelConfig.kt). The first name is not here: it predates settings and keeps its
 * own storage and validation (FirstName.kt). [githubRepo] is blank when
 * the optional CI line is off, which is how the panel ships; no
 * repository is ever built in.
 */
data class PanelSettings(
    /** Minutes untouched before dimming; 0 means never dim. */
    val idleDimMinutes: Int = DEFAULT_IDLE_DIM_MINUTES,
    val use24HourClock: Boolean = false,
    val showClockSeconds: Boolean = false,
    /** The eight Controls tiles, in the user's order. */
    val controlIds: List<String> = Actions.defaultControlIds,
    /** The four Home shortcuts, in the user's order. */
    val homeShortcutIds: List<String> = Actions.defaultHomeShortcutIds,
    val githubRepo: String = "",
    // The customization pack (util/Customization.kt). Every default is
    // the panel as shipped, so an upgrade looks and behaves exactly as
    // before until something is picked in settings.
    val accent: AccentColour = AccentColour.BLUE,
    /**
     * A custom accent from the PC editor, opaque ARGB, or null for
     * [accent]. It wins over the preset while set; picking a preset on
     * the phone clears it, and an unrelated Settings Save keeps it.
     */
    val customAccent: Long? = null,
    val theme: DeckThemeChoice = DeckThemeChoice.BLACK,
    val cardCorners: CardCorners = CardCorners.DEFAULT,
    val textSize: PanelTextSize = PanelTextSize.DEFAULT,
    /** The page the panel opens on; applied at launch, never mid-swipe. */
    val startPage: PanelPage = PanelPage.HOME,
    /** An extra page to open on, or null for [startPage] (v0.7.5). */
    val startPageId: String? = null,
    val showHeaderBattery: Boolean = true,
    val showHeaderPcName: Boolean = true,
    val showHeaderConnection: Boolean = true,
    val idleDimLevel: IdleDimLevel = IdleDimLevel.DARK,
    val alertThreshold: AlertThreshold = AlertThreshold.NINETY,
    val showClockDate: Boolean = true,
    /** Hides the CI line without forgetting [githubRepo]. */
    val showGitHubCi: Boolean = true,
    /** Usage stress colours, opaque ARGB (util/Customization.kt). */
    val warningColour: Long = DEFAULT_WARNING_ARGB,
    val criticalColour: Long = DEFAULT_CRITICAL_ARGB,
    /** Pages wrap at the ends; absent in an old synced document = on. */
    val pageCycleEnabled: Boolean = true,
) {
    /** The idle timeout for the dimmer, or null when dimming is off. */
    val idleTimeoutMs: Long?
        get() = idleDimMinutes.takeIf { it > 0 }?.let { it * 60_000L }
}

const val DEFAULT_IDLE_DIM_MINUTES = 5

/** The dim choices settings offers: off, then 1/5/10/15 minutes. */
val IDLE_DIM_CHOICES = listOf(0, 1, 5, 10, 15)

/**
 * Stored settings made safe, field by field: a dim time settings do
 * not offer returns to five minutes, the tiles go through the picker
 * rules, and a repository that is not a plain "owner/repo" turns the CI
 * line off instead of being fetched. One bad field never loses the rest. The customization choices are
 * enums and booleans by the time they are here; unknown stored names
 * already fell back to their defaults on the way out of storage.
 * The top-processes sort is not here: it is tapped in its card and
 * stored at once, apart from the settings draft until Save.
 */
fun sanitizePanelSettings(stored: PanelSettings): PanelSettings = stored.copy(
    idleDimMinutes = stored.idleDimMinutes
        .takeIf { it in IDLE_DIM_CHOICES } ?: DEFAULT_IDLE_DIM_MINUTES,
    controlIds = sanitizeControlIds(stored.controlIds),
    homeShortcutIds = sanitizeHomeShortcutIds(stored.homeShortcutIds),
    githubRepo = parseGitHubRepo(stored.githubRepo)?.toString().orEmpty(),
    customAccent = stored.customAccent?.takeIf { it in 0xFF000000L..0xFFFFFFFFL },
    warningColour = safeStressColour(stored.warningColour, DEFAULT_WARNING_ARGB),
    criticalColour = safeStressColour(stored.criticalColour, DEFAULT_CRITICAL_ARGB),
    startPageId = stored.startPageId?.takeIf(::isExtraPageId),
)

/** "Off", "1 min", "5 min" and so on, for the settings chips. */
fun idleDimLabel(minutes: Int): String = if (minutes <= 0) "Off" else "$minutes min"

/** A clock reading split for the card: the time, and "AM"/"PM" or "". */
data class ClockText(val time: String, val suffix: String)

/**
 * The Clock card's time in the chosen style. Twelve-hour keeps its
 * AM/PM separate so the card can set it smaller, as it always has;
 * twenty-four-hour has no suffix. Seconds are the phone's real seconds,
 * shown only when asked for.
 */
fun formatClock(
    date: Date,
    use24Hour: Boolean,
    showSeconds: Boolean,
    locale: Locale = Locale.getDefault(),
    timeZone: TimeZone = TimeZone.getDefault(),
): ClockText {
    val pattern = when {
        use24Hour && showSeconds -> "HH:mm:ss"
        use24Hour -> "HH:mm"
        showSeconds -> "h:mm:ss"
        else -> "h:mm"
    }
    fun formatted(format: String): String =
        SimpleDateFormat(format, locale).apply { this.timeZone = timeZone }.format(date)
    return ClockText(
        time = formatted(pattern),
        suffix = if (use24Hour) "" else formatted("a"),
    )
}
