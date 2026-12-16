package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.PanelConfigSyncDecision
import com.rayed.deck.data.RemotePanelConfig
import com.rayed.deck.data.SyncMark
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.data.isPanelConfigUnsupported
import com.rayed.deck.data.panelConfigHash
import com.rayed.deck.data.panelConfigSyncDecision
import com.rayed.deck.data.parsePanelConfigRevision
import com.rayed.deck.data.parseRemotePanelConfig
import com.rayed.deck.model.Actions
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.readableOnColour
import com.rayed.deck.util.sanitizePanelSettings
import com.rayed.deck.util.tileTitle
import com.rayed.deck.util.validTile
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PanelConfigSyncTests {

    private fun renamedLayout(): PanelLayouts {
        val defaults = defaultPanelLayouts()
        return defaults.copy(
            home = PageLayout(
                defaults.home.tiles.map { tile ->
                    when (tile.id) {
                        "home.clock" -> tile.copy(
                            config = TileConfig(
                                titleOverride = "Desk clock",
                                subtitleOverride = "Dhaka",
                            ),
                        )
                        "home.shortcuts" -> tile.copy(
                            config = tile.config.copy(
                                titleOverride = "Quick",
                                shortcutLabels = listOf("Web", "", "Files!"),
                            ),
                        )
                        else -> tile
                    }
                },
            ),
        )
    }

    private fun config(): PanelConfig = PanelConfig(
        name = "Rayed",
        layout = renamedLayout(),
        settings = PanelSettings(
            idleDimMinutes = 10,
            use24HourClock = true,
            showClockSeconds = true,
            controlIds = Actions.defaultControlIds.reversed(),
            homeShortcutIds = Actions.defaultHomeShortcutIds.reversed(),
            githubRepo = "someone/thing",
            accent = AccentColour.PURPLE,
            customAccent = 0xFF123456L,
            theme = DeckThemeChoice.SOFT_DARK,
            cardCorners = CardCorners.ROUND,
            textSize = PanelTextSize.LARGE,
            startPage = PanelPage.CONTROLS,
            showHeaderBattery = false,
            showHeaderPcName = false,
            showHeaderConnection = false,
            idleDimLevel = IdleDimLevel.LIGHT,
            alertThreshold = AlertThreshold.EIGHTY,
            showClockDate = false,
            showGitHubCi = false,
            warningColour = 0xFFAABBCCL,
            criticalColour = 0xFF010203L,
        ),
    )

    private fun encoded(): JSONObject = JSONObject(encodePanelConfig(config()).toString())

    @Test
    fun `a whole document round trips, renamed text and custom accent included`() {
        val decoded = decodePanelConfig(encoded())
        assertEquals(config(), decoded)
        assertEquals(panelConfigHash(config()), panelConfigHash(decoded!!))
        assertEquals(64, panelConfigHash(config()).length)
    }

    @Test
    fun `the document is exactly the shared shape`() {
        val root = encoded()
        assertEquals(setOf("version", "name", "layout", "settings"), root.keys().asSequence().toSet())
        assertEquals(1, root.getInt("version"))
        assertEquals("Rayed", root.getString("name"))
        assertEquals(1, root.getJSONObject("layout").getInt("version"))
        val settings = root.getJSONObject("settings")
        assertEquals(
            setOf(
                "idleDimMinutes", "use24HourClock", "showClockSeconds", "controlIds",
                "homeShortcutIds", "githubRepo", "accent", "customAccent", "theme",
                "cardCorners", "textSize", "startPage", "showHeaderBattery",
                "showHeaderPcName", "showHeaderConnection", "idleDimLevel",
                "alertThreshold", "showClockDate", "showGitHubCi", "warningColour",
                "criticalColour", "pageCycleEnabled",
            ),
            settings.keys().asSequence().toSet(),
        )
        assertEquals("PURPLE", settings.getString("accent"))
        assertEquals("#123456", settings.getString("customAccent"))
        assertEquals("#AABBCC", settings.getString("warningColour"))
        // No custom accent is a real JSON null, never an absent field.
        val plain = encodePanelConfig(config().copy(settings = PanelSettings()))
        assertTrue(plain.getJSONObject("settings").isNull("customAccent"))
        assertNull(decodePanelConfig(plain)?.settings?.customAccent)
    }

    @Test
    fun `one bad field refuses the whole document, never part of it`() {
        val mutations = listOf<(JSONObject) -> Unit>(
            { it.put("version", 2) },
            { it.put("version", "1") },
            { it.put("name", "  ") },
            { it.put("name", "x".repeat(31)) },
            { it.remove("layout") },
            { it.getJSONObject("layout").getJSONObject("pages").remove("home") },
            {
                // An overlapping page is corrupt, not a page to default.
                val home = it.getJSONObject("layout").getJSONObject("pages")
                    .getJSONArray("home")
                home.getJSONObject(1).put("column", 0)
            },
            {
                val home = it.getJSONObject("layout").getJSONObject("pages")
                    .getJSONArray("home")
                home.getJSONObject(0).put("kind", "SHELL")
            },
            { it.getJSONObject("settings").put("accent", "TEAL") },
            { it.getJSONObject("settings").put("theme", "light") },
            { it.getJSONObject("settings").remove("showGitHubCi") },
            { it.getJSONObject("settings").put("use24HourClock", "yes") },
            { it.getJSONObject("settings").put("idleDimMinutes", 2.5) },
            { it.getJSONObject("settings").put("customAccent", "blue") },
            { it.getJSONObject("settings").put("customAccent", "#12345") },
            { it.getJSONObject("settings").remove("customAccent") },
            { it.getJSONObject("settings").put("warningColour", "#GGGGGG") },
            { it.getJSONObject("settings").put("controlIds", "chrome") },
            { it.getJSONObject("settings").put("controlIds", JSONArray(listOf(1, 2))) },
            { it.getJSONObject("settings").put("startPage", "MIDDLE") },
        )
        mutations.forEach { mutate ->
            val root = encoded()
            mutate(root)
            assertNull(decodePanelConfig(root))
        }
    }

    @Test
    fun `settings the panel would not save are sanitised, not refused`() {
        val root = encoded()
        root.getJSONObject("settings").apply {
            put("idleDimMinutes", 3)
            put("githubRepo", "https://example.com/a/b")
            put("controlIds", JSONArray(listOf(Actions.CHROME, Actions.FILES)))
        }
        val decoded = decodePanelConfig(root)!!
        assertEquals(5, decoded.settings.idleDimMinutes)
        assertEquals("", decoded.settings.githubRepo)
        assertEquals(Actions.defaultControlIds, decoded.settings.controlIds)
        // The layout, which is what the tiles really are, is untouched.
        assertEquals(renamedLayout(), decoded.layout)
    }

    @Test
    fun `the agent answer parses empty, synced and pending`() {
        val empty = parseRemotePanelConfig(
            """{"revision":0,"pendingRevision":null,"config":null,"pendingConfig":null}""",
        )!!
        assertEquals(RemotePanelConfig(revision = 0L), empty)

        val body = JSONObject()
            .put("revision", 4)
            .put("pendingRevision", 5)
            .put("config", encodePanelConfig(config()))
            .put("pendingConfig", encodePanelConfig(config().copy(name = "Nusu")))
        val remote = parseRemotePanelConfig(body.toString())!!
        assertEquals(4L, remote.revision)
        assertEquals(5L, remote.pendingRevision)
        assertEquals("Rayed", remote.config?.name)
        assertEquals("Nusu", remote.pendingConfig?.name)
        assertFalse(remote.configInvalid)
        assertFalse(remote.pendingInvalid)
        assertEquals(panelConfigHash(config()), remote.configHash)
    }

    @Test
    fun `a corrupt or half arrived document is invalid in place`() {
        val bad = encoded().put("name", "")
        val remote = parseRemotePanelConfig(
            JSONObject()
                .put("revision", 4)
                .put("pendingRevision", 5)
                .put("config", encodePanelConfig(config()))
                .put("pendingConfig", bad)
                .toString(),
        )!!
        assertTrue(remote.pendingInvalid)
        assertNull(remote.pendingConfig)
        assertEquals(5L, remote.pendingRevision)

        // A revision with no document, and a pending document with no
        // revision, are not an empty PC either.
        assertTrue(
            parseRemotePanelConfig(
                """{"revision":3,"pendingRevision":null,"config":null,"pendingConfig":null}""",
            )!!.configInvalid,
        )
        assertTrue(
            parseRemotePanelConfig(
                JSONObject()
                    .put("revision", 0)
                    .put("pendingRevision", JSONObject.NULL)
                    .put("config", JSONObject.NULL)
                    .put("pendingConfig", encodePanelConfig(config()))
                    .toString(),
            )!!.pendingInvalid,
        )
        assertNull(parseRemotePanelConfig("not json"))
        assertNull(parseRemotePanelConfig("""{"revision":"4"}"""))
        assertNull(parseRemotePanelConfig("""{"revision":4}"""))
        assertEquals(7L, parsePanelConfigRevision("""{"revision":7}"""))
        assertNull(parsePanelConfigRevision("""{"revision":0}"""))
        assertNull(parsePanelConfigRevision("{}"))
    }

    private val mine = config()
    private val theirs = config().copy(name = "Nusu")

    private fun remote(
        revision: Long,
        hash: String? = "a",
        pendingRevision: Long? = null,
        pendingHash: String? = null,
    ) = RemotePanelConfig(
        revision = revision,
        config = if (hash == null) null else mine,
        configHash = hash,
        pendingRevision = pendingRevision,
        pendingConfig = if (pendingHash == null) null else theirs,
        pendingHash = pendingHash,
    )

    @Test
    fun `the phone uploads first, then only when it changed`() {
        assertEquals(
            PanelConfigSyncDecision.Upload(0L),
            panelConfigSyncDecision(SyncMark(), "a", RemotePanelConfig(0L), false),
        )
        // Clean at the agent's revision: no upload every two seconds.
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", remote(3L), false),
        )
        assertEquals(
            PanelConfigSyncDecision.Upload(3L),
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", remote(3L), false),
        )
        // A document the agent refused is not offered again unchanged.
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", remote(3L), false, "b"),
        )
        // An agent wiped or rolled back gets the phone's document again.
        assertEquals(
            PanelConfigSyncDecision.Upload(0L),
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", RemotePanelConfig(0L), false),
        )
        assertEquals(
            PanelConfigSyncDecision.Upload(2L),
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", remote(2L, "z"), false),
        )
        // Clean at the same revision, the agent's spelling is not fought.
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", remote(3L, "z"), false),
        )
    }

    @Test
    fun `a lost upload answer adopts the revision, not the document`() {
        assertEquals(
            PanelConfigSyncDecision.AdoptRevision(4L, "b"),
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", remote(4L, "b"), false),
        )
    }

    @Test
    fun `a pending editor save wins over a phone edit, and waits for a draft`() {
        val pending = remote(3L, "a", pendingRevision = 4L, pendingHash = "p")
        assertEquals(
            PanelConfigSyncDecision.ApplyPending(theirs, 4L, "p"),
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", pending, false),
        )
        // Dirty since the base: superseded, because the protocol can
        // only deadlock the other way.
        assertEquals(
            PanelConfigSyncDecision.ApplyPending(theirs, 4L, "p"),
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", pending, false),
        )
        // Settings or the layout editor open: whole, on close.
        assertEquals(
            PanelConfigSyncDecision.Deferred,
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", pending, true),
        )
        // Already applied, acknowledgement lost: ack again, apply nothing.
        assertEquals(
            PanelConfigSyncDecision.AckPending(4L),
            panelConfigSyncDecision(SyncMark(4L, "p"), "p", pending, false),
        )
        assertEquals(
            PanelConfigSyncDecision.AckPending(4L),
            panelConfigSyncDecision(SyncMark(4L, "p"), "b", pending, true),
        )
    }

    @Test
    fun `an invalid pending save is never applied or acknowledged`() {
        val invalid = remote(3L, "a", pendingRevision = 4L).copy(pendingInvalid = true)
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", invalid, false),
        )
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", invalid, false),
        )
    }

    @Test
    fun `a newer synced document comes back only to a clean phone`() {
        assertEquals(
            PanelConfigSyncDecision.ApplyRemote(mine, 5L, "z"),
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", remote(5L, "z"), false),
        )
        assertEquals(
            PanelConfigSyncDecision.Deferred,
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", remote(5L, "z"), true),
        )
        // The phone's own change is the source of truth, against the
        // agent's current revision: the 409 retry's safe case.
        assertEquals(
            PanelConfigSyncDecision.Upload(5L),
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", remote(5L, "z"), false),
        )
        val unreadable = RemotePanelConfig(revision = 5L, configInvalid = true)
        assertEquals(
            PanelConfigSyncDecision.Upload(5L),
            panelConfigSyncDecision(SyncMark(3L, "a"), "b", unreadable, false),
        )
        assertEquals(
            PanelConfigSyncDecision.Nothing,
            panelConfigSyncDecision(SyncMark(3L, "a"), "a", unreadable, false),
        )
    }

    @Test
    fun `only an agent without the route turns sync off`() {
        assertTrue(isPanelConfigUnsupported(404))
        assertTrue(isPanelConfigUnsupported(405))
        listOf(0, 200, 400, 401, 409, 500).forEach {
            assertFalse(isPanelConfigUnsupported(it))
        }
    }

    @Test
    fun `renamed text rides the layout codec, old layouts untouched`() {
        val defaults = defaultPanelLayouts()
        assertFalse(encodePanelLayouts(defaults).contains("Override"))
        assertEquals(defaults, decodePanelLayouts(encodePanelLayouts(defaults), defaults))
        val renamed = renamedLayout()
        assertEquals(
            renamed,
            decodePanelLayouts(encodePanelLayouts(renamed), defaults),
        )
    }

    @Test
    fun `unusable overrides drop to the default, never the page`() {
        fun clock(config: TileConfig) = validTile(
            PanelTile("home.clock", TileKind.CLOCK, GridRect(0, 0, 14, 13), config),
        )!!
        // Exact limits stand; one past them does not.
        assertEquals(
            "x".repeat(32),
            clock(TileConfig(titleOverride = "x".repeat(32))).config.titleOverride,
        )
        assertNull(clock(TileConfig(titleOverride = "x".repeat(33))).config.titleOverride)
        assertEquals(
            "y".repeat(48),
            clock(TileConfig(subtitleOverride = "y".repeat(48))).config.subtitleOverride,
        )
        assertNull(
            clock(TileConfig(subtitleOverride = "y".repeat(49))).config.subtitleOverride,
        )
        assertNull(clock(TileConfig(titleOverride = "   ")).config.titleOverride)
        assertEquals(
            "Desk",
            clock(TileConfig(titleOverride = "  Desk\u0000 ")).config.titleOverride,
        )
        // Button names belong to the Shortcuts card alone.
        assertEquals(
            emptyList<String>(),
            clock(TileConfig(shortcutLabels = listOf("A"))).config.shortcutLabels,
        )
    }

    @Test
    fun `shortcut labels are four at most, blank for default`() {
        val tile = validTile(
            PanelTile(
                "home.shortcuts",
                TileKind.SHORTCUTS,
                GridRect(25, 13, 11, 11),
                TileConfig(
                    shortcutIds = Actions.defaultHomeShortcutIds,
                    shortcutLabels = listOf("Web", "x".repeat(25), "z".repeat(24), "", "extra"),
                ),
            ),
        )!!
        assertEquals(listOf("Web", "", "z".repeat(24)), tile.config.shortcutLabels)
    }

    @Test
    fun `an editor title wins over every default name`() {
        fun tile(kind: TileKind, config: TileConfig) =
            PanelTile("t", kind, GridRect(0, 0, 12, 12), config)
        assertEquals(
            "Renamed",
            tileTitle(
                tile(
                    TileKind.ACTION,
                    TileConfig(
                        actionId = Actions.CHROME,
                        label = "Mine",
                        titleOverride = "Renamed",
                    ),
                ),
            ),
        )
        assertEquals(
            "Renamed",
            tileTitle(
                tile(
                    TileKind.PC_APP,
                    TileConfig(appLabel = "OBS", titleOverride = "Renamed"),
                ),
            ),
        )
        assertEquals(
            "Renamed",
            tileTitle(
                tile(TileKind.STAT, TileConfig(stat = StatMetric.PING, titleOverride = "Renamed")),
            ),
        )
        assertEquals(
            "Renamed",
            tileTitle(tile(TileKind.NOTE, TileConfig(note = "Hi", titleOverride = "Renamed"))),
        )
        assertEquals("Clock", tileTitle(tile(TileKind.CLOCK, TileConfig())))
    }

    @Test
    fun `a custom accent sanitises, stores as hex and stays readable`() {
        assertNull(PanelSettings().customAccent)
        assertEquals(
            0xFF123456L,
            sanitizePanelSettings(PanelSettings(customAccent = 0xFF123456L)).customAccent,
        )
        // Alpha, a negative and a value past opaque ARGB are no accent.
        listOf(0x00123456L, -1L, 0x1FFFFFFFFL).forEach {
            assertNull(sanitizePanelSettings(PanelSettings(customAccent = it)).customAccent)
        }
        // The one spelling storage and the document share.
        assertEquals(0xFF123456L, parseHexColour(formatHexColour(0xFF123456L)))
        assertEquals(0xFFFFFFFFL, readableOnColour(0xFF000000L))
        assertEquals(0xFF000000L, readableOnColour(0xFFFFFFFFL))
        assertEquals(0xFF000000L, readableOnColour(0xFFFFFF00L))
        assertEquals(0xFFFFFFFFL, readableOnColour(0xFF00008BL))
        assertEquals(0xFFFFFFFFL, readableOnColour(0xFF5E5CE6L))
    }
}
