package com.rayed.deck

import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckOrientation
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.SustainedAlert
import com.rayed.deck.util.SustainedAlertTracker
import com.rayed.deck.util.deckOrientation
import com.rayed.deck.util.panelPageIndex
import com.rayed.deck.util.panelPageLabel
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.storedChoice
import com.rayed.deck.util.sustainedAlertText
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class CustomizationTests {

    @Test
    fun `every default is the panel as it shipped`() {
        val settings = PanelSettings()
        assertEquals(AccentColour.BLUE, settings.accent)
        assertEquals(0xFF2997FF, settings.accent.argb)
        assertEquals(DeckThemeChoice.BLACK, settings.theme)
        assertEquals(CardCorners.DEFAULT, settings.cardCorners)
        assertEquals(PanelTextSize.DEFAULT, settings.textSize)
        assertEquals(1.0f, settings.textSize.fontScale)
        assertEquals(PanelPage.HOME, settings.startPage)
        assertTrue(settings.showHeaderBattery)
        assertTrue(settings.showHeaderPcName)
        assertTrue(settings.showHeaderConnection)
        // The shipped dim brightness and alert level, exactly.
        assertEquals(0.05f, settings.idleDimLevel.brightness)
        assertEquals(90.0, settings.alertThreshold.percent)
        assertTrue(settings.showClockDate)
        assertTrue(settings.showGitHubCi)
    }

    @Test
    fun `the accents are the six offered colours`() {
        assertEquals(
            listOf(0xFF2997FF, 0xFF30D158, 0xFFFF6482, 0xFFBF5AF2, 0xFFFF9F0A, 0xFFFFFFFF),
            AccentColour.entries.map { it.argb },
        )
    }

    @Test
    fun `stored names round trip and unknown ones fall back`() {
        AccentColour.entries.forEach {
            assertEquals(it, storedChoice(it.name, AccentColour.entries, AccentColour.BLUE))
        }
        // Missing, another version's, corrupt, wrong case: the default.
        listOf(null, "", "TEAL", "blue", "BLUE ", "42").forEach {
            assertEquals(
                AccentColour.BLUE,
                storedChoice(it, AccentColour.entries, AccentColour.BLUE),
            )
        }
        assertEquals(
            DeckThemeChoice.BLACK,
            storedChoice("LIGHT", DeckThemeChoice.entries, DeckThemeChoice.BLACK),
        )
        assertEquals(
            PanelPage.HOME,
            storedChoice("WIDGETS", PanelPage.entries, PanelPage.HOME),
        )
        assertEquals(
            AlertThreshold.NINETY,
            storedChoice(null, AlertThreshold.entries, AlertThreshold.NINETY),
        )
        assertEquals(
            IdleDimLevel.DARK,
            storedChoice("BLACK", IdleDimLevel.entries, IdleDimLevel.DARK),
        )
    }

    @Test
    fun `sanitising other fields keeps the customization`() {
        val chosen = PanelSettings(
            idleDimMinutes = 7, // not offered, returns to five
            githubRepo = "not a repo",
            accent = AccentColour.PINK,
            theme = DeckThemeChoice.SOFT_DARK,
            cardCorners = CardCorners.ROUND,
            textSize = PanelTextSize.LARGE,
            startPage = PanelPage.CONTROLS,
            showHeaderBattery = false,
            idleDimLevel = IdleDimLevel.LIGHT,
            alertThreshold = AlertThreshold.OFF,
            showClockDate = false,
            showGitHubCi = false,
        )
        val safe = sanitizePanelSettings(chosen)
        assertEquals(5, safe.idleDimMinutes)
        assertEquals("", safe.githubRepo)
        assertEquals(AccentColour.PINK, safe.accent)
        assertEquals(DeckThemeChoice.SOFT_DARK, safe.theme)
        assertEquals(CardCorners.ROUND, safe.cardCorners)
        assertEquals(PanelTextSize.LARGE, safe.textSize)
        assertEquals(PanelPage.CONTROLS, safe.startPage)
        assertEquals(false, safe.showHeaderBattery)
        assertEquals(IdleDimLevel.LIGHT, safe.idleDimLevel)
        assertEquals(AlertThreshold.OFF, safe.alertThreshold)
        assertEquals(false, safe.showClockDate)
        assertEquals(false, safe.showGitHubCi)
    }

    @Test
    fun `the start page maps to swipe order`() {
        assertEquals(0, panelPageIndex(PanelPage.SYSTEM))
        assertEquals(1, panelPageIndex(PanelPage.HOME))
        assertEquals(2, panelPageIndex(PanelPage.CONTROLS))
        assertEquals("System", panelPageLabel(PanelPage.SYSTEM))
        assertEquals("Home", panelPageLabel(PanelPage.HOME))
        assertEquals("Controls", panelPageLabel(PanelPage.CONTROLS))
    }

    @Test
    fun `dim levels rise from very dark to light and never to black`() {
        val levels = IdleDimLevel.entries.map { it.brightness }
        assertEquals(levels.sorted(), levels)
        assertTrue(levels.all { it in 0.01f..0.30f })
    }

    @Test
    fun `text size steps are modest around the phone scale`() {
        assertEquals(0.9f, PanelTextSize.SMALL.fontScale)
        assertEquals(1.1f, PanelTextSize.LARGE.fontScale)
    }

    @Test
    fun `settings and typing are portrait and only the panel is landscape`() {
        assertEquals(DeckOrientation.PORTRAIT, deckOrientation(false, false, false))
        assertEquals(DeckOrientation.PORTRAIT, deckOrientation(true, false, false))
        assertEquals(DeckOrientation.LANDSCAPE, deckOrientation(true, true, false))
        // Settings over a paired panel turn upright; closing them is
        // the landscape line above again, panel untouched underneath.
        assertEquals(DeckOrientation.PORTRAIT, deckOrientation(true, true, true))
    }

    @Test
    fun `a chosen alert level keeps the thirty seconds and five point hysteresis`() {
        val tracker = SustainedAlertTracker(AlertThreshold.EIGHTY.percent)
        tracker.update(0L, cpuPercent = 82.0, memoryPercent = 40.0)
        assertTrue(tracker.update(29_999L, cpuPercent = 82.0, memoryPercent = 40.0).isEmpty())
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(30_000L, cpuPercent = 80.0, memoryPercent = 40.0),
        )
        // Holds at 76, clears below 75.
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(31_000L, cpuPercent = 76.0, memoryPercent = 40.0),
        )
        assertTrue(tracker.update(32_000L, cpuPercent = 74.9, memoryPercent = 40.0).isEmpty())
    }

    @Test
    fun `ninety five ignores what ninety would have said`() {
        val tracker = SustainedAlertTracker(AlertThreshold.NINETY_FIVE.percent)
        tracker.update(0L, cpuPercent = 94.0, memoryPercent = 94.0)
        assertTrue(tracker.update(120_000L, cpuPercent = 94.0, memoryPercent = 94.0).isEmpty())
    }

    @Test
    fun `off never raises and clears a banner already showing`() {
        assertNull(AlertThreshold.OFF.percent)
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 99.0, memoryPercent = 40.0)
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(30_000L, cpuPercent = 99.0, memoryPercent = 40.0),
        )
        tracker.setThreshold(AlertThreshold.OFF.percent)
        assertTrue(tracker.visible().isEmpty())
        assertTrue(tracker.update(600_000L, cpuPercent = 100.0, memoryPercent = 100.0).isEmpty())
    }

    @Test
    fun `changing the level starts its own thirty seconds`() {
        val tracker = SustainedAlertTracker()
        tracker.update(0L, cpuPercent = 99.0, memoryPercent = 40.0)
        tracker.setThreshold(AlertThreshold.EIGHTY.percent)
        // The hot seconds before the change were not observed at 80.
        assertTrue(tracker.update(30_000L, cpuPercent = 99.0, memoryPercent = 40.0).isEmpty())
        assertEquals(
            listOf(SustainedAlert.CPU),
            tracker.update(60_000L, cpuPercent = 99.0, memoryPercent = 40.0),
        )
    }

    @Test
    fun `the banner names the chosen level`() {
        assertEquals(
            "CPU at 80% or more for 30 seconds",
            sustainedAlertText(listOf(SustainedAlert.CPU), 80.0),
        )
        assertEquals(
            "CPU and Memory at 90% or more for 30 seconds",
            sustainedAlertText(listOf(SustainedAlert.CPU, SustainedAlert.MEMORY)),
        )
    }
}
