package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.hardwareNameApplies
import com.rayed.deck.util.hardwareNameLabel
import com.rayed.deck.util.hardwareNameOverride
import com.rayed.deck.util.hardwareTitle
import com.rayed.deck.util.pageDots
import com.rayed.deck.util.panelPageCount
import com.rayed.deck.util.panelRealPage
import com.rayed.deck.util.panelSettledCorrection
import com.rayed.deck.util.panelVirtualPage
import com.rayed.deck.util.shownTileSubtitle
import com.rayed.deck.util.storageFit
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** The 2026-12-16 UI list, phone half: cycle, names, subtitles, Storage. */
class UiListTests {

    @Test
    fun `page cycle defaults on and round trips both ways`() {
        assertTrue(PanelSettings().pageCycleEnabled)
        for (enabled in listOf(true, false)) {
            val config = PanelConfig(
                "Rayed",
                defaultPanelLayouts(),
                PanelSettings(pageCycleEnabled = enabled),
            )
            val encoded = encodePanelConfig(config)
            assertEquals(
                enabled,
                encoded.getJSONObject("settings").getBoolean("pageCycleEnabled"),
            )
            assertEquals(config, decodePanelConfig(JSONObject(encoded.toString())))
        }
        // An old document has no key and keeps the cycling it was
        // written under; a present non-bool is refused whole.
        val old = encodePanelConfig(
            PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()),
        )
        old.getJSONObject("settings").remove("pageCycleEnabled")
        assertTrue(decodePanelConfig(old)!!.settings.pageCycleEnabled)
        val bad = encodePanelConfig(
            PanelConfig("Rayed", defaultPanelLayouts(), PanelSettings()),
        )
        bad.getJSONObject("settings").put("pageCycleEnabled", "off")
        assertNull(decodePanelConfig(bad))
    }

    @Test
    fun `cycle off is hard ends with dots start and extras intact`() {
        for (count in listOf(3, 4, 8)) {
            // On: the sentinels, exactly as before.
            assertEquals(count + 2, panelPageCount(count, true))
            assertEquals(count - 1, panelRealPage(0, count, true))
            assertEquals(0, panelRealPage(count + 1, count, true))
            // Off: no sentinel at either end, virtual is real.
            assertEquals(count, panelPageCount(count, false))
            for (real in 0 until count) {
                assertEquals(real, panelVirtualPage(real, count, false))
                assertEquals(real, panelRealPage(real, count, false))
                assertNull(panelSettledCorrection(real, count, false))
                assertEquals(
                    listOf(real),
                    pageDots(real, count).withIndex()
                        .filter { it.value }.map { it.index },
                )
            }
            // A start page past a shrunken count lands on the last real
            // page, and only an outside position is ever corrected.
            assertEquals(count - 1, panelVirtualPage(99, count, false))
            assertEquals(0, panelVirtualPage(-1, count, false))
            assertEquals(count - 1, panelSettledCorrection(count + 3, count, false))
            assertEquals(0, panelSettledCorrection(-2, count, false))
        }
        assertEquals(0, panelPageCount(0, false))
        assertNull(panelSettledCorrection(0, 0, false))
        // Toggling keeps the real page: the virtual place a cycling
        // pager held names the same real page a hard-ended one opens.
        for (real in 0 until 6) {
            assertEquals(
                real,
                panelRealPage(panelVirtualPage(real, 6, true), 6, true),
            )
            assertEquals(real, panelVirtualPage(real, 6, false))
        }
    }

    @Test
    fun `hardware name field is explicit and blank is automatic`() {
        assertEquals("CPU name", hardwareNameLabel(TileKind.CPU, null))
        assertEquals("CPU name", hardwareNameLabel(TileKind.CPU_HISTORY, null))
        assertEquals("GPU name", hardwareNameLabel(TileKind.GPU, null))
        assertEquals("CPU name", hardwareNameLabel(TileKind.STAT, StatMetric.CPU))
        assertEquals("GPU name", hardwareNameLabel(TileKind.STAT, StatMetric.GPU))
        assertNull(hardwareNameLabel(TileKind.STAT, StatMetric.MEMORY))
        assertNull(hardwareNameLabel(TileKind.STORAGE, null))
        // Typed wins over the real name on every path that draws
        // hardwareTitle; blank and reset are the real name again.
        assertEquals("My CPU", hardwareNameOverride("  My CPU "))
        assertEquals(
            "My CPU",
            hardwareTitle(hardwareNameOverride("My CPU"), "Real CPU", "CPU"),
        )
        assertNull(hardwareNameOverride("   "))
        assertEquals(
            "Real CPU",
            hardwareTitle(hardwareNameOverride(""), "Real CPU", "CPU"),
        )
        assertEquals("CPU", hardwareTitle(null, null, "CPU"))
        // What storage would drop never applies quietly.
        assertTrue(hardwareNameApplies(""))
        assertTrue(hardwareNameApplies("x".repeat(32)))
        assertFalse(hardwareNameApplies("x".repeat(33)))
    }

    @Test
    fun `a sample invents no subtitle`() {
        assertNull(shownTileSubtitle(null))
        assertNull(shownTileSubtitle("  "))
        assertEquals("Mine", shownTileSubtitle("Mine"))
    }

    @Test
    fun `storage shows only the drives that fit whole`() {
        // The screenshot tile: five drives at about 150dp used to
        // force four rows, a sample subtitle and "+1 more" into it.
        val screenshot = storageFit(150f, 0.9f, 5, hasSubtitle = false)
        assertEquals(3, screenshot.visibleDrives)
        assertFalse(screenshot.showTotals)
        // A subtitle the user wrote is budgeted, not painted over.
        assertEquals(2, storageFit(150f, 0.9f, 5, hasSubtitle = true).visibleDrives)
        // Room shows everything; a short tile counts the rest.
        assertEquals(5, storageFit(220f, 1f, 5, hasSubtitle = false).visibleDrives)
        assertEquals(2, storageFit(110f, 0.82f, 5, hasSubtitle = false).visibleDrives)
        assertEquals(1, storageFit(90f, 0.82f, 3, hasSubtitle = false).visibleDrives)
        // One drive always shows, none is none, and totals stand only
        // where two drives or fewer fit with the whole line.
        assertEquals(1, storageFit(40f, 1f, 4, hasSubtitle = false).visibleDrives)
        assertEquals(0, storageFit(200f, 1f, 0, hasSubtitle = false).visibleDrives)
        assertTrue(storageFit(180f, 1f, 2, hasSubtitle = false).showTotals)
        assertFalse(storageFit(300f, 1.2f, 4, hasSubtitle = false).showTotals)
        // A bigger tile never shows fewer drives.
        var previous = 0
        for (height in 60..400 step 20) {
            val visible = storageFit(height.toFloat(), 1f, 8, false).visibleDrives
            assertTrue(visible >= previous)
            previous = visible
        }
    }
}
