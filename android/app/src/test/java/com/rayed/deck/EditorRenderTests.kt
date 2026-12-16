package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.net.EDITOR_RENDER_RETRY_MS
import com.rayed.deck.net.EditorRenderTracker
import com.rayed.deck.net.RenderedElement
import com.rayed.deck.net.RenderedTileBounds
import com.rayed.deck.net.editorRenderCompleteBody
import com.rayed.deck.net.parseEditorRenderRequest
import com.rayed.deck.net.renderTileAcceptable
import com.rayed.deck.net.renderedElement
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.defaultPanelLayouts
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class EditorRenderTests {

    private val id = "a".repeat(64)

    private fun body(): JSONObject = JSONObject()
        .put("version", 1)
        .put("id", id)
        .put("page", "home")
        .put(
            "config",
            encodePanelConfig(
                PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()),
            ),
        )

    @Test
    fun `a request validates whole`() {
        val request = parseEditorRenderRequest(body().toString())!!
        assertEquals(id, request.id)
        assertEquals("home", request.page)
        assertEquals("Rayed", request.config.name)
        assertTrue(request.config.layout.home.tiles.isNotEmpty())
    }

    @Test
    fun `a bad version id page or config is no request`() {
        assertNull(parseEditorRenderRequest(body().put("version", 2).toString()))
        assertNull(parseEditorRenderRequest(body().put("version", 1.5).toString()))
        assertNull(parseEditorRenderRequest(body().put("id", "A".repeat(64)).toString()))
        assertNull(parseEditorRenderRequest(body().put("id", "../x").toString()))
        assertNull(parseEditorRenderRequest(body().put("page", "elsewhere").toString()))
        assertNull(parseEditorRenderRequest(body().put("config", JSONObject()).toString()))
        assertNull(parseEditorRenderRequest("not json"))
    }

    @Test
    fun `element bounds are permille and clamped to the contract`() {
        assertEquals(
            RenderedElement("title", 100, 250, 500, 100),
            renderedElement("title", 40f, 50f, 200, 20, 400, 200),
        )
        val moved = renderedElement("graph", -900f, 900f, 2000, 2000, 400, 200)!!
        assertEquals(-2250, moved.x)
        assertEquals(4000, moved.y)
        // v0.7.8: an absolute box may be six tile widths; 8000 is the cap.
        assertEquals(5000, moved.width)
        assertNull(renderedElement("", 0f, 0f, 1, 1, 400, 200))
        assertNull(renderedElement("x".repeat(33), 0f, 0f, 1, 1, 400, 200))
        assertNull(renderedElement("title", 0f, 0f, 1, 1, 0, 200))
    }

    @Test
    fun `tile caps match the agent`() {
        assertTrue(renderTileAcceptable(2400, 1000, 500_000))
        assertFalse(renderTileAcceptable(0, 100, 10))
        assertFalse(renderTileAcceptable(4097, 100, 10))
        assertFalse(renderTileAcceptable(3000, 3000, 10))
        assertFalse(renderTileAcceptable(100, 100, 2 * 1024 * 1024 + 1))
        assertFalse(renderTileAcceptable(100, 100, 0))
    }

    @Test
    fun `completion keeps page order and bounds`() {
        val root = JSONObject(
            editorRenderCompleteBody(
                listOf(
                    RenderedTileBounds(
                        "home.clock", 400, 200,
                        listOf(RenderedElement("title", 10, 20, 300, 100)),
                    ),
                    RenderedTileBounds("home.cpu", 300, 200, emptyList()),
                ),
            ),
        )
        assertEquals(1, root.getInt("version"))
        val tiles = root.getJSONArray("tiles")
        assertEquals("home.clock", tiles.getJSONObject(0).getString("id"))
        assertEquals(400, tiles.getJSONObject(0).getInt("widthPx"))
        assertEquals(
            "title",
            tiles.getJSONObject(0).getJSONArray("elements")
                .getJSONObject(0).getString("id"),
        )
        assertEquals("home.cpu", tiles.getJSONObject(1).getString("id"))
        assertEquals(
            0,
            JSONObject(editorRenderCompleteBody(emptyList()))
                .getJSONArray("tiles").length(),
        )
    }

    @Test
    fun `the tracker dedupes backs off and welcomes a new draft`() {
        val tracker = EditorRenderTracker()
        assertTrue(tracker.begin(id, 0))
        assertFalse(tracker.begin(id, 1))
        tracker.failed(id, 100)
        assertFalse(tracker.begin(id, 100 + EDITOR_RENDER_RETRY_MS - 1))
        assertTrue(tracker.begin("b".repeat(64), 101))
        tracker.succeeded("b".repeat(64))
        assertFalse(tracker.begin("b".repeat(64), 200))
        assertTrue(tracker.begin(id, 100 + EDITOR_RENDER_RETRY_MS))
        tracker.abandoned(id)
        assertFalse(tracker.begin(id, 999_999))
    }
}
