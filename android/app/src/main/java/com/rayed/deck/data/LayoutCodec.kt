package com.rayed.deck.data

import com.rayed.deck.util.GridRect
import com.rayed.deck.util.LAYOUT_VERSION
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.validPageLayout
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * The saved layout as one versioned JSON string, apart from the panel
 * settings: Settings Save rebuilds that object field by field and must
 * never be able to wipe a layout stored inside it.
 *
 * Reading is per page and atomic. A page that is corrupt, overlapping,
 * out of bounds or claiming a tile this panel does not understand falls
 * back to that page's default whole, and the other pages are kept. A
 * future version reads as defaults in memory; the stored value is only
 * ever replaced when the user saves an edit, never on a read.
 *
 * A tile's phone-picked logo rides along as one optional opaque id
 * in the same version: a layout written before logos simply has
 * none, an older phone ignores the field, and a malformed id is
 * dropped by validation rather than costing the page. The image
 * itself is a private file named from that id (data/TileLogoStore.kt);
 * a missing or corrupt one falls back to the drawn or PC icon.
 *
 * Text renamed in the PC editor rides the same way, in the same
 * version: optional titleOverride, subtitleOverride and, on the
 * Shortcuts card, shortcutLabels. A layout written before them has
 * none, an older phone ignores the fields, and an unusable override
 * is dropped by validation to the default text, never the page.
 *
 * A command tile rides the same version too: kind COMMAND with an
 * opaque commandId, its commandLabel and an optional commandDetail,
 * plus the icon, logo and renamed text any launch tile may carry.
 * A layout written before commands simply has none. An older phone
 * does not know the kind, so a page holding one falls back whole on
 * that version — the honest limit of a new kind, and why the phone
 * and agent move together.
 *
 * Any card on any page, any number of times, changed no shape at
 * all: the same version, kinds and fields, with only the old
 * page-ownership and one-of-each checks gone from validation. An
 * older agent still makes those checks and refuses such a synced
 * document whole with 400; the phone keeps its layout locally and
 * does not offer that document again until it changes
 * (data/PanelConfigSync.kt), so nothing is dropped or half-synced.
 */

fun encodePanelLayouts(layouts: PanelLayouts): String =
    encodePanelLayoutsJson(layouts).toString()

/** The layout as an object, for the synced config document. */
fun encodePanelLayoutsJson(layouts: PanelLayouts): JSONObject = JSONObject()
    .put("version", LAYOUT_VERSION)
    .put(
        "pages",
        JSONObject()
            .put("system", encodePage(layouts.system))
            .put("home", encodePage(layouts.home))
            .put("controls", encodePage(layouts.controls)),
    )

fun decodePanelLayouts(raw: String?, defaults: PanelLayouts): PanelLayouts {
    if (raw.isNullOrBlank()) return defaults
    val root = try {
        JSONObject(raw)
    } catch (_: JSONException) {
        return defaults
    }
    if (root.optInt("version", -1) != LAYOUT_VERSION) return defaults
    val pages = root.optJSONObject("pages") ?: return defaults
    fun page(name: String, panelPage: PanelPage): PageLayout =
        decodePage(pages.optJSONArray(name)) ?: defaults.page(panelPage)
    return PanelLayouts(
        system = page("system", PanelPage.SYSTEM),
        home = page("home", PanelPage.HOME),
        controls = page("controls", PanelPage.CONTROLS),
    )
}

/**
 * A layout from the PC editor, whole or not at all: the right version,
 * all three pages present, and every page valid. Storage reading may
 * fall back per page because it is this phone's own older writing; a
 * synced document may not, because a corrupt page quietly becoming
 * the shipped default would be exactly the wipe sync must never do.
 */
fun decodePanelLayoutsStrict(root: JSONObject): PanelLayouts? {
    // Numbers must be numbers here too, not a string "1" optInt coerced.
    if (root.intOrNull("version") != LAYOUT_VERSION) return null
    val pages = root.optJSONObject("pages") ?: return null
    return PanelLayouts(
        system = decodePage(pages.optJSONArray("system")) ?: return null,
        home = decodePage(pages.optJSONArray("home")) ?: return null,
        controls = decodePage(pages.optJSONArray("controls"))
            ?: return null,
    )
}

private fun encodePage(layout: PageLayout): JSONArray = JSONArray().apply {
    layout.tiles.forEach { tile ->
        val config = tile.config
        put(
            JSONObject()
                .put("id", tile.id)
                .put("kind", tile.kind.name)
                .put("column", tile.rect.column)
                .put("row", tile.rect.row)
                .put("width", tile.rect.width)
                .put("height", tile.rect.height)
                .apply {
                    config.actionId?.let { put("actionId", it) }
                    config.label?.let { put("label", it) }
                    config.icon?.let { put("icon", it) }
                    config.logoId?.let { put("logoId", it) }
                    config.stat?.let { put("stat", it.name) }
                    config.style?.let { put("style", it.name) }
                    config.drive?.let { put("drive", it) }
                    config.note?.let { put("note", it) }
                    config.appId?.let { put("appId", it) }
                    config.appLabel?.let { put("appLabel", it) }
                    config.commandId?.let { put("commandId", it) }
                    config.commandLabel?.let { put("commandLabel", it) }
                    config.commandDetail?.let { put("commandDetail", it) }
                    if (config.shortcutIds.isNotEmpty()) {
                        put("shortcutIds", JSONArray(config.shortcutIds))
                    }
                    config.titleOverride?.let { put("titleOverride", it) }
                    config.subtitleOverride?.let { put("subtitleOverride", it) }
                    if (config.shortcutLabels.isNotEmpty()) {
                        put("shortcutLabels", JSONArray(config.shortcutLabels))
                    }
                },
        )
    }
}

private fun decodePage(raw: JSONArray?): PageLayout? {
    raw ?: return null
    val tiles = mutableListOf<PanelTile>()
    for (index in 0 until raw.length()) {
        val item = raw.optJSONObject(index) ?: return null
        val kind = TileKind.entries.firstOrNull { it.name == item.optString("kind") }
            ?: return null
        // Numbers must be numbers: a string column is a layout nobody
        // here wrote, and the page falls back rather than guessing.
        val column = item.intOrNull("column") ?: return null
        val row = item.intOrNull("row") ?: return null
        val width = item.intOrNull("width") ?: return null
        val height = item.intOrNull("height") ?: return null
        tiles += PanelTile(
            id = item.optString("id"),
            kind = kind,
            rect = GridRect(column, row, width, height),
            config = TileConfig(
                actionId = item.stringOrNull("actionId"),
                label = item.stringOrNull("label"),
                icon = item.stringOrNull("icon"),
                logoId = item.stringOrNull("logoId"),
                stat = StatMetric.entries.firstOrNull {
                    it.name == item.optString("stat")
                },
                style = StatStyle.entries.firstOrNull {
                    it.name == item.optString("style")
                },
                drive = item.stringOrNull("drive"),
                note = item.stringOrNull("note"),
                appId = item.stringOrNull("appId"),
                appLabel = item.stringOrNull("appLabel"),
                commandId = item.stringOrNull("commandId"),
                commandLabel = item.stringOrNull("commandLabel"),
                commandDetail = item.stringOrNull("commandDetail"),
                shortcutIds = item.optJSONArray("shortcutIds")?.let { ids ->
                    (0 until ids.length()).map { ids.optString(it) }
                }.orEmpty(),
                titleOverride = item.stringOrNull("titleOverride"),
                subtitleOverride = item.stringOrNull("subtitleOverride"),
                // A non-string entry is a blank, which validation
                // reads as that button's default.
                shortcutLabels = item.optJSONArray("shortcutLabels")?.let { labels ->
                    (0 until labels.length()).map { labels.opt(it) as? String ?: "" }
                }.orEmpty(),
            ),
        )
    }
    return validPageLayout(tiles)
}

private fun JSONObject.intOrNull(name: String): Int? =
    (opt(name) as? Number)?.takeIf { it.toDouble() == it.toInt().toDouble() }?.toInt()

private fun JSONObject.stringOrNull(name: String): String? = opt(name) as? String
