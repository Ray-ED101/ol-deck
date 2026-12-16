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
import com.rayed.deck.util.DEFAULT_CRITICAL_ARGB
import com.rayed.deck.util.DEFAULT_IDLE_DIM_MINUTES
import com.rayed.deck.util.DEFAULT_WARNING_ARGB
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.NetworkRateUnit
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.isValidFirstName
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.networkRateUnitFromStored
import com.rayed.deck.util.processSortFromStored
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.storedChoice
import com.rayed.deck.util.storedStressColour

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

    /**
     * Forgets the PC and its token; the last address and first name
     * stay. The editor-sync mark goes with the PC, so a revision or
     * hash earned against one agent can never be spent against
     * another, even at the same address.
     */
    fun clear() {
        settingsPrefs.edit()
            .remove(KEY_SYNC_URL)
            .remove(KEY_SYNC_REVISION)
            .remove(KEY_SYNC_HASH)
            .apply()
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
            // "#RRGGBB" from the PC editor, or no custom accent at
            // all; a corrupt value is the preset, never a crash.
            customAccent = parseHexColour(settingsPrefs.getString(KEY_CUSTOM_ACCENT, null)),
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
            startPageId = settingsPrefs.getString(KEY_START_PAGE_ID, null),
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
            // "#RRGGBB" or the shipped colour; a panel saved before
            // stress colours existed simply has neither key.
            warningColour = storedStressColour(
                settingsPrefs.getString(KEY_WARNING_COLOUR, null),
                DEFAULT_WARNING_ARGB,
            ),
            criticalColour = storedStressColour(
                settingsPrefs.getString(KEY_CRITICAL_COLOUR, null),
                DEFAULT_CRITICAL_ARGB,
            ),
            // Absent before the choice existed: pages cycled, and do.
            pageCycleEnabled = settingsPrefs.getBoolean(KEY_PAGE_CYCLE, true),
        ),
    )

    fun savePanelSettings(settings: PanelSettings) {
        putPanelSettings(settingsPrefs.edit(), sanitizePanelSettings(settings)).apply()
    }

    private fun putPanelSettings(
        editor: SharedPreferences.Editor,
        safe: PanelSettings,
    ): SharedPreferences.Editor = editor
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
        .putString(KEY_WARNING_COLOUR, formatHexColour(safe.warningColour))
        .putString(KEY_CRITICAL_COLOUR, formatHexColour(safe.criticalColour))
        .putBoolean(KEY_PAGE_CYCLE, safe.pageCycleEnabled)
        .also {
            // Absent is no custom accent; a preset pick removes the
            // key rather than storing a colour nobody chose.
            val custom = safe.customAccent
            if (custom == null) {
                it.remove(KEY_CUSTOM_ACCENT)
            } else {
                it.putString(KEY_CUSTOM_ACCENT, formatHexColour(custom))
            }
            val startId = safe.startPageId
            if (startId == null) it.remove(KEY_START_PAGE_ID)
            else it.putString(KEY_START_PAGE_ID, startId)
        }

    /**
     * The top-processes sort, kept apart from the settings screen's
     * draft: it is tapped in its card, so it is stored the moment it
     * changes and a cancelled dialog can never take it back.
     */
    /**
     * The saved layout, or the shipped panel with the old picker
     * choices migrated in. The picker selections stay in settings
     * storage as that migration's source and the reset's starting
     * point; the layout itself is one versioned string apart from
     * them (data/LayoutCodec.kt), so Settings Save can never wipe it.
     */
    fun panelLayouts(settings: PanelSettings): PanelLayouts = decodePanelLayouts(
        settingsPrefs.getString(KEY_LAYOUT, null),
        defaultPanelLayouts(settings.controlIds, settings.homeShortcutIds),
    )

    fun savePanelLayouts(layouts: PanelLayouts) {
        settingsPrefs.edit().putString(KEY_LAYOUT, encodePanelLayouts(layouts)).apply()
    }

    /**
     * The editor-sync mark for [baseUrl], apart from the settings and
     * layout it describes. A mark kept for any other address is no
     * mark at all, belt to unpairing's braces: this phone starts as
     * the source of truth with every PC it pairs with.
     */
    fun syncMark(baseUrl: String): SyncMark {
        if (settingsPrefs.getString(KEY_SYNC_URL, null) != baseUrl) return SyncMark()
        val revision = settingsPrefs.getLong(KEY_SYNC_REVISION, 0L)
        val hash = settingsPrefs.getString(KEY_SYNC_HASH, null)
            ?.takeIf { it.length == 64 && it.all { c -> c in '0'..'9' || c in 'a'..'f' } }
        return if (revision >= 1L && hash != null) SyncMark(revision, hash) else SyncMark()
    }

    fun saveSyncMark(baseUrl: String, mark: SyncMark) {
        putSyncMark(settingsPrefs.edit(), baseUrl, mark).apply()
    }

    /**
     * One validated editor document applied whole: settings, layout
     * and the sync mark in a single settings edit, the name with them.
     * Nothing here is called with a document that did not validate
     * entire (data/PanelConfig.kt), and the pairing, its token and
     * the process sort are not the editor's to touch.
     */
    fun saveSyncedConfig(baseUrl: String, config: PanelConfig, mark: SyncMark) {
        val editor = settingsPrefs.edit()
        putPanelSettings(editor, sanitizePanelSettings(config.settings))
        editor.putString(KEY_LAYOUT, encodePanelLayouts(config.layout))
        putSyncMark(editor, baseUrl, mark).apply()
        saveFirstName(config.name)
    }

    private fun putSyncMark(
        editor: SharedPreferences.Editor,
        baseUrl: String,
        mark: SyncMark,
    ): SharedPreferences.Editor = editor
        .putString(KEY_SYNC_URL, baseUrl)
        .putLong(KEY_SYNC_REVISION, mark.revision)
        .also {
            val hash = mark.hash
            if (hash == null) it.remove(KEY_SYNC_HASH) else it.putString(KEY_SYNC_HASH, hash)
        }

    fun processSort(): ProcessSort =
        processSortFromStored(settingsPrefs.getString(KEY_PROCESS_SORT, null))

    fun saveProcessSort(sort: ProcessSort) {
        settingsPrefs.edit().putString(KEY_PROCESS_SORT, sort.name).apply()
    }

    // Local to this phone, like the process sort: never in the synced
    // panel config, so an agent that has never heard of it is fine.
    fun networkRateUnit(): NetworkRateUnit =
        networkRateUnitFromStored(settingsPrefs.getString(KEY_NETWORK_RATE_UNIT, null))

    fun saveNetworkRateUnit(unit: NetworkRateUnit) {
        settingsPrefs.edit().putString(KEY_NETWORK_RATE_UNIT, unit.name).apply()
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
        const val KEY_NETWORK_RATE_UNIT = "networkRateUnit"
        const val KEY_LAYOUT = "panelLayoutV1"
        const val KEY_GITHUB_REPO = "githubRepo"
        const val KEY_ACCENT = "accentColour"
        const val KEY_THEME = "deckTheme"
        const val KEY_CORNERS = "cardCorners"
        const val KEY_TEXT_SIZE = "panelTextSize"
        const val KEY_START_PAGE = "startPage"
        const val KEY_START_PAGE_ID = "startPageId"
        const val KEY_HEADER_BATTERY = "showHeaderBattery"
        const val KEY_HEADER_PC = "showHeaderPcName"
        const val KEY_HEADER_CONNECTION = "showHeaderConnection"
        const val KEY_DIM_LEVEL = "idleDimLevel"
        const val KEY_ALERT_THRESHOLD = "alertThreshold"
        const val KEY_CLOCK_DATE = "showClockDate"
        const val KEY_GITHUB_CI_SHOWN = "showGitHubCi"
        const val KEY_WARNING_COLOUR = "warningColour"
        const val KEY_CRITICAL_COLOUR = "criticalColour"
        const val KEY_PAGE_CYCLE = "pageCycleEnabled"
        const val KEY_CUSTOM_ACCENT = "customAccent"
        const val KEY_SYNC_URL = "panelConfigSyncUrl"
        const val KEY_SYNC_REVISION = "panelConfigSyncRevision"
        const val KEY_SYNC_HASH = "panelConfigSyncHash"
    }
}
