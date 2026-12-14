package com.rayed.deck

import com.rayed.deck.model.MediaSelectionMode
import com.rayed.deck.model.MediaSessionState
import com.rayed.deck.model.MediaSessionsState
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.net.agentErrorMessage
import com.rayed.deck.net.mediaSelectBody
import com.rayed.deck.util.MediaSessionMark
import com.rayed.deck.util.isMediaAutoChecked
import com.rayed.deck.util.mediaSessionMark
import com.rayed.deck.util.mediaSessionSubtitle
import com.rayed.deck.util.mediaSwitchCount
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * The v0.3.4 media sessions: an agent that has never heard of them,
 * Auto and a pin, reports that cannot be trusted, and which row the
 * picker checks.
 */
class MediaSessionsTests {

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
          "processes": [{"name": "chrome", "cpuPercent": 12.0, "memoryBytes": 900000000}],
          "volume": {"available": true, "level": 64, "muted": false},
          "media": {"available": true, "title": "A song", "artist": "Someone",
                    "isPlaying": true},
          "actions": [{"id": "chrome", "available": true}]
        }
    """.trimIndent()

    /** The same state with one mediaSessions report appended, as sent. */
    private fun parsed(mediaSessions: String) = JsonParsing.parseState(
        state.replace(
            "\"actions\": [{\"id\": \"chrome\", \"available\": true}]",
            "\"actions\": [{\"id\": \"chrome\", \"available\": true}], " +
                "\"mediaSessions\": $mediaSessions",
        ),
    )

    private val browser = """{"id": "opaque-browser", "appName": "Chrome",
        "title": "A video", "artist": null, "isPlaying": false}"""
    private val player = """{"id": "opaque-player", "appName": "Spotify",
        "title": "A song", "artist": "Someone", "isPlaying": true}"""

    @Test
    fun `an older agent and a null report are no sessions and no switch`() {
        assertNull(JsonParsing.parseState(state).mediaSessions)
        assertNull(parsed("null").mediaSessions)
        // And the card those agents get is the shipped one.
        assertNull(mediaSwitchCount(null))
        assertEquals("A song", JsonParsing.parseState(state).media.title)
    }

    @Test
    fun `auto parses as reported with the selected session named`() {
        val sessions = parsed(
            """{"mode": "auto", "selectedId": "opaque-player",
                "sessions": [$browser, $player]}""",
        ).mediaSessions!!
        assertEquals(MediaSelectionMode.AUTO, sessions.mode)
        assertEquals("opaque-player", sessions.selectedId)
        assertEquals(listOf("Chrome", "Spotify"), sessions.sessions.map { it.appName })
        assertNull(sessions.sessions[0].artist)
        assertFalse(sessions.sessions[0].isPlaying)
        assertEquals("A song", sessions.sessions[1].title)
        assertTrue(sessions.sessions[1].isPlaying)
        assertEquals(2, mediaSwitchCount(sessions))
    }

    @Test
    fun `a pin parses as reported and display strings are cleaned`() {
        val sessions = parsed(
            """{"mode": "pinned", "selectedId": "opaque-browser",
                "sessions": [{"id": "opaque-browser", "appName": "  Chrome  ",
                              "title": "  A video ", "artist": "  ",
                              "isPlaying": false}, $player]}""",
        ).mediaSessions!!
        assertEquals(MediaSelectionMode.PINNED, sessions.mode)
        assertEquals("opaque-browser", sessions.selectedId)
        assertEquals("Chrome", sessions.sessions[0].appName)
        assertEquals("A video", sessions.sessions[0].title)
        assertNull(sessions.sessions[0].artist)
    }

    @Test
    fun `no sessions or one session is no choice worth a switch`() {
        val none = parsed("""{"mode": "auto", "selectedId": null, "sessions": []}""")
            .mediaSessions!!
        assertNull(none.selectedId)
        assertNull(mediaSwitchCount(none))
        val one = parsed(
            """{"mode": "auto", "selectedId": "opaque-player", "sessions": [$player]}""",
        ).mediaSessions!!
        assertNull(mediaSwitchCount(one))
    }

    @Test
    fun `a selection this panel does not understand is no sessions at all`() {
        // An unknown mode is never guessed at as Auto.
        assertNull(
            parsed("""{"mode": "shuffle", "selectedId": null, "sessions": [$player]}""")
                .mediaSessions,
        )
        assertNull(parsed("""{"selectedId": null, "sessions": [$player]}""").mediaSessions)
        assertNull(parsed("""{"mode": "auto", "sessions": "two"}""").mediaSessions)
        assertNull(parsed("\"two\"").mediaSessions)
        assertNull(parsed("[]").mediaSessions)
        // The rest of the report is untouched either way.
        assertEquals("DESK-PC", parsed("\"two\"").hostName)
    }

    @Test
    fun `one bad session costs only itself and a ghost is never selected`() {
        val sessions = parsed(
            """{"mode": "auto", "selectedId": "opaque-gone", "sessions": [
                 "not a session",
                 {"id": "  ", "appName": "Blank id", "isPlaying": true},
                 {"id": "opaque-nameless", "appName": "  ", "isPlaying": true},
                 {"id": "opaque-vague", "appName": "Vague", "isPlaying": "yes"},
                 {"id": 7, "appName": "Numbered", "isPlaying": true},
                 $browser, $browser, $player]}""",
        ).mediaSessions!!
        // The two real sessions, the duplicate once, in the PC's order.
        assertEquals(
            listOf("opaque-browser", "opaque-player"),
            sessions.sessions.map { it.id },
        )
        assertNull(sessions.selectedId)
        assertEquals(MediaSelectionMode.AUTO, sessions.mode)
    }

    @Test
    fun `a pin whose session ended keeps its mode so auto can be picked`() {
        val sessions = parsed(
            """{"mode": "pinned", "selectedId": "opaque-gone",
                "sessions": [$browser, $player]}""",
        ).mediaSessions!!
        assertEquals(MediaSelectionMode.PINNED, sessions.mode)
        assertNull(sessions.selectedId)
        assertEquals(2, mediaSwitchCount(sessions))
        assertFalse(isMediaAutoChecked(sessions))
        sessions.sessions.forEach {
            assertEquals(MediaSessionMark.NONE, mediaSessionMark(sessions, it))
        }
    }

    @Test
    fun `ids are kept exactly as issued and everything is bounded`() {
        val longTitle = "x".repeat(300)
        val sessions = parsed(
            """{"mode": "auto", "selectedId": " id with spaces ",
                "sessions": [{"id": " id with spaces ", "appName": "Odd",
                              "title": "$longTitle", "artist": 7,
                              "isPlaying": true},
                             {"id": "${"y".repeat(513)}", "appName": "Huge",
                              "isPlaying": true},
                             {"id": "bad\u0001id", "appName": "Control",
                              "isPlaying": true}]}""",
        ).mediaSessions!!
        // Opaque means opaque: not trimmed, not rewritten.
        assertEquals(listOf(" id with spaces "), sessions.sessions.map { it.id })
        assertEquals(" id with spaces ", sessions.selectedId)
        assertEquals(120, sessions.sessions[0].title!!.length)
        assertNull(sessions.sessions[0].artist)

        val many = (1..20).joinToString(",") {
            """{"id": "opaque-$it", "appName": "App $it", "isPlaying": false}"""
        }
        val capped = parsed(
            """{"mode": "auto", "selectedId": null, "sessions": [$many]}""",
        ).mediaSessions!!
        assertEquals(16, capped.sessions.size)
        assertEquals("opaque-1", capped.sessions.first().id)
    }

    @Test
    fun `the check is the choice and showing is only showing`() {
        val chrome = MediaSessionState("a", "Chrome", "A video", null, false)
        val spotify = MediaSessionState("b", "Spotify", "A song", "Someone", true)

        val auto = MediaSessionsState(MediaSelectionMode.AUTO, "b", listOf(chrome, spotify))
        assertTrue(isMediaAutoChecked(auto))
        assertEquals(MediaSessionMark.SHOWING, mediaSessionMark(auto, spotify))
        assertEquals(MediaSessionMark.NONE, mediaSessionMark(auto, chrome))

        val pinned =
            MediaSessionsState(MediaSelectionMode.PINNED, "a", listOf(chrome, spotify))
        assertFalse(isMediaAutoChecked(pinned))
        assertEquals(MediaSessionMark.PINNED, mediaSessionMark(pinned, chrome))
        assertEquals(MediaSessionMark.NONE, mediaSessionMark(pinned, spotify))
    }

    @Test
    fun `a session line says what it is playing or that it did not say`() {
        assertEquals(
            "A song \u00b7 Someone",
            mediaSessionSubtitle(MediaSessionState("b", "Spotify", "A song", "Someone", true)),
        )
        assertEquals(
            "A video",
            mediaSessionSubtitle(MediaSessionState("a", "Chrome", "A video", null, false)),
        )
        assertEquals(
            "No title reported",
            mediaSessionSubtitle(MediaSessionState("c", "Player", null, null, false)),
        )
    }

    @Test
    fun `selecting sends the opaque id or a real json null for auto`() {
        assertEquals("opaque-player", JSONObject(mediaSelectBody("opaque-player")).getString("id"))
        assertEquals(" id with spaces ", JSONObject(mediaSelectBody(" id with spaces ")).getString("id"))
        val auto = JSONObject(mediaSelectBody(null))
        assertTrue(auto.has("id"))
        assertTrue(auto.isNull("id"))
    }

    @Test
    fun `a refused selection says exactly what the pc said`() {
        assertEquals(
            "That media session is no longer available.",
            agentErrorMessage(
                409,
                """{"ok": false, "message": "That media session is no longer available."}""",
            ),
        )
        // The older error shape still wins, and a success message is
        // never mistaken for a failure.
        assertEquals(
            "No.",
            agentErrorMessage(409, """{"error": "No.", "ok": false, "message": "Other."}"""),
        )
        assertTrue(
            agentErrorMessage(409, """{"ok": true, "message": "Done."}""")
                .contains("not available"),
        )
    }
}
