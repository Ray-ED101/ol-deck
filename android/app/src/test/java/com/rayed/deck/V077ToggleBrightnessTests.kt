package com.rayed.deck

import com.rayed.deck.model.Actions
import com.rayed.deck.model.DisplayState
import com.rayed.deck.model.WindowsControlState
import com.rayed.deck.model.WindowsControls
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.VolumeCoalescer
import com.rayed.deck.util.ConfirmedToggle
import com.rayed.deck.util.PendingVolume
import com.rayed.deck.util.editorSampleState
import com.rayed.deck.util.expiredConfirmedToggles
import com.rayed.deck.util.expiredPendingBrightness
import com.rayed.deck.util.pendingBrightnessAfterFailure
import com.rayed.deck.util.pendingBrightnessAfterReadback
import com.rayed.deck.util.pendingBrightnessWithLevel
import com.rayed.deck.util.reconciledConfirmedToggles
import com.rayed.deck.util.reconciledPendingBrightness
import com.rayed.deck.util.shownDisplays
import com.rayed.deck.util.tileCatalogueEntries
import com.rayed.deck.util.windowsControlDisplay
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** v0.7.7 sections 1-3: app toggles, live brightness, real controls. */
class V077ToggleBrightnessTests {

    private val appId = "0123456789abcdef0123456789abcdef"
    private val otherId = "fedcba9876543210fedcba9876543210"

    private val base = """
        {"hostName":"PC","uptimeSeconds":1,"cpuPercent":1.0,"cpuHistory":[],
         "memory":{"totalBytes":2,"usedBytes":1},
         "network":{"downBytesPerSecond":0.0,"upBytesPerSecond":0.0,
                    "historyDownBytesPerSecond":[]},
         "disks":[],"processes":[],
         "volume":{"available":true,"level":50,"muted":false},
         "media":{"available":false,"title":null,"artist":null,"isPlaying":false},
         "actions":[{"id":"chrome","available":true,"running":true},
                    {"id":"files","available":true,"running":false},
                    {"id":"calculator","available":true,"running":null},
                    {"id":"mute-volume","available":true,"running":null},
                    {"id":"lock-pc","available":true}]}
    """.trimIndent()

    @Test
    fun `running state parses exact and an older agent invents none`() {
        val body = base.dropLast(1) + """,
          "pcApps":[{"id":"$appId","label":"Game","running":true},
             {"id":"$otherId","label":"Editor","running":false},
             {"id":"$appId","label":"Dupe","running":false},
             {"id":"C:\\\\app.exe","label":"Bad","running":true}],
          "windowsControls":[
             {"id":"vpn","available":true,"active":false,"detail":"Home VPN"},
             {"id":"network","available":false,"active":null,"detail":"No Wi-Fi"},
             {"id":"location","available":true,"active":true,"detail":null}]}"""
        val parsed = JsonParsing.parseState(body)
        assertEquals(true, parsed.actionRunning["chrome"])
        assertEquals(false, parsed.actionRunning["files"])
        // Null is not a guessed false, and an absent field is null too.
        assertNull(parsed.actionRunning["calculator"])
        assertNull(parsed.actionRunning["lock-pc"])
        assertEquals(listOf("Game", "Editor"), parsed.pcApps?.map { it.label })
        assertEquals(listOf(true, false), parsed.pcApps?.map { it.running })
        assertTrue(parsed.windowsControlsCurrent)
        assertEquals("Home VPN", parsed.windowsControls?.first { it.id == "vpn" }?.detail)
        assertEquals("No Wi-Fi", parsed.windowsControls?.first { it.id == "network" }?.detail)
        assertNull(parsed.windowsControls?.first { it.id == "location" }?.detail)

        // An older agent: no pcApps, no detail field, so no highlight
        // and no control may be offered as a toggle.
        val old = JsonParsing.parseState(
            base.dropLast(1) +
                ""","windowsControls":[{"id":"vpn","available":true,"active":null}]}""",
        )
        assertNull(old.pcApps)
        assertFalse(old.windowsControlsCurrent)
        // A failed enumeration is null whole, like an older agent.
        assertNull(JsonParsing.parseState(base.dropLast(1) + ""","pcApps":null}""").pcApps)
        assertNull(JsonParsing.parseState(base.dropLast(1) + ""","pcApps":7}""").pcApps)
    }

    @Test
    fun `toggle answers carry the readback and the PC words`() {
        val opened = JsonParsing.parseActionResult(
            """{"ok":true,"message":"Chrome opened","running":true}""",
        )
        assertTrue(opened.ok)
        assertEquals(true, opened.running)
        val refused = JsonParsing.parseActionResult(
            """{"ok":false,"message":"Chrome is still open","running":true}""",
        )
        assertFalse(refused.ok)
        assertEquals(true, refused.running)
        assertEquals("Chrome is still open", refused.message)
        // An older agent's plain answer, and a non-app's null.
        assertNull(JsonParsing.parseActionResult("""{"ok":true,"message":"Sent"}""").running)
        assertNull(
            JsonParsing.parseActionResult("""{"ok":true,"message":"Muted","running":null}""")
                .running,
        )

        val toggle = JsonParsing.parsePcAppToggle(
            """{"ok":false,"id":"$appId","running":true,"message":"Unsaved work"}""",
        )
        assertFalse(toggle.ok)
        assertEquals(appId, toggle.id)
        assertEquals(true, toggle.running)
        val control = JsonParsing.parseWindowsControlResult(
            """{"ok":true,"message":"VPN on","active":true}""",
        )
        assertEquals(true, control.active)
        assertNull(
            JsonParsing.parseWindowsControlResult(
                """{"ok":true,"message":"Shortcut sent","active":null}""",
            ).active,
        )
    }

    @Test
    fun `only true app actions toggle and taskbar is no longer offered`() {
        assertTrue(Actions.FILES in Actions.appIds)
        assertTrue(Actions.SETTINGS in Actions.appIds)
        assertTrue(Actions.TASK_MANAGER in Actions.appIds)
        listOf(
            Actions.MUTE_VOLUME, Actions.LOCK_PC, Actions.SLEEP_PC,
            Actions.DISPLAY_OFF, Actions.MEDIA_PLAY_PAUSE,
        ).forEach { assertFalse(it, it in Actions.appIds) }
        // Removed from the catalogue; a saved tile's kind is untouched
        // (its validation is covered with the v0.7.5 kinds).
        assertTrue(tileCatalogueEntries().none { it.configKey == "TASKBAR_APP" })
        assertTrue(tileCatalogueEntries().none { it.category == "Taskbar" })
    }

    private fun display(
        id: String,
        controls: List<WindowsControlState>?,
        current: Boolean = true,
        override: String? = null,
    ) = windowsControlDisplay(WindowsControls.byId(id)!!, controls, current, override)

    @Test
    fun `controls show real toggles actions and honest reasons`() {
        val controls = listOf(
            WindowsControlState("location", false, false, "Device off"),
            WindowsControlState("night-light", true, true),
            WindowsControlState("all-settings", true, null),
            WindowsControlState("network", false, null, "No Wi-Fi"),
            WindowsControlState("connect", true, null),
            WindowsControlState("project", true, null),
            WindowsControlState("vpn", true, false, "Home VPN"),
            WindowsControlState("focus-assist", true, true, "Priority only"),
            WindowsControlState("screen-snip", true, null),
        )
        assertEquals("On", display("night-light", controls).subtitle)
        assertTrue(display("night-light", controls).active)
        assertEquals("Off · Home VPN", display("vpn", controls).subtitle)
        assertEquals("Priority only", display("focus-assist", controls).subtitle)
        // A renamed subtitle never replaces a toggle's state.
        assertEquals(
            "Priority only",
            display("focus-assist", controls, override = "Quiet").subtitle,
        )
        val network = display("network", controls)
        assertEquals("Unavailable · No Wi-Fi", network.subtitle)
        assertFalse(network.enabled)
        assertFalse(network.active)
        assertEquals("Off · Device off", display("location", controls).subtitle)
        assertFalse(display("location", controls).enabled)
        // Actions are what they do, never an on or an off.
        assertEquals("Opens Settings", display("all-settings", controls).subtitle)
        assertEquals("Win+K · opens Connect", display("connect", controls).subtitle)
        assertEquals("Win+P · opens Project", display("project", controls).subtitle)
        assertEquals("Win+Shift+S", display("screen-snip", controls).subtitle)
        assertTrue(display("screen-snip", controls).enabled)

        // Policy can hold a control on and unavailable at once; a
        // state the PC cannot read is never a tappable guess.
        val locked = display(
            "location",
            listOf(WindowsControlState("location", false, true, "Policy locked")),
        )
        assertEquals("On · Policy locked", locked.subtitle)
        assertTrue(locked.active)
        assertFalse(locked.enabled)
        assertEquals(
            "Unavailable · No Windows VPN",
            display("vpn", listOf(WindowsControlState("vpn", false, null, "No Windows VPN")))
                .subtitle,
        )
        assertFalse(
            display("night-light", listOf(WindowsControlState("night-light", true, null)))
                .enabled,
        )
    }

    @Test
    fun `an older agent gets update wording for toggles only`() {
        val old = WindowsControls.catalogue.map { WindowsControlState(it.id, true, null) }
        listOf("location", "night-light", "network", "vpn", "focus-assist").forEach { id ->
            val shown = display(id, old, current = false)
            assertEquals(id, "Update the PC agent", shown.subtitle)
            assertFalse(id, shown.enabled)
            assertFalse(id, shown.active)
        }
        // The actions it really ran stay on offer, honestly labelled.
        assertTrue(display("screen-snip", old, current = false).enabled)
        assertEquals(
            "Opens Settings",
            display("all-settings", old, current = false).subtitle,
        )
        // No controls at all is update wording for everything.
        assertEquals("Update the PC agent", display("screen-snip", null).subtitle)
    }

    @Test
    fun `the editor sample is representative and current`() {
        val sample = editorSampleState(null)
        assertTrue(sample.windowsControlsCurrent)
        assertEquals(9, sample.windowsControls?.size)
        assertEquals(
            "Priority only",
            display("focus-assist", sample.windowsControls).subtitle,
        )
        assertEquals(
            "Unavailable · No Wi-Fi",
            display("network", sample.windowsControls).subtitle,
        )
        assertEquals("Off · Sample VPN", display("vpn", sample.windowsControls).subtitle)
    }

    @Test
    fun `a readback stands over a stale poll and then the PC wins`() {
        val readbacks = mapOf("chrome" to ConfirmedToggle(true, 1_000L))
        // A poll already in flight at the tap still says closed.
        assertEquals(
            readbacks,
            reconciledConfirmedToggles(readbacks, mapOf("chrome" to false), 1_500L),
        )
        // A report that cannot read it leaves the readback standing.
        assertEquals(
            readbacks,
            reconciledConfirmedToggles(readbacks, mapOf("chrome" to null), 1_500L),
        )
        // Agreement, absence and the grace each end it.
        assertTrue(
            reconciledConfirmedToggles(readbacks, mapOf("chrome" to true), 1_500L).isEmpty(),
        )
        assertTrue(reconciledConfirmedToggles(readbacks, emptyMap(), 1_500L).isEmpty())
        assertTrue(
            reconciledConfirmedToggles(readbacks, mapOf("chrome" to false), 4_000L).isEmpty(),
        )
        assertEquals(readbacks, expiredConfirmedToggles(readbacks, 1_500L))
        assertTrue(expiredConfirmedToggles(readbacks, 4_000L).isEmpty())
    }

    @Test
    fun `brightness coalesces latest wins like volume`() {
        val coalescer = VolumeCoalescer()
        assertEquals(40, coalescer.offer(40))
        // One in flight; every newer level replaces the pending one,
        // so no stale level is ever queued behind the finger.
        assertNull(coalescer.offer(55))
        assertNull(coalescer.offer(70))
        assertNull(coalescer.offer(62))
        assertEquals(62, coalescer.complete(40))
        assertNull(coalescer.complete(62))
        // Dragging back to the level in flight needs no follow-up.
        assertEquals(62, coalescer.offer(62))
        assertNull(coalescer.offer(80))
        assertNull(coalescer.offer(62))
        assertNull(coalescer.complete(62))
    }

    @Test
    fun `brightness grace readback failure and displays stay apart`() {
        val one = DisplayState(appId, "Laptop", 50, true, "internal")
        val two = DisplayState(otherId, "Monitor", 30, true, "external")
        var pending = pendingBrightnessWithLevel(emptyMap(), appId, 80, 1_000L)
        // A stale poll inside the grace changes nothing, and only the
        // dragged display is outvoted — duplicates move together, the
        // other screen and the selector never fight it.
        pending = reconciledPendingBrightness(pending, listOf(one, two), 1_500L, emptySet())
        assertEquals(80, pending[appId]?.level)
        assertEquals(
            listOf(80, 30),
            shownDisplays(listOf(one, two), pending)?.map { it.brightness },
        )
        // Under a finger it stands past the grace; after it, a change
        // made on the PC is followed.
        assertEquals(
            80,
            reconciledPendingBrightness(pending, listOf(one), 9_000L, setOf(appId))[appId]
                ?.level,
        )
        assertTrue(
            reconciledPendingBrightness(pending, listOf(one), 9_000L, emptySet()).isEmpty(),
        )
        assertEquals(pending, expiredPendingBrightness(pending, 9_000L, setOf(appId)))
        assertTrue(expiredPendingBrightness(pending, 9_000L, emptySet()).isEmpty())
        // The PC reporting the level ends the grace at once.
        assertTrue(
            reconciledPendingBrightness(
                pending, listOf(one.copy(brightness = 80)), 1_500L, emptySet(),
            ).isEmpty(),
        )
        // A display gone or unreadable takes its pending level with it.
        assertTrue(reconciledPendingBrightness(pending, listOf(two), 1_500L, emptySet()).isEmpty())
        assertTrue(
            reconciledPendingBrightness(
                pending, listOf(one.copy(brightness = null)), 1_500L, emptySet(),
            ).isEmpty(),
        )

        // The readback wins over the level sent — coarse monitor steps
        // included — but never over a newer level the finger chose.
        assertEquals(
            78,
            pendingBrightnessAfterReadback(pending, appId, 80, 78, 2_000L)[appId]?.level,
        )
        val newer = mapOf(appId to PendingVolume(90, 2_000L))
        assertEquals(newer, pendingBrightnessAfterReadback(newer, appId, 80, 78, 2_100L))
        // A refusal reverts its own level only.
        assertTrue(pendingBrightnessAfterFailure(pending, appId, 80).isEmpty())
        assertEquals(newer, pendingBrightnessAfterFailure(newer, appId, 80))
    }
}
