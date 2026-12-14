package com.rayed.deck

import com.rayed.deck.model.Actions
import com.rayed.deck.util.Format
import com.rayed.deck.util.IdleDimmer
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PhoneBattery
import com.rayed.deck.util.controlTiles
import com.rayed.deck.util.formatClock
import com.rayed.deck.util.formatPhoneBattery
import com.rayed.deck.util.idleDimLabel
import com.rayed.deck.util.isCompleteControlSelection
import com.rayed.deck.util.orderedControlIds
import com.rayed.deck.util.phoneBattery
import com.rayed.deck.util.phoneBatteryDescription
import com.rayed.deck.util.sanitizeControlIds
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.toggleControlId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Calendar
import java.util.Locale
import java.util.TimeZone

class ControlPickerTests {

    @Test
    fun `the catalogue is the fixed fifteen in order`() {
        assertEquals(
            listOf(
                "chrome", "brave", "edge", "vscode", "files", "premiere",
                "photoshop", "notepad", "calculator", "task-manager",
                "settings", "mute-volume", "lock-pc", "sleep-pc", "display-off",
            ),
            Actions.catalogue.map { it.id },
        )
        // No shutdown or restart exists to choose.
        assertTrue(Actions.catalogue.none { "shut" in it.id || "restart" in it.id })
        assertEquals(setOf("lock-pc", "sleep-pc", "display-off"), Actions.confirmedIds)
    }

    @Test
    fun `the default is the eight the panel shipped with`() {
        assertEquals(
            listOf(
                "chrome", "vscode", "files", "premiere", "task-manager",
                "settings", "mute-volume", "lock-pc",
            ),
            Actions.defaultControlIds,
        )
        assertEquals(Actions.defaultControlIds, sanitizeControlIds(null))
        assertEquals(Actions.defaultControlIds, sanitizeControlIds(emptyList()))
    }

    @Test
    fun `tiles appear in the order they were put in`() {
        val chosen = listOf(
            "display-off", "chrome", "calculator", "brave", "files",
            "sleep-pc", "notepad", "edge",
        )
        assertEquals(chosen, orderedControlIds(chosen))
        assertEquals(chosen, controlTiles(chosen).map { it.id })
        assertEquals(chosen, sanitizeControlIds(chosen))
    }

    @Test
    fun `unknown and duplicate stored ids never reach the grid`() {
        // Eight real tiles plus junk is still those eight.
        assertEquals(
            Actions.defaultControlIds,
            sanitizeControlIds(Actions.defaultControlIds + listOf("chrome", "mystery")),
        )
        // A removed tile leaving seven, or nine chosen, is not a grid:
        // the default eight whole, never a padded half-memory.
        assertEquals(
            Actions.defaultControlIds,
            sanitizeControlIds(Actions.defaultControlIds.drop(1) + "removed-tile"),
        )
        assertEquals(
            Actions.defaultControlIds,
            sanitizeControlIds(Actions.defaultControlIds + "brave"),
        )
    }

    @Test
    fun `the picker holds at most eight and saves exactly eight`() {
        var selected = Actions.defaultControlIds
        // At eight, another tile simply does not go on.
        assertEquals(selected, toggleControlId(selected, "brave"))
        assertEquals(selected, toggleControlId(selected, "not-a-tile"))
        selected = toggleControlId(selected, "premiere")
        assertEquals(7, selected.size)
        assertFalse(isCompleteControlSelection(selected))
        selected = toggleControlId(selected, "brave")
        assertEquals(8, selected.size)
        assertTrue(isCompleteControlSelection(selected))
        assertTrue("brave" in selected && "premiere" !in selected)
        // The replacement is appended; the rest kept their order.
        assertEquals("brave", selected.last())
        assertEquals(
            Actions.defaultControlIds - "premiere",
            selected.dropLast(1),
        )
    }
}

class PanelSettingsTests {

    @Test
    fun `the shipped settings are the old panel with no repository`() {
        val settings = PanelSettings()
        assertEquals(5, settings.idleDimMinutes)
        assertFalse(settings.use24HourClock)
        assertFalse(settings.showClockSeconds)
        assertEquals(Actions.defaultControlIds, settings.controlIds)
        assertEquals(
            listOf("chrome", "vscode", "files", "lock-pc"),
            settings.homeShortcutIds,
        )
        assertEquals("", settings.githubRepo)
        assertEquals(5 * 60_000L, settings.idleTimeoutMs)
        assertNull(PanelSettings(idleDimMinutes = 0).idleTimeoutMs)
        assertEquals(60_000L, PanelSettings(idleDimMinutes = 1).idleTimeoutMs)
    }

    @Test
    fun `one bad stored field never loses the rest`() {
        val safe = sanitizePanelSettings(
            PanelSettings(
                idleDimMinutes = 7,
                use24HourClock = true,
                showClockSeconds = true,
                controlIds = listOf("chrome"),
                githubRepo = "https://github.com/someone/thing",
            ),
        )
        assertEquals(5, safe.idleDimMinutes)
        assertTrue(safe.use24HourClock)
        assertTrue(safe.showClockSeconds)
        assertEquals(Actions.defaultControlIds, safe.controlIds)
        assertEquals("", safe.githubRepo)
        assertEquals(
            "someone/thing",
            sanitizePanelSettings(PanelSettings(githubRepo = " someone/thing ")).githubRepo,
        )
        listOf(0, 1, 5, 10, 15).forEach { minutes ->
            assertEquals(
                minutes,
                sanitizePanelSettings(PanelSettings(idleDimMinutes = minutes)).idleDimMinutes,
            )
        }
        assertEquals("Off", idleDimLabel(0))
        assertEquals("15 min", idleDimLabel(15))
    }

    @Test
    fun `the clock in every chosen style`() {
        val utc = TimeZone.getTimeZone("UTC")
        val date = Calendar.getInstance(utc).apply {
            clear()
            set(2026, Calendar.DECEMBER, 13, 13, 5, 9)
        }.time
        assertEquals("1:05", formatClock(date, false, false, Locale.US, utc).time)
        assertEquals("PM", formatClock(date, false, false, Locale.US, utc).suffix)
        assertEquals("1:05:09", formatClock(date, false, true, Locale.US, utc).time)
        assertEquals("13:05", formatClock(date, true, false, Locale.US, utc).time)
        assertEquals("", formatClock(date, true, false, Locale.US, utc).suffix)
        assertEquals("13:05:09", formatClock(date, true, true, Locale.US, utc).time)
    }

    @Test
    fun `a new dim time takes effect cleanly and off never dims`() {
        val minute = 60_000L
        val dimmer = IdleDimmer(startedAtMs = 0L)
        assertTrue(dimmer.update(5 * minute, dialogOpen = false))
        // Shortening it in settings wakes the panel and runs the full
        // new minute from now, never dimming under the person saving.
        dimmer.setTimeout(minute, nowMs = 5 * minute)
        assertFalse(dimmer.isDimmed)
        assertFalse(dimmer.update(6 * minute - 1, dialogOpen = false))
        assertTrue(dimmer.update(6 * minute, dialogOpen = false))
        dimmer.setTimeout(null, nowMs = 6 * minute)
        assertFalse(dimmer.update(600 * minute, dialogOpen = false))
        // Settings open holds the timer like any other dialog.
        dimmer.setTimeout(minute, nowMs = 600 * minute)
        assertFalse(dimmer.update(700 * minute, dialogOpen = true))
        assertFalse(dimmer.update(701 * minute - 1, dialogOpen = false))
        assertTrue(dimmer.update(701 * minute, dialogOpen = false))
    }

    @Test
    fun `the phone battery is real or absent`() {
        assertEquals(PhoneBattery(82, false), phoneBattery(82, 100, charging = false))
        assertEquals(PhoneBattery(82, true), phoneBattery(41, 50, charging = true))
        assertEquals(PhoneBattery(100, false), phoneBattery(140, 100, charging = false))
        assertNull(phoneBattery(-1, 100, charging = false))
        assertNull(phoneBattery(50, 0, charging = false))
        assertEquals("82%", formatPhoneBattery(PhoneBattery(82, true)))
        assertEquals(
            "Phone battery 82 percent, charging",
            phoneBatteryDescription(PhoneBattery(82, true)),
        )
        assertEquals(
            "Phone battery 82 percent",
            phoneBatteryDescription(PhoneBattery(82, false)),
        )
    }

    @Test
    fun `ping reads as a measurement or a dash`() {
        assertEquals("Ping 12 ms", Format.ping(12))
        assertEquals("Ping 0 ms", Format.ping(0))
        assertEquals("Ping \u2014", Format.ping(null))
    }
}
