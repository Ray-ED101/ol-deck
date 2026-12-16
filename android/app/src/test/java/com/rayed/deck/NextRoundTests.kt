package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.HARDWARE_HEADER_GAP_DP
import com.rayed.deck.util.HARDWARE_TEMPERATURE_SLOT_DP
import com.rayed.deck.util.HARDWARE_VALUE_SLOT_DP
import com.rayed.deck.util.PAGE_PILL_HALF_PITCHES
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.addExtraPage
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.deletePage
import com.rayed.deck.util.pagePillSegments
import com.rayed.deck.util.panelPageCount
import com.rayed.deck.util.panelPagePosition
import com.rayed.deck.util.panelRealPage
import com.rayed.deck.util.panelVirtualPage
import com.rayed.deck.util.renamePage
import com.rayed.deck.util.startPageIndex
import com.rayed.deck.util.tileContentScale
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** 2026-12-16 next round: any page, animated dots, hardware header. */
class NextRoundTests {

    @Test
    fun `any page deletes and renames with one page minimum`() {
        var layouts = defaultPanelLayouts()
        layouts = renamePage(layouts, "home", "  Main  ")
        assertEquals("Main", layouts.pageName("home"))
        assertEquals(layouts, renamePage(layouts, "home", "x".repeat(25)))
        assertEquals(layouts, renamePage(layouts, "nope", "Nope"))
        val homeTiles = layouts.home.tiles.size
        assertTrue(homeTiles > 0)
        layouts = deletePage(layouts, "home")
        assertEquals(listOf("system", "controls"), layouts.pageKeys())
        assertTrue(layouts.home.tiles.isEmpty())
        assertNull(layouts.layoutForKey("home"))
        assertEquals(layouts.system, layouts.layoutOrFirst("home"))
        layouts = deletePage(layouts, "system")
        assertEquals(listOf("controls"), layouts.pageKeys())
        // The last page never goes, core or extra.
        assertEquals(layouts, deletePage(layouts, "controls"))
        var extraOnly = addExtraPage(layouts, "page-aaaa1111", "Only")
        extraOnly = deletePage(extraOnly, "controls")
        assertEquals(listOf("page-aaaa1111"), extraOnly.pageKeys())
        assertEquals(extraOnly, deletePage(extraOnly, "page-aaaa1111"))
        // Total cap governs: one visible page can grow to eight, no more.
        var full = extraOnly
        (0 until 10).forEach { full = addExtraPage(full, "page-bbbb000$it", "P$it") }
        assertEquals(8, full.pageKeys().size)
        assertEquals(8, full.extraPages.size)
    }

    @Test
    fun `start page falls back extra then core then first`() {
        var layouts = addExtraPage(defaultPanelLayouts(), "page-aaaa1111", "Games")
        layouts = deletePage(deletePage(layouts, "system"), "home")
        // Existing extra wins even when the core choice is deleted.
        assertEquals(1, startPageIndex(layouts, PanelPage.HOME, "page-aaaa1111"))
        // Deleted extra, visible core.
        assertEquals(0, startPageIndex(layouts, PanelPage.CONTROLS, "page-gone1111"))
        // Both gone: first visible.
        assertEquals(0, startPageIndex(layouts, PanelPage.HOME, "page-gone1111"))
        val extraFirst = deletePage(layouts, "controls")
        assertEquals(0, startPageIndex(extraFirst, PanelPage.HOME, null))
    }

    @Test
    fun `deleted and renamed core pages round trip sync and storage`() {
        var layouts = renamePage(defaultPanelLayouts(), "controls", "Buttons")
        layouts = deletePage(layouts, "home")
        layouts = addExtraPage(layouts, "page-aaaa1111", "Games")
        val config = PanelConfig("Rayed", layouts, PanelSettings())
        val json = encodePanelConfig(config)
        val layoutJson = json.getJSONObject("layout")
        assertEquals(
            listOf("home"),
            (0 until layoutJson.getJSONArray("deletedCorePages").length())
                .map { layoutJson.getJSONArray("deletedCorePages").getString(it) },
        )
        assertEquals("Buttons", layoutJson.getJSONObject("corePageNames").getString("controls"))
        assertEquals(0, layoutJson.getJSONObject("pages").getJSONArray("home").length())
        assertEquals(config, decodePanelConfig(JSONObject(json.toString())))
        assertEquals(
            layouts,
            decodePanelLayouts(encodePanelLayouts(layouts), defaultPanelLayouts()),
        )
        // Old shape unchanged when nothing was deleted or renamed.
        val old = encodePanelConfig(
            PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()),
        ).getJSONObject("layout")
        assertFalse(old.has("deletedCorePages"))
        assertFalse(old.has("corePageNames"))
    }

    @Test
    fun `invalid page fields refuse sync and fall back in storage`() {
        fun document(edit: (JSONObject) -> Unit): JSONObject {
            val json = encodePanelConfig(
                PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()),
            )
            edit(json.getJSONObject("layout"))
            return JSONObject(json.toString())
        }
        assertNull(decodePanelConfig(document {
            it.put("deletedCorePages", JSONArray(listOf("nope")))
        }))
        assertNull(decodePanelConfig(document {
            it.put("deletedCorePages", JSONArray(listOf("home", "home")))
        }))
        assertNull(decodePanelConfig(document {
            it.put("deletedCorePages", JSONArray(listOf("system", "home", "controls")))
        }))
        assertNull(decodePanelConfig(document {
            it.put("corePageNames", JSONObject().put("nope", "X"))
        }))
        assertNull(decodePanelConfig(document {
            it.put("corePageNames", JSONObject().put("home", "x".repeat(25)))
        }))
        assertNull(decodePanelConfig(document {
            it.put("corePageNames", JSONObject().put("home", 3))
        }))
        // Over the total cap: three core plus six extras.
        var many = defaultPanelLayouts()
        (0 until 5).forEach { many = addExtraPage(many, "page-cccc000$it", "P$it") }
        val over = encodePanelConfig(PanelConfig("Rayed", many, PanelSettings()))
        over.getJSONObject("layout").getJSONArray("extraPages").put(
            JSONObject().put("id", "page-dddd1111").put("name", "Six")
                .put("tiles", JSONArray()),
        )
        assertNull(decodePanelConfig(JSONObject(over.toString())))
        // Storage: no visible page loses the deletions, not the panel.
        val stored = JSONObject(encodePanelLayouts(defaultPanelLayouts()))
        stored.put("deletedCorePages", JSONArray(listOf("system", "home", "controls")))
        val read = decodePanelLayouts(stored.toString(), defaultPanelLayouts())
        assertEquals(3, read.pageKeys().size)
    }

    @Test
    fun `one page has no cycle dots or pill`() {
        assertEquals(1, panelPageCount(1, true))
        assertEquals(0, panelVirtualPage(0, 1, true))
        assertEquals(0, panelRealPage(0, 1, true))
        assertEquals(0f, panelPagePosition(0, 0.5f, 1, true), 0f)
        assertTrue(pagePillSegments(0f, 1, true).isEmpty())
    }

    @Test
    fun `pill follows stretches wraps and rests`() {
        val half = PAGE_PILL_HALF_PITCHES
        // Resting exactly on a dot, either cycle choice.
        listOf(true, false).forEach { cycle ->
            val rest = pagePillSegments(1f, 4, cycle).single()
            assertEquals(1f - half, rest.left, 0.001f)
            assertEquals(2f * half, rest.width, 0.001f)
            // Halfway it stretches across both dots.
            val mid = pagePillSegments(1.5f, 4, cycle).single()
            assertEquals(1f - half, mid.left, 0.001f)
            assertEquals(1f + 2f * half, mid.width, 0.001f)
            // A quarter in, only the leading edge has moved.
            val quarter = pagePillSegments(1.25f, 4, cycle).single()
            assertEquals(1f - half, quarter.left, 0.001f)
            assertTrue(quarter.width > rest.width && quarter.width < mid.width)
        }
        // Cycle on, last to first: a piece leaves the right while one
        // grows in from the left; cycle off clamps to the hard end.
        val wrap = pagePillSegments(3.5f, 4, true)
        assertEquals(2, wrap.size)
        assertTrue(wrap.any { it.left < 0f })
        assertTrue(wrap.any { it.left > 2f })
        val hard = pagePillSegments(3.5f, 4, false).single()
        assertEquals(3f - half, hard.left, 0.001f)
        // The pill is wider than one pitch, so wrapping a copy by the
        // page count left a 1dp strip at the far end: at rest on the
        // first or last page (or a settled sentinel), and on an
        // ordinary swipe beside either end, there is one piece only.
        listOf(0f, 3f, -1f, 4f, 0.25f, 2.75f).forEach { position ->
            assertEquals(1, pagePillSegments(position, 4, true).size)
        }
        assertEquals(-half, pagePillSegments(4f, 4, true).single().left, 0.001f)
        assertEquals(3f - half, pagePillSegments(-1f, 4, true).single().left, 0.001f)
        // A real wrap either way still draws both pieces, and together
        // they are exactly the stretched pill, nothing extra.
        listOf(-0.5f, 3.5f).forEach { position ->
            val pieces = pagePillSegments(position, 4, true)
            assertEquals(2, pieces.size)
            assertEquals(1f + 2f * half, pieces.sumOf { it.width.toDouble() }.toFloat(), 0.001f)
        }
        // Continuous position: sentinels read past the ends, reduced
        // animation (zero fraction) rests on the current page.
        assertEquals(3.5f, panelPagePosition(4, 0.5f, 4, true), 0.001f)
        assertEquals(-0.5f, panelPagePosition(1, -0.5f, 4, true), 0.001f)
        assertEquals(3f, panelPagePosition(3, 0.5f, 4, false), 0.001f)
        assertEquals(2f, panelPagePosition(3, 0f, 4, true), 0.001f)
    }

    @Test
    fun `cpu and gpu share scale and fixed header slots`() {
        listOf(
            GridRect(0, 0, 19, 12),
            GridRect(0, 0, 11, 13),
            GridRect(0, 0, 32, 13),
            GridRect(0, 0, 48, 24),
            GridRect(0, 0, 8, 6),
        ).forEach { rect ->
            val cpu = tileContentScale(TileKind.CPU, rect)
            assertEquals(cpu, tileContentScale(TileKind.GPU, rect), 0f)
            assertEquals(cpu, tileContentScale(TileKind.CPU_HISTORY, rect), 0f)
        }
        // The slots are constants of the one shared header, so name
        // length and digit count cannot move temperature or usage.
        assertTrue(HARDWARE_TEMPERATURE_SLOT_DP > 0f)
        assertTrue(HARDWARE_VALUE_SLOT_DP > HARDWARE_TEMPERATURE_SLOT_DP)
        assertTrue(HARDWARE_HEADER_GAP_DP > 0f)
    }
}
