package com.rayed.deck.data

import com.rayed.deck.util.DEFAULT_ELEMENT_SCALE
import com.rayed.deck.util.ElementOffset
import com.rayed.deck.util.ExtraPage
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.LAYOUT_VERSION
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.SliderOrientation
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.StatStyle
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.CORE_PAGE_KEYS
import com.rayed.deck.util.validExtraPages
import com.rayed.deck.util.validPageStructure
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
 *
 * The v0.7 cards ride the same version too: kinds GPU and
 * APP_VOLUME with no config of their own, and a GPU stat metric in
 * the styles its real history can wear. New layouts holding them
 * need v0.7 on both sides, and the refusal is always whole: a kind
 * or metric this panel does not know — on any tile, not only a stat
 * — costs the page here and the whole document in sync, never a
 * tile silently dropped or a metric quietly read as another one.
 * The shipped pages are unchanged; the new cards are the user's to
 * add.
 *
 * A tile's own colours (themeAccent, themeBackground, themeText), its
 * icon treatment (iconThemed, absent for the themed default), the
 * Shortcuts card's button logos (shortcutLogoIds) and its moved
 * elements (elementOffsets) ride the same version the same way: a
 * layout written before them has none, and an unusable colour, logo id
 * or offset is dropped by validation to the deck theme or the default
 * place, never the page. No tile has a maximum size any more — the
 * grid is the only cap — so a whole-page tile needs v0.7.1 on both
 * sides, refused whole by an older one rather than trimmed.
 *
 * v0.7.8 rides the same version the same way: an element's absolute
 * widthCellsCenti/heightCellsCenti (both or neither, beside the
 * legacy permille an older layout keeps), a slider tile's optional
 * sliderOrientation, and the BRIGHTNESS_MIXER kind. A present
 * orientation this panel does not know costs its page whole, like a
 * metric; an absolute size in any other shape costs only its offset
 * entry, like every unusable offset before it. The synced document
 * reads through this same codec, so panel-config validation mirrors
 * storage field for field.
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
    .apply {
        // Absent when there are none, so an older layout is unchanged.
        // Deleted keys in core order, so both sides hash one shape.
        if (layouts.deletedCorePages.isNotEmpty()) {
            put(
                "deletedCorePages",
                JSONArray(CORE_PAGE_KEYS.filter { it in layouts.deletedCorePages }),
            )
        }
        if (layouts.corePageNames.isNotEmpty()) {
            put(
                "corePageNames",
                JSONObject().apply {
                    CORE_PAGE_KEYS.forEach { key ->
                        layouts.corePageNames[key]?.let { put(key, it) }
                    }
                },
            )
        }
        if (layouts.extraPages.isNotEmpty()) {
            put(
                "extraPages",
                JSONArray().apply {
                    layouts.extraPages.forEach { page ->
                        put(
                            JSONObject()
                                .put("id", page.id)
                                .put("name", page.name)
                                .put("tiles", encodePage(page.layout)),
                        )
                    }
                },
            )
        }
    }

/** Extra pages whole or null; absent is simply none. */
private fun decodeExtraPages(root: JSONObject): List<ExtraPage>? {
    val raw = root.opt("extraPages") ?: return emptyList()
    if (raw == JSONObject.NULL) return emptyList()
    val array = raw as? JSONArray ?: return null
    val pages = mutableListOf<ExtraPage>()
    for (index in 0 until array.length()) {
        val item = array.optJSONObject(index) ?: return null
        val id = item.stringOrNull("id") ?: return null
        val name = item.stringOrNull("name") ?: return null
        val layout = decodePage(item.optJSONArray("tiles")) ?: return null
        pages += ExtraPage(id, name, layout)
    }
    return validExtraPages(pages)
}

/** Deleted core keys whole or null; absent is none, duplicates refuse. */
private fun decodeDeletedCorePages(root: JSONObject): Set<String>? {
    val raw = root.opt("deletedCorePages") ?: return emptySet()
    val array = raw as? JSONArray ?: return null
    val keys = (0 until array.length()).map {
        array.opt(it) as? String ?: return null
    }
    if (keys.toSet().size != keys.size) return null
    return keys.toSet()
}

/** Custom core names whole or null; absent is the shipped names. */
private fun decodeCorePageNames(root: JSONObject): Map<String, String>? {
    val raw = root.opt("corePageNames") ?: return emptyMap()
    val obj = raw as? JSONObject ?: return null
    return obj.keys().asSequence().associateWith { key ->
        obj.opt(key) as? String ?: return null
    }
}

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
    val stored = PanelLayouts(
        system = page("system", PanelPage.SYSTEM),
        home = page("home", PanelPage.HOME),
        controls = page("controls", PanelPage.CONTROLS),
        // This phone's own corrupt extras cost only the extras.
        extraPages = decodeExtraPages(root) ?: emptyList(),
        deletedCorePages = decodeDeletedCorePages(root) ?: emptySet(),
        corePageNames = decodeCorePageNames(root) ?: emptyMap(),
    )
    // Safe storage fallback: an unusable page structure (unknown or
    // duplicate keys, no visible page, over the total cap) loses the
    // deletions/names first, then the extras, never the panel whole.
    return validPageStructure(stored)
        ?: validPageStructure(
            stored.copy(deletedCorePages = emptySet(), corePageNames = emptyMap()),
        )
        ?: stored.copy(
            extraPages = emptyList(),
            deletedCorePages = emptySet(),
            corePageNames = emptyMap(),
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
    // Unknown, duplicate or invalid page fields, and a visible
    // count outside 1..8, refuse the synced document whole.
    return validPageStructure(
        PanelLayouts(
            system = decodePage(pages.optJSONArray("system")) ?: return null,
            home = decodePage(pages.optJSONArray("home")) ?: return null,
            controls = decodePage(pages.optJSONArray("controls"))
                ?: return null,
            extraPages = decodeExtraPages(root) ?: return null,
            deletedCorePages = decodeDeletedCorePages(root) ?: return null,
            corePageNames = decodeCorePageNames(root) ?: return null,
        ),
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
                    config.displayId?.let { put("displayId", it) }
                    config.displayLabel?.let { put("displayLabel", it) }
                    config.taskbarId?.let { put("taskbarId", it) }
                    config.taskbarLabel?.let { put("taskbarLabel", it) }
                    config.controlId?.let { put("controlId", it) }
                    config.sliderOrientation?.let { put("sliderOrientation", it.name) }
                    if (config.shortcutIds.isNotEmpty()) {
                        put("shortcutIds", JSONArray(config.shortcutIds))
                    }
                    config.titleOverride?.let { put("titleOverride", it) }
                    config.subtitleOverride?.let { put("subtitleOverride", it) }
                    if (config.shortcutLabels.isNotEmpty()) {
                        put("shortcutLabels", JSONArray(config.shortcutLabels))
                    }
                    config.themeAccent?.let { put("themeAccent", it) }
                    config.themeBackground?.let { put("themeBackground", it) }
                    config.themeText?.let { put("themeText", it) }
                    // Absent is the themed default both sides read.
                    if (!config.iconThemed) put("iconThemed", false)
                    if (config.shortcutLogoIds.isNotEmpty()) {
                        put("shortcutLogoIds", JSONArray(config.shortcutLogoIds))
                    }
                    if (config.elementOffsets.isNotEmpty()) {
                        put(
                            "elementOffsets",
                            JSONArray().apply {
                                config.elementOffsets.forEach { offset ->
                                    put(
                                        JSONObject()
                                            .put("id", offset.id)
                                            .put("x", offset.x)
                                            .put("y", offset.y)
                                            .apply {
                                                // Absent is the default scale.
                                                if (offset.scaleX != DEFAULT_ELEMENT_SCALE) {
                                                    put("scaleX", offset.scaleX)
                                                }
                                                if (offset.scaleY != DEFAULT_ELEMENT_SCALE) {
                                                    put("scaleY", offset.scaleY)
                                                }
                                                // Absolute cells, both or neither.
                                                offset.widthCellsCenti?.let {
                                                    put("widthCellsCenti", it)
                                                }
                                                offset.heightCellsCenti?.let {
                                                    put("heightCellsCenti", it)
                                                }
                                            },
                                    )
                                }
                            },
                        )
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
        // A metric or style that is present must be one this panel
        // knows, whatever the kind: a newer panel's tile is refused
        // with its page whole, never dropped or read as a plain
        // number nobody chose. Absent is the ordinary older writing.
        val stat = when (val raw = item.opt("stat")) {
            null, JSONObject.NULL -> null
            else -> StatMetric.entries.firstOrNull { it.name == raw } ?: return null
        }
        val style = when (val raw = item.opt("style")) {
            null, JSONObject.NULL -> null
            else -> StatStyle.entries.firstOrNull { it.name == raw } ?: return null
        }
        // The same for a slider orientation: present must be known.
        val sliderOrientation = when (val raw = item.opt("sliderOrientation")) {
            null, JSONObject.NULL -> null
            else -> SliderOrientation.entries.firstOrNull { it.name == raw }
                ?: return null
        }
        tiles += PanelTile(
            id = item.optString("id"),
            kind = kind,
            rect = GridRect(column, row, width, height),
            config = TileConfig(
                actionId = item.stringOrNull("actionId"),
                label = item.stringOrNull("label"),
                icon = item.stringOrNull("icon"),
                logoId = item.stringOrNull("logoId"),
                stat = stat,
                style = style,
                drive = item.stringOrNull("drive"),
                note = item.stringOrNull("note"),
                appId = item.stringOrNull("appId"),
                appLabel = item.stringOrNull("appLabel"),
                commandId = item.stringOrNull("commandId"),
                commandLabel = item.stringOrNull("commandLabel"),
                commandDetail = item.stringOrNull("commandDetail"),
                displayId = item.stringOrNull("displayId"),
                displayLabel = item.stringOrNull("displayLabel"),
                taskbarId = item.stringOrNull("taskbarId"),
                taskbarLabel = item.stringOrNull("taskbarLabel"),
                controlId = item.stringOrNull("controlId"),
                sliderOrientation = sliderOrientation,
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
                themeAccent = item.stringOrNull("themeAccent"),
                themeBackground = item.stringOrNull("themeBackground"),
                themeText = item.stringOrNull("themeText"),
                // Only a real boolean moves it; anything else is the
                // themed default an absent field means.
                iconThemed = item.opt("iconThemed") as? Boolean ?: true,
                shortcutLogoIds = item.optJSONArray("shortcutLogoIds")?.let { ids ->
                    (0 until ids.length()).map { ids.opt(it) as? String ?: "" }
                }.orEmpty(),
                // An entry that is not an object with a string id and
                // whole-number offsets is simply not an offset;
                // validation holds the rest to the kind and the bounds.
                elementOffsets = item.optJSONArray("elementOffsets")?.let { offsets ->
                    (0 until offsets.length()).mapNotNull { place ->
                        val entry = offsets.optJSONObject(place) ?: return@mapNotNull null
                        val id = entry.stringOrNull("id") ?: return@mapNotNull null
                        val x = entry.intOrNull("x") ?: return@mapNotNull null
                        val y = entry.intOrNull("y") ?: return@mapNotNull null
                        // A present scale must be a whole number; an
                        // unusable one costs only this entry.
                        val scaleX = if (entry.has("scaleX")) {
                            entry.intOrNull("scaleX") ?: return@mapNotNull null
                        } else {
                            DEFAULT_ELEMENT_SCALE
                        }
                        val scaleY = if (entry.has("scaleY")) {
                            entry.intOrNull("scaleY") ?: return@mapNotNull null
                        } else {
                            DEFAULT_ELEMENT_SCALE
                        }
                        // Absolute cells are both or neither, each a
                        // whole number; any other shape costs only
                        // this entry, and validation holds the pair
                        // to the stored bounds.
                        val widthCells = if (entry.has("widthCellsCenti")) {
                            entry.intOrNull("widthCellsCenti") ?: return@mapNotNull null
                        } else {
                            null
                        }
                        val heightCells = if (entry.has("heightCellsCenti")) {
                            entry.intOrNull("heightCellsCenti") ?: return@mapNotNull null
                        } else {
                            null
                        }
                        if ((widthCells == null) != (heightCells == null)) {
                            return@mapNotNull null
                        }
                        ElementOffset(
                            id, x, y, scaleX, scaleY, widthCells, heightCells,
                        )
                    }
                }.orEmpty(),
            ),
        )
    }
    return validPageLayout(tiles)
}

private fun JSONObject.intOrNull(name: String): Int? =
    (opt(name) as? Number)?.takeIf { it.toDouble() == it.toInt().toDouble() }?.toInt()

private fun JSONObject.stringOrNull(name: String): String? = opt(name) as? String
