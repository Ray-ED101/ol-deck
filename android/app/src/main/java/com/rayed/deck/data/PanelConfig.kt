package com.rayed.deck.data

import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.isValidFirstName
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.validExtraPages
import com.rayed.deck.util.validPageStructure
import com.rayed.deck.util.validPageLayout
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.security.MessageDigest

/**
 * The one config document the phone and the PC editor exchange, and
 * the revision bookkeeping around it.
 *
 * The document is the first name, the whole layout in its existing
 * JSON shape (data/LayoutCodec.kt), and every panel setting, in
 * version 1 of exactly this shape:
 *
 *     {"version":1,"name":"...","layout":{...},"settings":{...}}
 *
 * The phone is the initial source of truth: it uploads what it has,
 * the editor edits that, and an editor save comes back as a pending
 * document the phone applies and acknowledges. Revisions are the
 * agent's; the phone remembers only the revision it last synced and
 * a hash of the document at that revision, apart from the settings
 * and layout themselves, which is how a local change is noticed
 * without uploading on every poll.
 *
 * Reading a document is atomic. The whole thing validates — a real
 * name, all three layout pages valid, every setting present and of
 * the right type, every choice one this panel knows, every colour a
 * plain #RRGGBB — or there is no document at all. Nothing is applied
 * field by field, no page falls back to a default, and an unknown
 * choice is refused rather than quietly reset, so a corrupt or
 * future pending save can never wipe a pairing, a layout or the
 * settings. The settings then go through the same sanitising storage
 * always applies (an unoffered dim time, a repository that is not
 * "owner/repo", tile selections that are not the shipped counts), so
 * what reaches the panel is always something the panel could have
 * saved itself.
 */
data class PanelConfig(
    val name: String,
    val layout: PanelLayouts,
    val settings: PanelSettings,
    /**
     * The phone's actual landscape panel viewport, reported by the
     * phone so the PC editor's canvas is the phone's real shape rather
     * than a guess. Absent until the phone has measured itself, and
     * preserved by the PC when it saves an edited document.
     */
    val phone: PhoneDimensions? = null,
)

/** One phone viewport in pixels, with the density those pixels are at. */
data class PhoneDimensions(val widthPx: Int, val heightPx: Int, val densityDpi: Int)

/**
 * A viewport worth believing, or null: the shared bounds, both sides.
 * An invalid stored or synced phone object is absent, never a refused
 * document — the panel is the panel whatever a canvas guessed.
 */
fun cleanPhoneDimensions(raw: PhoneDimensions?): PhoneDimensions? = raw?.takeIf {
    it.widthPx in 320..6_000 && it.heightPx in 320..6_000 &&
        it.densityDpi in 72..900
}

/** The revision last synced with one PC, and the document's hash there. */
data class SyncMark(val revision: Long = 0L, val hash: String? = null)

/**
 * What the agent said, already validated: its revision and document,
 * and a pending editor save when there is one. A document that was
 * sent but did not validate is [configInvalid] or [pendingInvalid],
 * never a null that could be mistaken for "nothing there".
 */
data class RemotePanelConfig(
    val revision: Long,
    val config: PanelConfig? = null,
    val configHash: String? = null,
    val configInvalid: Boolean = false,
    val pendingRevision: Long? = null,
    val pendingConfig: PanelConfig? = null,
    val pendingHash: String? = null,
    val pendingInvalid: Boolean = false,
)

const val PANEL_CONFIG_VERSION = 1

/**
 * The shared payload cap, both ways. It is a safety bound, never a
 * placement limit anyone can reach: it sits above the largest body a
 * valid config can make — eight pages of eighteen minimum tiles (v0.7.5 raised it from 256KiB)
 * (the physical most, util/PanelLayout.kt) with 64-unit ids and every
 * text field at its limit in three-byte UTF-8, a synced document and
 * a pending one in the same answer, and that answer again with the
 * agent's encoder writing each non-ASCII UTF-16 unit as a six-byte
 * unicode escape. TilePlacementTests builds that document and
 * measures all three bodies; an ordinary document is far smaller.
 */
const val MAX_PANEL_CONFIG_BYTES = 1_024 * 1_024

/**
 * [config] as both sides would store it: the name trimmed, the layout
 * through the same validation a read applies, the settings sanitised.
 * Hashing and uploading this form is what keeps the phone's hash and
 * the hash of the document the agent hands back the same number, so
 * sync never argues with itself about a field nobody changed. A page
 * validation refuses is left as it is — the editor cannot save one,
 * and inventing a replacement here would be worse than the agent
 * refusing the upload.
 */
fun canonicalPanelConfig(config: PanelConfig): PanelConfig = PanelConfig(
    name = config.name.trim(),
    layout = PanelLayouts(
        system = validPageLayout(config.layout.system.tiles)
            ?: config.layout.system,
        home = validPageLayout(config.layout.home.tiles)
            ?: config.layout.home,
        controls = validPageLayout(config.layout.controls.tiles)
            ?: config.layout.controls,
        extraPages = validExtraPages(config.layout.extraPages)
            ?: config.layout.extraPages,
        deletedCorePages = config.layout.deletedCorePages,
        corePageNames = config.layout.corePageNames,
    ).let { validPageStructure(it) ?: it },
    settings = sanitizePanelSettings(config.settings).let { safe ->
        // A start page that no longer exists is cleared, not synced.
        if (safe.startPageId != null &&
            config.layout.extraPages.none { it.id == safe.startPageId }
        ) {
            safe.copy(startPageId = null)
        } else {
            safe
        }
    },
    phone = cleanPhoneDimensions(config.phone),
)

fun encodePanelConfig(config: PanelConfig): JSONObject {
    val safe = canonicalPanelConfig(config)
    val settings = safe.settings
    return JSONObject()
        .put("version", PANEL_CONFIG_VERSION)
        .put("name", safe.name)
        .apply {
            safe.phone?.let { phone ->
                put(
                    "phone",
                    JSONObject()
                        .put("widthPx", phone.widthPx)
                        .put("heightPx", phone.heightPx)
                        .put("densityDpi", phone.densityDpi),
                )
            }
        }
        .put("layout", encodePanelLayoutsJson(safe.layout))
        .put(
            "settings",
            JSONObject()
                .put("idleDimMinutes", settings.idleDimMinutes)
                .put("use24HourClock", settings.use24HourClock)
                .put("showClockSeconds", settings.showClockSeconds)
                .put("controlIds", JSONArray(settings.controlIds))
                .put("homeShortcutIds", JSONArray(settings.homeShortcutIds))
                .put("githubRepo", settings.githubRepo)
                .put("accent", settings.accent.name)
                .put(
                    "customAccent",
                    settings.customAccent?.let(::formatHexColour) ?: JSONObject.NULL,
                )
                .put("theme", settings.theme.name)
                .put("cardCorners", settings.cardCorners.name)
                .put("textSize", settings.textSize.name)
                .put("startPage", settings.startPage.name)
                .put("showHeaderBattery", settings.showHeaderBattery)
                .put("showHeaderPcName", settings.showHeaderPcName)
                .put("showHeaderConnection", settings.showHeaderConnection)
                .put("idleDimLevel", settings.idleDimLevel.name)
                .put("alertThreshold", settings.alertThreshold.name)
                .put("showClockDate", settings.showClockDate)
                .put("showGitHubCi", settings.showGitHubCi)
                .put("warningColour", formatHexColour(settings.warningColour))
                .put("criticalColour", formatHexColour(settings.criticalColour))
                .put("pageCycleEnabled", settings.pageCycleEnabled)
                .apply {
                    settings.startPageId?.let { put("startPageId", it) }
                },
        )
}

/** One document, whole or not at all; see the file note. */
fun decodePanelConfig(root: JSONObject): PanelConfig? {
    if (root.longOrNull("version") != PANEL_CONFIG_VERSION.toLong()) return null
    val name = (root.opt("name") as? String)?.trim()?.takeIf(::isValidFirstName)
        ?: return null
    val layout = root.optJSONObject("layout")?.let(::decodePanelLayoutsStrict)
        ?: return null
    val settings = root.optJSONObject("settings")?.let(::decodePanelSettings)
        ?: return null
    // The phone object alone may be unusable without costing the
    // document: absent, not an object, or numbers outside the shared
    // bounds are all simply no measured phone yet.
    val phone = root.optJSONObject("phone")?.let { raw ->
        val width = raw.longOrNull("widthPx")
        val height = raw.longOrNull("heightPx")
        val density = raw.longOrNull("densityDpi")
        if (width == null || height == null || density == null) {
            null
        } else {
            cleanPhoneDimensions(
                PhoneDimensions(
                    width.coerceIn(-1L, 100_000L).toInt(),
                    height.coerceIn(-1L, 100_000L).toInt(),
                    density.coerceIn(-1L, 100_000L).toInt(),
                ),
            )
        }
    }
    return PanelConfig(name, layout, settings, phone)
}

private fun decodePanelSettings(root: JSONObject): PanelSettings? {
    // A custom accent is a plain #RRGGBB or a real JSON null. A missing
    // field, a number or a malformed colour is a document nobody here
    // wrote, and the whole of it is refused.
    if (!root.has("customAccent")) return null
    val custom = root.opt("customAccent")
    val customAccent = when {
        custom == null || custom == JSONObject.NULL -> null
        custom is String -> parseHexColour(custom) ?: return null
        else -> return null
    }
    // Page cycle arrived later: absent is an old document and keeps
    // the cycling it was written under; present it is a real bool or
    // the document is refused whole, like every other bool here.
    val pageCycleEnabled = if (!root.has("pageCycleEnabled")) {
        true
    } else {
        root.booleanOrNull("pageCycleEnabled") ?: return null
    }
    return sanitizePanelSettings(
        PanelSettings(
            idleDimMinutes = root.longOrNull("idleDimMinutes")
                ?.takeIf { it in 0..1_440L }?.toInt() ?: return null,
            use24HourClock = root.booleanOrNull("use24HourClock") ?: return null,
            showClockSeconds = root.booleanOrNull("showClockSeconds") ?: return null,
            controlIds = root.stringListOrNull("controlIds") ?: return null,
            homeShortcutIds = root.stringListOrNull("homeShortcutIds") ?: return null,
            githubRepo = (root.opt("githubRepo") as? String)
                ?.takeIf { it.length <= 200 } ?: return null,
            accent = root.choiceOrNull("accent", AccentColour.entries) ?: return null,
            customAccent = customAccent,
            theme = root.choiceOrNull("theme", DeckThemeChoice.entries) ?: return null,
            cardCorners = root.choiceOrNull("cardCorners", CardCorners.entries)
                ?: return null,
            textSize = root.choiceOrNull("textSize", PanelTextSize.entries) ?: return null,
            startPage = root.choiceOrNull("startPage", PanelPage.entries) ?: return null,
            // Optional; an unusable shape is dropped by sanitising.
            startPageId = root.opt("startPageId") as? String,
            showHeaderBattery = root.booleanOrNull("showHeaderBattery") ?: return null,
            showHeaderPcName = root.booleanOrNull("showHeaderPcName") ?: return null,
            showHeaderConnection = root.booleanOrNull("showHeaderConnection")
                ?: return null,
            idleDimLevel = root.choiceOrNull("idleDimLevel", IdleDimLevel.entries)
                ?: return null,
            alertThreshold = root.choiceOrNull("alertThreshold", AlertThreshold.entries)
                ?: return null,
            showClockDate = root.booleanOrNull("showClockDate") ?: return null,
            showGitHubCi = root.booleanOrNull("showGitHubCi") ?: return null,
            warningColour = parseHexColour(root.opt("warningColour") as? String)
                ?: return null,
            criticalColour = parseHexColour(root.opt("criticalColour") as? String)
                ?: return null,
            pageCycleEnabled = pageCycleEnabled,
        ),
    )
}

/**
 * The agent's whole answer, or null when it is not that shape at all.
 * A document inside it that does not validate is reported invalid in
 * place, with its revision, so the sync decision can refuse it
 * without mistaking the PC for an empty one. A revision with no
 * document, a document at revision zero, and a pending revision and
 * document that do not arrive together are all invalid in the same
 * way; an empty agent is revision zero and no document, exactly.
 */
fun parseRemotePanelConfig(body: String): RemotePanelConfig? {
    val root = try {
        JSONObject(body)
    } catch (_: JSONException) {
        return null
    }
    val revision = root.longOrNull("revision")?.takeIf { it >= 0L } ?: return null
    if (!root.has("pendingRevision") || !root.has("config") || !root.has("pendingConfig")) {
        return null
    }
    val pendingRaw = root.opt("pendingRevision")
    val pendingRevision = if (pendingRaw == null || pendingRaw == JSONObject.NULL) {
        null
    } else {
        root.longOrNull("pendingRevision")?.takeIf { it >= 1L } ?: return null
    }
    val configJson = root.opt("config").takeIf { it != JSONObject.NULL }
    val pendingJson = root.opt("pendingConfig").takeIf { it != JSONObject.NULL }
    val config = (configJson as? JSONObject)?.let(::decodePanelConfig)
    val pending = (pendingJson as? JSONObject)?.let(::decodePanelConfig)
    return RemotePanelConfig(
        revision = revision,
        config = config,
        configHash = config?.let(::panelConfigHash),
        configInvalid = when {
            configJson == null -> revision != 0L
            else -> config == null || revision == 0L
        },
        pendingRevision = pendingRevision,
        pendingConfig = pending,
        pendingHash = pending?.let(::panelConfigHash),
        pendingInvalid = when {
            pendingRevision == null -> pendingJson != null
            pendingJson == null -> true
            else -> pending == null
        },
    )
}

/** The revision an upload or acknowledgement answer carries, if it does. */
fun parsePanelConfigRevision(body: String): Long? = try {
    JSONObject(body).longOrNull("revision")?.takeIf { it >= 1L }
} catch (_: JSONException) {
    null
}

/**
 * SHA-256 of the document in one canonical spelling — keys sorted at
 * every level — so the same document hashes the same whatever order
 * either side's JSON library happened to write it in.
 */
fun panelConfigHash(config: PanelConfig): String =
    MessageDigest.getInstance("SHA-256")
        .digest(canonicalJson(encodePanelConfig(config)).toByteArray(Charsets.UTF_8))
        .joinToString("") { "%02x".format(it) }

private fun canonicalJson(value: Any?): String = when (value) {
    null, JSONObject.NULL -> "null"
    is JSONObject -> value.keys().asSequence().toList().sorted()
        .joinToString(",", "{", "}") { key ->
            "${JSONObject.quote(key)}:${canonicalJson(value.opt(key))}"
        }
    is JSONArray -> (0 until value.length())
        .joinToString(",", "[", "]") { canonicalJson(value.opt(it)) }
    is String -> JSONObject.quote(value)
    is Boolean, is Number -> value.toString()
    else -> JSONObject.quote(value.toString())
}

/** An integral JSON number, exactly; a string or a fraction is not one. */
private fun JSONObject.longOrNull(name: String): Long? = when (val value = opt(name)) {
    is Int -> value.toLong()
    is Long -> value
    is Number -> value.toDouble()
        .takeIf { it.isFinite() && it == Math.floor(it) && Math.abs(it) <= 9.0e15 }
        ?.toLong()
    else -> null
}

private fun JSONObject.booleanOrNull(name: String): Boolean? = opt(name) as? Boolean

private fun JSONObject.stringListOrNull(name: String): List<String>? {
    val array = optJSONArray(name) ?: return null
    if (array.length() > 64) return null
    return (0 until array.length()).map {
        (array.opt(it) as? String)?.takeIf { id -> id.length <= 64 } ?: return null
    }
}

/** A choice by its exact name, or null; never a quiet default. */
private fun <T : Enum<T>> JSONObject.choiceOrNull(name: String, entries: List<T>): T? =
    (opt(name) as? String)?.let { stored -> entries.firstOrNull { it.name == stored } }
