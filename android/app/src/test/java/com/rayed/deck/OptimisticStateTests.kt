package com.rayed.deck

import com.rayed.deck.model.Actions
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.StateRefreshGate
import com.rayed.deck.net.pollDelayMs
import com.rayed.deck.util.INITIAL_PANEL_PAGE_INDEX
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PendingSeek
import com.rayed.deck.util.PendingVolume
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.availableProcessSorts
import com.rayed.deck.util.effectiveProcessSort
import com.rayed.deck.util.homeShortcutTiles
import com.rayed.deck.util.isCompleteHomeShortcutSelection
import com.rayed.deck.util.mediaIdentity
import com.rayed.deck.util.moveTileId
import com.rayed.deck.util.pageDots
import com.rayed.deck.util.pendingSeekAfterFailure
import com.rayed.deck.util.pendingSeekPositionMs
import com.rayed.deck.util.pendingToggleAfterFailure
import com.rayed.deck.util.pendingToggleAfterTap
import com.rayed.deck.util.processSortFromStored
import com.rayed.deck.util.processesForSort
import com.rayed.deck.util.reconciledPendingSeek
import com.rayed.deck.util.reconciledPendingToggle
import com.rayed.deck.util.reconciledPendingVolume
import com.rayed.deck.util.sanitizeControlIds
import com.rayed.deck.util.sanitizeHomeShortcutIds
import com.rayed.deck.util.toggleHomeShortcutId
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Swipe order and the dots that only report it. */
class PanelPageTests {

    @Test
    fun `system first home in the middle controls third`() {
        assertEquals(
            listOf(PanelPage.SYSTEM, PanelPage.HOME, PanelPage.CONTROLS),
            PanelPage.entries,
        )
        assertEquals(1, INITIAL_PANEL_PAGE_INDEX)
        assertEquals(PanelPage.HOME, PanelPage.entries[INITIAL_PANEL_PAGE_INDEX])
    }

    @Test
    fun `one dot lit for the page showing`() {
        assertEquals(listOf(true, false, false), pageDots(0))
        assertEquals(listOf(false, true, false), pageDots(1))
        assertEquals(listOf(false, false, true), pageDots(2))
        // A position outside the pages lights the nearest, never none.
        assertEquals(listOf(true, false, false), pageDots(-1))
        assertEquals(listOf(false, false, true), pageDots(9))
        assertEquals(emptyList<Boolean>(), pageDots(0, pageCount = 0))
    }
}

/** A tap shows at once, and the PC still wins in the end. */
class OptimisticToggleTests {

    private val track = mediaIdentity("A song", "Someone")

    @Test
    fun `a stale poll cannot snap the icon back`() {
        // Playing, tapped pause at t=1000.
        val pending = pendingToggleAfterTap(
            displayed = true,
            nowMs = 1_000,
            identity = track,
            sequence = 1,
        )
        assertFalse(pending.value)
        // The poll already in flight still says playing, and so does
        // the immediate refresh that beat the app's own report.
        assertEquals(pending, reconciledPendingToggle(pending, true, 1_100, track))
        assertEquals(pending, reconciledPendingToggle(pending, true, 1_500, track))
        // The PC catches up: the grace is done, and a later change on
        // the PC is news again rather than the tap resurrected.
        assertNull(reconciledPendingToggle(pending, false, 1_600, track))
    }

    @Test
    fun `the grace ends on its own and a new track ends it sooner`() {
        val pending = pendingToggleAfterTap(true, 1_000, track, sequence = 1)
        assertEquals(pending, reconciledPendingToggle(pending, true, 3_999, track))
        assertNull(reconciledPendingToggle(pending, true, 4_000, track))
        val other = mediaIdentity("Another song", "Someone")
        assertNull(reconciledPendingToggle(pending, true, 1_100, other))
        assertNull(reconciledPendingToggle(pending, true, 1_100, null))
        assertNull(reconciledPendingToggle(null, true, 1_100, track))
        // Title and artist are the track; nothing playing is no track.
        assertNull(mediaIdentity(null, "Someone"))
        assertEquals(track, mediaIdentity("A song", "Someone"))
        assertTrue(mediaIdentity("A song", null) != track)
    }

    @Test
    fun `repeated taps toggle what is showing and failures revert their own`() {
        val first = pendingToggleAfterTap(true, 1_000, track, sequence = 1)
        // Tapped again before any answer: back to playing, from the
        // paused icon the user was looking at.
        val second = pendingToggleAfterTap(first.value, 1_200, track, sequence = 2)
        assertTrue(second.value)
        // The first request failing late must not revert the second.
        assertEquals(second, pendingToggleAfterFailure(second, sequence = 1))
        assertNull(pendingToggleAfterFailure(second, sequence = 2))
        // Mute belongs to the PC, not a track, and reads the same way.
        val muted = pendingToggleAfterTap(false, 1_000, null, sequence = 3)
        assertTrue(muted.value)
        assertEquals(muted, reconciledPendingToggle(muted, false, 1_400, null))
        assertNull(reconciledPendingToggle(muted, true, 1_800, null))
    }

    @Test
    fun `the volume finger wins during and just after the drag`() {
        val pending = PendingVolume(level = 30, atMs = 1_000)
        // Down, even held still past the grace, and even when a poll
        // happens to report the level being passed through.
        assertEquals(pending, reconciledPendingVolume(pending, 64, 9_000, true))
        assertEquals(pending, reconciledPendingVolume(pending, 30, 1_100, true))
        // Lifted: a stale poll inside the grace changes nothing.
        assertEquals(pending, reconciledPendingVolume(pending, 64, 1_200, false))
        // Reported, or never reported: polling takes over again.
        assertNull(reconciledPendingVolume(pending, 30, 1_200, false))
        assertNull(reconciledPendingVolume(pending, 64, 4_000, false))
        assertNull(reconciledPendingVolume(null, 64, 1_200, false))
    }

    @Test
    fun `a seek stays where the finger left it until the pc reports it`() {
        val pending = PendingSeek(90_000, atMs = 1_000, identity = track, sequence = 1)
        // Advancing while playing, held while paused, never past the end.
        assertEquals(91_000L, pendingSeekPositionMs(pending, 2_000, true, 180_000))
        assertEquals(90_000L, pendingSeekPositionMs(pending, 2_000, false, 180_000))
        assertEquals(95_000L, pendingSeekPositionMs(pending, 60_000, true, 95_000))
        // A stale poll at the old position cannot snap the bar back.
        assertEquals(
            pending,
            reconciledPendingSeek(pending, 30_000, 1_400, track, isPlaying = true),
        )
        // A coarse report near where the seek landed is the seek.
        assertNull(reconciledPendingSeek(pending, 89_000, 1_400, track, true))
        assertNull(reconciledPendingSeek(pending, 90_400, 1_400, track, true))
        // A new track, the grace running out, and a refusal all end it;
        // an older seek's refusal does not.
        assertNull(
            reconciledPendingSeek(
                pending,
                30_000,
                1_400,
                mediaIdentity("Other", null),
                true,
            ),
        )
        assertNull(reconciledPendingSeek(pending, 30_000, 5_000, track, true))
        assertEquals(pending, pendingSeekAfterFailure(pending, sequence = 0))
        assertNull(pendingSeekAfterFailure(pending, sequence = 1))
    }
}

/** One fetch at a time, on a steady period. */
class StateRefreshTests {

    @Test
    fun `overlapping wishes collapse into one more fetch`() {
        val gate = StateRefreshGate()
        assertTrue(gate.request())
        // The poll tick, a tap and its follow-up all wish at once.
        assertFalse(gate.request())
        assertFalse(gate.request())
        // Exactly one more fetch, however many wished.
        assertTrue(gate.complete())
        assertFalse(gate.complete())
        // And the gate is free again.
        assertTrue(gate.request())
        gate.abandon()
        assertTrue(gate.request())
        assertFalse(gate.complete())
    }

    @Test
    fun `ticks start a period apart not a request plus a period`() {
        // A 120ms fetch waits the remainder of its second.
        assertEquals(880L, pollDelayMs(tickStartedAtMs = 1_000, nowMs = 1_120))
        assertEquals(1_000L, pollDelayMs(tickStartedAtMs = 1_000, nowMs = 1_000))
        // A fetch that overran its period waits nothing.
        assertEquals(0L, pollDelayMs(tickStartedAtMs = 1_000, nowMs = 2_400))
    }
}

/** The agent's per-metric rankings, and an agent without them. */
class ProcessRankingTests {

    private val state = """
        {
          "hostName": "DESK-PC",
          "uptimeSeconds": 23040,
          "cpuPercent": 34.5,
          "cpuHistory": [10.0, 20.0, 34.5],
          "memory": {"totalBytes": 17179869184, "usedBytes": 10522669875},
          "network": {
            "downBytesPerSecond": 6000000.0,
            "upBytesPerSecond": 1200000.0,
            "historyDownBytesPerSecond": [100.0, 6000000.0]
          },
          "disks": [{"name": "C:", "label": "Windows",
                     "totalBytes": 512110190592, "freeBytes": 195000000000}],
          "processes": [{"name": "chrome", "cpuPercent": 12.0, "memoryBytes": 900000000},
                        {"name": "Code", "cpuPercent": 4.0, "memoryBytes": 400000000}],
          "volume": {"available": true, "level": 64, "muted": false},
          "media": {"available": true, "title": "A song", "artist": "Someone",
                    "isPlaying": true},
          "actions": [{"id": "chrome", "available": true}]
        }
    """.trimIndent()

    private fun withRankings(rankings: String) = JsonParsing.parseState(
        state.replace(
            "\"actions\": [{\"id\": \"chrome\", \"available\": true}]",
            "\"actions\": [{\"id\": \"chrome\", \"available\": true}], " +
                "\"processRankings\": $rankings",
        ),
    )

    @Test
    fun `true rankings parse and a later metric is ignored`() {
        val parsed = withRankings(
            """
            {"cpu": [{"name": "chrome", "cpuPercent": 12.0, "memoryBytes": 900000000}],
             "ram": [{"name": "photoshop", "cpuPercent": 0.5, "memoryBytes": 4000000000},
                     {"name": "chrome", "cpuPercent": 12.0, "memoryBytes": 900000000}],
             "gpu": [{"name": "whatever", "gpuPercent": 80.0}]}
            """.trimIndent(),
        )
        // RAM's leader is not even in the CPU list: a real ranking.
        assertEquals(
            listOf("photoshop", "chrome"),
            processesForSort(parsed.processes, parsed.processRankings, ProcessSort.RAM)
                .map { it.name },
        )
        assertEquals(
            listOf("chrome"),
            processesForSort(parsed.processes, parsed.processRankings, ProcessSort.CPU)
                .map { it.name },
        )
        assertEquals(
            listOf(ProcessSort.CPU, ProcessSort.RAM),
            availableProcessSorts(parsed.processRankings),
        )
        assertEquals(
            ProcessSort.RAM,
            effectiveProcessSort(ProcessSort.RAM, parsed.processRankings),
        )
    }

    @Test
    fun `an older agent has no ram option and no pretending`() {
        val parsed = JsonParsing.parseState(state)
        assertNull(parsed.processRankings)
        assertEquals(listOf(ProcessSort.CPU), availableProcessSorts(null))
        // A stored RAM choice is held to CPU, and the list is the plain
        // one as reported, never re-sorted into a fake RAM ranking.
        assertEquals(ProcessSort.CPU, effectiveProcessSort(ProcessSort.RAM, null))
        assertEquals(
            listOf("chrome", "Code"),
            processesForSort(parsed.processes, null, ProcessSort.RAM).map { it.name },
        )
        assertEquals(ProcessSort.RAM, processSortFromStored("RAM"))
        assertEquals(ProcessSort.GPU, processSortFromStored("GPU"))
        assertEquals(ProcessSort.NETWORK, processSortFromStored("NETWORK"))
        assertEquals(ProcessSort.CPU, processSortFromStored("DISK"))
        assertEquals(ProcessSort.CPU, processSortFromStored(null))
    }

    @Test
    fun `malformed rankings are no rankings never a crash`() {
        listOf(
            "null",
            "\"rankings\"",
            "{\"cpu\": []}",
            "{\"cpu\": [], \"ram\": \"lots\"}",
            "{\"cpu\": [{\"name\": \"chrome\"}], \"ram\": []}",
            "{\"cpu\": [], \"ram\": [{\"name\": \"x\", \"cpuPercent\": \"1\", " +
                "\"memoryBytes\": 5}]}",
            "{\"cpu\": [], \"ram\": [{\"name\": \" \", \"cpuPercent\": 1.0, " +
                "\"memoryBytes\": 5}]}",
        ).forEach { assertNull(it, withRankings(it).processRankings) }
        // Empty but real rankings are rankings, and numbers clamp.
        val empty = withRankings("{\"cpu\": [], \"ram\": []}")
        assertEquals(emptyList<Any>(), empty.processRankings?.ram)
        val clamped = withRankings(
            "{\"cpu\": [{\"name\": \"x\", \"cpuPercent\": 400.0, " +
                "\"memoryBytes\": -5}], \"ram\": []}",
        )
        assertEquals(100.0, clamped.processRankings?.cpu?.single()?.cpuPercent)
        assertEquals(0L, clamped.processRankings?.cpu?.single()?.memoryBytes)
    }
}

/** The user's order, for both grids, and the upgrade that keeps it. */
class TileOrderTests {

    @Test
    fun `a selection stored before reordering keeps its catalogue order`() {
        // What v0.3.1 wrote for this pick, catalogue order and all.
        val stored = listOf(
            "chrome", "brave", "edge", "files", "notepad", "calculator",
            "sleep-pc", "display-off",
        )
        assertEquals(stored, sanitizeControlIds(stored))
        // And an order the user made since is honoured as written.
        assertEquals(stored.reversed(), sanitizeControlIds(stored.reversed()))
    }

    @Test
    fun `arrows move one tile and the rest keep their order`() {
        val ids = Actions.defaultControlIds
        assertEquals(
            listOf(
                "vscode", "chrome", "files", "premiere", "task-manager",
                "settings", "mute-volume", "lock-pc",
            ),
            moveTileId(ids, "chrome", 1),
        )
        assertEquals(
            listOf(
                "chrome", "vscode", "files", "premiere", "task-manager",
                "settings", "lock-pc", "mute-volume",
            ),
            moveTileId(ids, "lock-pc", -1),
        )
        // The ends, an unchosen tile and no move at all simply stay.
        assertEquals(ids, moveTileId(ids, "chrome", -1))
        assertEquals(ids, moveTileId(ids, "lock-pc", 1))
        assertEquals(ids, moveTileId(ids, "brave", -1))
        assertEquals(ids, moveTileId(ids, "chrome", 0))
    }

    @Test
    fun `home shortcuts are exactly four fixed tiles in order`() {
        assertEquals(
            listOf("chrome", "vscode", "files", "lock-pc"),
            Actions.defaultHomeShortcutIds,
        )
        assertEquals(Actions.defaultHomeShortcutIds, sanitizeHomeShortcutIds(null))
        assertEquals(Actions.defaultHomeShortcutIds, sanitizeHomeShortcutIds(emptyList()))
        val chosen = listOf("sleep-pc", "mute-volume", "notepad", "brave")
        assertEquals(chosen, sanitizeHomeShortcutIds(chosen))
        assertEquals(chosen, homeShortcutTiles(chosen).map { it.id })
        // Junk, a duplicate leaving three, or five chosen: the default
        // whole, never a padded half-memory.
        assertEquals(
            Actions.defaultHomeShortcutIds,
            sanitizeHomeShortcutIds(listOf("chrome", "chrome", "files", "mystery")),
        )
        assertEquals(
            Actions.defaultHomeShortcutIds,
            sanitizeHomeShortcutIds(chosen + "chrome"),
        )
        // Confirmations and mute are ordinary picks; the panel asks
        // first or shows the muted state wherever they sit.
        assertTrue(chosen.any { it in Actions.confirmedIds })

        var selected = Actions.defaultHomeShortcutIds
        assertEquals(selected, toggleHomeShortcutId(selected, "brave"))
        assertEquals(selected, toggleHomeShortcutId(selected, "not-a-tile"))
        selected = toggleHomeShortcutId(selected, "vscode")
        assertEquals(listOf("chrome", "files", "lock-pc"), selected)
        assertFalse(isCompleteHomeShortcutSelection(selected))
        selected = toggleHomeShortcutId(selected, "brave")
        // Appended; what was arranged was not shuffled.
        assertEquals(listOf("chrome", "files", "lock-pc", "brave"), selected)
        assertTrue(isCompleteHomeShortcutSelection(selected))
        assertEquals(
            listOf("chrome", "lock-pc", "files", "brave"),
            moveTileId(selected, "lock-pc", -1),
        )
    }
}
