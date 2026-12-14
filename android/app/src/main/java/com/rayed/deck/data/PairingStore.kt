package com.rayed.deck.data

import android.content.Context
import android.content.SharedPreferences
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentAddress
import com.rayed.deck.net.addressFromBaseUrl
import com.rayed.deck.net.prefillAddress
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DEFAULT_IDLE_DIM_MINUTES
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.isValidFirstName
import com.rayed.deck.util.processSortFromStored
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.storedChoice

/**
 * The one paired PC, the last address paired with, the user's first
 * name, and the panel settings, in the app's private storage (backups are disabled in the manifest,
 * so the token never leaves the phone that way). The pairing code is never
 * stored, and unpairing forgets the token while keeping the last IP and
 * port so the pairing boxes can be prefilled.
 */
class PairingStore(context: Context) {

    private val prefs = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)

    // Settings live apart from the pairing, so unpairing or a revoked
    // token never takes the chosen tiles, clock or dim time with it.
    private val settingsPrefs =
        context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    fun load(): Pairing? {
        val baseUrl = prefs.getString(KEY_URL, null) ?: return null
        val token = prefs.getString(KEY_TOKEN, null) ?: return null
        if (baseUrl.isBlank() || token.isBlank()) return null
        // v0.1 stored only the combined address; remember its host and port
        // now so an upgrading user who unpairs still gets prefilled boxes.
        if (prefs.getString(KEY_LAST_HOST, null) == null) {
            addressFromBaseUrl(baseUrl)?.let { remember(it, prefs.edit()).apply() }
        }
        return Pairing(baseUrl, token, prefs.getString(KEY_HOST, "").orEmpty())
    }

    fun save(pairing: Pairing) {
        val editor = prefs.edit()
            .putString(KEY_URL, pairing.baseUrl)
            .putString(KEY_TOKEN, pairing.token)
            .putString(KEY_HOST, pairing.hostName)
        addressFromBaseUrl(pairing.baseUrl)?.let { remember(it, editor) }
        editor.apply()
    }

    /** Forgets the PC and its token; the last address and first name stay. */
    fun clear() {
        val editor = prefs.edit()
        addressFromBaseUrl(prefs.getString(KEY_URL, null))?.let { remember(it, editor) }
        editor
            .remove(KEY_URL)
            .remove(KEY_TOKEN)
            .remove(KEY_HOST)
            .apply()
    }

    /** The IP and port the pairing boxes start with, if there are any. */
    fun lastAddress(): AgentAddress? = prefillAddress(
        lastHost = prefs.getString(KEY_LAST_HOST, null),
        lastPort = prefs.getInt(KEY_LAST_PORT, 0),
        pairedBaseUrl = prefs.getString(KEY_URL, null),
    )

    fun firstName(): String? =
        prefs.getString(KEY_FIRST_NAME, null)?.takeIf(::isValidFirstName)

    fun saveFirstName(name: String) {
        prefs.edit().putString(KEY_FIRST_NAME, name).apply()
    }

    /**
     * The panel settings, sanitised field by field on the way out: a
     * selection from another version, an unoffered dim time or a
     * repository that is not "owner/repo" can never reach the panel.
     * Nothing stored yet is the shipped panel, CI line off included.
     */
    fun panelSettings(): PanelSettings = sanitizePanelSettings(
        PanelSettings(
            idleDimMinutes = settingsPrefs.getInt(KEY_IDLE_DIM, DEFAULT_IDLE_DIM_MINUTES),
            use24HourClock = settingsPrefs.getBoolean(KEY_24_HOUR, false),
            showClockSeconds = settingsPrefs.getBoolean(KEY_SECONDS, false),
            // Ordered as stored: a selection written before tiles
            // could be reordered was catalogue order, and keeps it.
            controlIds = storedIds(KEY_CONTROLS),
            homeShortcutIds = storedIds(KEY_HOME_SHORTCUTS),
            githubRepo = settingsPrefs.getString(KEY_GITHUB_REPO, "").orEmpty(),
            // Choice names only; an unknown one is the shipped default
            // (util/Customization.kt), never a crash or a blank panel.
            accent = storedChoice(
                settingsPrefs.getString(KEY_ACCENT, null),
                AccentColour.entries,
                AccentColour.BLUE,
            ),
            theme = storedChoice(
                settingsPrefs.getString(KEY_THEME, null),
                DeckThemeChoice.entries,
                DeckThemeChoice.BLACK,
            ),
            cardCorners = storedChoice(
                settingsPrefs.getString(KEY_CORNERS, null),
                CardCorners.entries,
                CardCorners.DEFAULT,
            ),
            textSize = storedChoice(
                settingsPrefs.getString(KEY_TEXT_SIZE, null),
                PanelTextSize.entries,
                PanelTextSize.DEFAULT,
            ),
            startPage = storedChoice(
                settingsPrefs.getString(KEY_START_PAGE, null),
                PanelPage.entries,
                PanelPage.HOME,
            ),
            showHeaderBattery = settingsPrefs.getBoolean(KEY_HEADER_BATTERY, true),
            showHeaderPcName = settingsPrefs.getBoolean(KEY_HEADER_PC, true),
            showHeaderConnection = settingsPrefs.getBoolean(KEY_HEADER_CONNECTION, true),
            idleDimLevel = storedChoice(
                settingsPrefs.getString(KEY_DIM_LEVEL, null),
                IdleDimLevel.entries,
                IdleDimLevel.DARK,
            ),
            alertThreshold = storedChoice(
                settingsPrefs.getString(KEY_ALERT_THRESHOLD, null),
                AlertThreshold.entries,
                AlertThreshold.NINETY,
            ),
            showClockDate = settingsPrefs.getBoolean(KEY_CLOCK_DATE, true),
            showGitHubCi = settingsPrefs.getBoolean(KEY_GITHUB_CI_SHOWN, true),
        ),
    )

    fun savePanelSettings(settings: PanelSettings) {
        val safe = sanitizePanelSettings(settings)
        settingsPrefs.edit()
            .putInt(KEY_IDLE_DIM, safe.idleDimMinutes)
            .putBoolean(KEY_24_HOUR, safe.use24HourClock)
            .putBoolean(KEY_SECONDS, safe.showClockSeconds)
            .putString(KEY_CONTROLS, safe.controlIds.joinToString(","))
            .putString(KEY_HOME_SHORTCUTS, safe.homeShortcutIds.joinToString(","))
            .putString(KEY_GITHUB_REPO, safe.githubRepo)
            .putString(KEY_ACCENT, safe.accent.name)
            .putString(KEY_THEME, safe.theme.name)
            .putString(KEY_CORNERS, safe.cardCorners.name)
            .putString(KEY_TEXT_SIZE, safe.textSize.name)
            .putString(KEY_START_PAGE, safe.startPage.name)
            .putBoolean(KEY_HEADER_BATTERY, safe.showHeaderBattery)
            .putBoolean(KEY_HEADER_PC, safe.showHeaderPcName)
            .putBoolean(KEY_HEADER_CONNECTION, safe.showHeaderConnection)
            .putString(KEY_DIM_LEVEL, safe.idleDimLevel.name)
            .putString(KEY_ALERT_THRESHOLD, safe.alertThreshold.name)
            .putBoolean(KEY_CLOCK_DATE, safe.showClockDate)
            .putBoolean(KEY_GITHUB_CI_SHOWN, safe.showGitHubCi)
            .apply()
    }

    /**
     * The top-processes sort, kept apart from the settings screen's
     * draft: it is tapped in its card, so it is stored the moment it
     * changes and a cancelled dialog can never take it back.
     */
    fun processSort(): ProcessSort =
        processSortFromStored(settingsPrefs.getString(KEY_PROCESS_SORT, null))

    fun saveProcessSort(sort: ProcessSort) {
        settingsPrefs.edit().putString(KEY_PROCESS_SORT, sort.name).apply()
    }

    private fun storedIds(key: String): List<String> =
        settingsPrefs.getString(key, null)
            ?.split(",")?.filter { it.isNotBlank() }.orEmpty()

    private fun remember(
        address: AgentAddress,
        editor: SharedPreferences.Editor,
    ): SharedPreferences.Editor = editor
        .putString(KEY_LAST_HOST, address.host)
        .putInt(KEY_LAST_PORT, address.port)

    private companion object {
        const val KEY_URL = "baseUrl"
        const val KEY_TOKEN = "token"
        const val KEY_HOST = "hostName"
        const val KEY_LAST_HOST = "lastHost"
        const val KEY_LAST_PORT = "lastPort"
        const val KEY_FIRST_NAME = "firstName"
        const val KEY_IDLE_DIM = "idleDimMinutes"
        const val KEY_24_HOUR = "use24HourClock"
        const val KEY_SECONDS = "showClockSeconds"
        const val KEY_CONTROLS = "controlIds"
        const val KEY_HOME_SHORTCUTS = "homeShortcutIds"
        const val KEY_PROCESS_SORT = "processSort"
        const val KEY_GITHUB_REPO = "githubRepo"
        const val KEY_ACCENT = "accentColour"
        const val KEY_THEME = "deckTheme"
        const val KEY_CORNERS = "cardCorners"
        const val KEY_TEXT_SIZE = "panelTextSize"
        const val KEY_START_PAGE = "startPage"
        const val KEY_HEADER_BATTERY = "showHeaderBattery"
        const val KEY_HEADER_PC = "showHeaderPcName"
        const val KEY_HEADER_CONNECTION = "showHeaderConnection"
        const val KEY_DIM_LEVEL = "idleDimLevel"
        const val KEY_ALERT_THRESHOLD = "alertThreshold"
        const val KEY_CLOCK_DATE = "showClockDate"
        const val KEY_GITHUB_CI_SHOWN = "showGitHubCi"
    }
}
