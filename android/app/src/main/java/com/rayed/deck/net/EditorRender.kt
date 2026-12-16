package com.rayed.deck.net

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.util.CORE_PAGE_KEYS
import com.rayed.deck.util.isExtraPageId
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import kotlin.math.roundToInt

/**
 * The PC editor's phone-rendered preview, phone half of the wire.
 *
 * The agent holds one draft render request per paired device; this
 * phone polls it beside its ordinary polling, renders only ol-deck's
 * own Compose tiles in the static sample values (ui/EditorRenderHost.kt)
 * and uploads one PNG a tile with the element bounds measured while
 * drawing it. The draft is never applied to the live panel, nothing
 * is streamed, and no other app or device surface is ever involved.
 */

const val EDITOR_RENDER_VERSION = 1
const val MAX_RENDER_TILE_BYTES = 2 * 1_024 * 1_024
const val MAX_RENDER_COMPLETE_BYTES = 64 * 1_024
const val MAX_RENDER_DIMENSION = 4_096
const val MAX_RENDER_PIXELS = 6_000_000
const val MAX_RENDER_ELEMENTS = 24

/** A failed render waits this long before the same id is tried again. */
const val EDITOR_RENDER_RETRY_MS = 10_000L

data class EditorRenderRequest(
    val id: String,
    /** A core page key or an extra page id (v0.7.5). */
    val page: String,
    val config: PanelConfig,
)

/** One element measured inside its tile, permille of the tile's size. */
data class RenderedElement(
    val id: String,
    val x: Int,
    val y: Int,
    val width: Int,
    val height: Int,
)

data class RenderedTileBounds(
    val id: String,
    val widthPx: Int,
    val heightPx: Int,
    val elements: List<RenderedElement>,
)

private val RENDER_ID = Regex("[0-9a-f]{64}")

fun isEditorRenderId(id: String): Boolean = RENDER_ID.matches(id)

/**
 * One request whole or not at all: the known version, an opaque
 * 64-hex id, a known page, and a config document that passes the
 * same atomic validation a synced save does.
 */
fun parseEditorRenderRequest(body: String): EditorRenderRequest? {
    val root = try {
        JSONObject(body)
    } catch (_: JSONException) {
        return null
    }
    if (root.opt("version") !is Number ||
        root.optInt("version", -1) != EDITOR_RENDER_VERSION ||
        root.optDouble("version") != EDITOR_RENDER_VERSION.toDouble()
    ) {
        return null
    }
    val id = (root.opt("id") as? String)?.takeIf(::isEditorRenderId) ?: return null
    val page = (root.opt("page") as? String)
        ?.takeIf { it in CORE_PAGE_KEYS || isExtraPageId(it) } ?: return null
    val config = root.optJSONObject("config")?.let(::decodePanelConfig) ?: return null
    // An extra page the draft does not carry is no request at all.
    if (config.layout.layoutForKey(page) == null) return null
    return EditorRenderRequest(id, page, config)
}

/**
 * Measured pixels to the contract's permille, clamped to the bounds
 * the agent checks. A place may be negative or past the tile — an
 * element moved partly out is real — but never unbounded. A size
 * may reach 8000 permille (v0.7.8): an absolute element can be a
 * whole 48 cells wide on an 8-cell tile, and its hotspot must be
 * the box really drawn, not the old legacy ceiling.
 */
fun renderedElement(
    id: String,
    leftPx: Float,
    topPx: Float,
    widthPx: Int,
    heightPx: Int,
    tileWidthPx: Int,
    tileHeightPx: Int,
): RenderedElement? {
    if (id.isEmpty() || id.length > 32 || tileWidthPx <= 0 || tileHeightPx <= 0) return null
    return RenderedElement(
        id = id,
        x = (leftPx / tileWidthPx * 1000f).roundToInt().coerceIn(-3000, 4000),
        y = (topPx / tileHeightPx * 1000f).roundToInt().coerceIn(-3000, 4000),
        width = (widthPx.toFloat() / tileWidthPx * 1000f).roundToInt().coerceIn(0, 8000),
        height = (heightPx.toFloat() / tileHeightPx * 1000f).roundToInt().coerceIn(0, 8000),
    )
}

/** Whether a rendered picture is inside the shared caps. */
fun renderTileAcceptable(widthPx: Int, heightPx: Int, bytes: Int): Boolean =
    widthPx in 1..MAX_RENDER_DIMENSION && heightPx in 1..MAX_RENDER_DIMENSION &&
        widthPx.toLong() * heightPx <= MAX_RENDER_PIXELS &&
        bytes in 1..MAX_RENDER_TILE_BYTES

/** The completion body, tiles in request page order. */
fun editorRenderCompleteBody(tiles: List<RenderedTileBounds>): String =
    JSONObject()
        .put("version", EDITOR_RENDER_VERSION)
        .put(
            "tiles",
            JSONArray().apply {
                tiles.forEach { tile ->
                    put(
                        JSONObject()
                            .put("id", tile.id)
                            .put("widthPx", tile.widthPx)
                            .put("heightPx", tile.heightPx)
                            .put(
                                "elements",
                                JSONArray().apply {
                                    tile.elements.take(MAX_RENDER_ELEMENTS).forEach { element ->
                                        put(
                                            JSONObject()
                                                .put("id", element.id)
                                                .put("x", element.x)
                                                .put("y", element.y)
                                                .put("width", element.width)
                                                .put("height", element.height),
                                        )
                                    }
                                },
                            ),
                    )
                }
            },
        )
        .toString()

/**
 * Which request ids this session has finished or is backing off from,
 * so a once-a-second poll never renders the same draft twice and a
 * failure never spins. A new id is always welcome at once.
 */
class EditorRenderTracker {
    private var doneId: String? = null
    private var failedId: String? = null
    private var failedAtMs: Long = 0L
    private var inFlightId: String? = null

    fun begin(id: String, nowMs: Long): Boolean {
        if (id == doneId || id == inFlightId) return false
        if (id == failedId && nowMs - failedAtMs < EDITOR_RENDER_RETRY_MS) return false
        inFlightId = id
        return true
    }

    fun succeeded(id: String) {
        if (inFlightId == id) inFlightId = null
        doneId = id
        if (failedId == id) failedId = null
    }

    fun failed(id: String, nowMs: Long) {
        if (inFlightId == id) inFlightId = null
        failedId = id
        failedAtMs = nowMs
    }

    /** The editor moved on (404): not a failure to back off from. */
    fun abandoned(id: String) {
        if (inFlightId == id) inFlightId = null
        doneId = id
    }
}
