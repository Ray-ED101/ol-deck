package com.rayed.deck

import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.decodePanelConfig
import com.rayed.deck.data.decodePanelLayouts
import com.rayed.deck.data.decodePanelLayoutsStrict
import com.rayed.deck.data.encodePanelConfig
import com.rayed.deck.data.encodePanelLayouts
import com.rayed.deck.data.encodePanelLayoutsJson
import com.rayed.deck.model.Actions
import com.rayed.deck.model.PcCommandKind
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.JsonParsing
import com.rayed.deck.util.CUSTOM_TILE_KINDS
import com.rayed.deck.util.GridRect
import com.rayed.deck.util.PageLayout
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTile
import com.rayed.deck.util.StatMetric
import com.rayed.deck.util.TILE_ICON_NAMES
import com.rayed.deck.util.TileConfig
import com.rayed.deck.util.TileKind
import com.rayed.deck.util.TileLimits
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.defaultTileSize
import com.rayed.deck.util.isCommandId
import com.rayed.deck.util.prebuiltLabel
import com.rayed.deck.util.removeTile
import com.rayed.deck.util.tileLimits
import com.rayed.deck.util.tileTitle
import com.rayed.deck.util.validTile
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Command tiles: a command set up on the PC, carried here as an opaque
 * id and display text alone. These tests hold that boundary — no shell
 * line, path or hotkey has a shape that survives — and the list parsing
 * beside it.
 */
class CommandTileTests {

    private val commandId = "0123456789abcdef0123456789abcdef"
    private val logoId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"

    private fun command(config: TileConfig = TileConfig(
        commandId = commandId,
        commandLabel = "Screenshot",
        commandDetail = "Win+Shift+S",
        icon = "CAMERA",
    )) = PanelTile("tile.command", TileKind.COMMAND, GridRect(0, 0, 12, 12), config)

    @Test
    fun `a command is a custom tile on any page, at a launch tile's size`() {
        assertTrue(TileKind.COMMAND in CUSTOM_TILE_KINDS)
        assertEquals(TileLimits(8, 8, 48, 24), tileLimits(TileKind.COMMAND))
        assertEquals(12 to 12, defaultTileSize(TileKind.COMMAND))
        // Validation takes no page: any kind may sit anywhere, and
        // TilePlacementTests puts this one on each page in turn.
        assertNotNull(validTile(command()))
        // Under its minimum is not a layout; there is no maximum but
        // the grid, so a whole page is one.
        assertNull(
            validTile(
                command().copy(rect = GridRect(0, 0, 7, 12)),
            ),
        )
        assertNotNull(validTile(command().copy(rect = GridRect(0, 0, 48, 24))))
    }

    @Test
    fun `the title is the renamed text, then the PC label, then Command`() {
        assertEquals("Screenshot", tileTitle(command()))
        assertEquals(
            "Snap",
            tileTitle(
                command(
                    TileConfig(
                        commandId = commandId,
                        commandLabel = "Screenshot",
                        titleOverride = "Snap",
                    ),
                ),
            ),
        )
        assertEquals("Command", tileTitle(command(TileConfig())))
        assertEquals("Command", prebuiltLabel(TileKind.COMMAND))
    }

    @Test
    fun `only an opaque id the agent could have issued is a command`() {
        assertTrue(isCommandId(commandId))
        listOf(
            null,
            "",
            "0123456789ABCDEF0123456789ABCDEF",
            "0123456789abcdef0123456789abcde",
            "0123456789abcdef0123456789abcdef0",
            "0123456789abcdefg123456789abcdef",
            "C:/Windows/System32/snipping.exe",
            "powershell -Command Get-Process",
            "Win+Shift+S",
        ).forEach { raw ->
            assertFalse("$raw", isCommandId(raw))
            assertNull(
                "$raw",
                validTile(
                    command(TileConfig(commandId = raw, commandLabel = "Screenshot")),
                ),
            )
        }
    }

    @Test
    fun `label and detail are bounded display text`() {
        fun valid(config: TileConfig) = validTile(command(config))
        // The bounds themselves are allowed, one past them is not a tile.
        assertNotNull(
            valid(
                TileConfig(
                    commandId = commandId,
                    commandLabel = "x".repeat(40),
                    commandDetail = "y".repeat(48),
                ),
            ),
        )
        assertNull(
            valid(TileConfig(commandId = commandId, commandLabel = "x".repeat(41))),
        )
        assertNull(
            valid(
                TileConfig(
                    commandId = commandId,
                    commandLabel = "Screenshot",
                    commandDetail = "y".repeat(49),
                ),
            ),
        )
        assertNull(valid(TileConfig(commandId = commandId)))
        assertNull(valid(TileConfig(commandId = commandId, commandLabel = "  ")))
        assertNull(
            valid(
                TileConfig(
                    commandId = commandId,
                    commandLabel = "Screenshot",
                    commandDetail = "  ",
                ),
            ),
        )
        // Trimmed and control-free, like every other tile's text; no
        // detail at all is ordinary.
        val cleaned = valid(
            TileConfig(commandId = commandId, commandLabel = "  Record\u0007  "),
        )
        assertEquals("Record", cleaned?.config?.commandLabel)
        assertNull(cleaned?.config?.commandDetail)
    }

    @Test
    fun `the new drawings are known icons and an unknown one is dropped`() {
        listOf("CAMERA", "RECORD", "KEYBOARD", "CLIPBOARD", "DESKTOP", "SEARCH")
            .forEach { name ->
                assertTrue(name, name in TILE_ICON_NAMES)
                val tile = validTile(
                    command(
                        TileConfig(
                            commandId = commandId,
                            commandLabel = "Screenshot",
                            icon = name,
                            logoId = logoId,
                        ),
                    ),
                )
                assertEquals(name, tile?.config?.icon)
                assertEquals(logoId, tile?.config?.logoId)
            }
        val dropped = validTile(
            command(
                TileConfig(
                    commandId = commandId,
                    commandLabel = "Screenshot",
                    icon = "BRAND_LOGO",
                    logoId = "../not-a-logo",
                ),
            ),
        )
        assertNull(dropped?.config?.icon)
        assertNull(dropped?.config?.logoId)
    }

    @Test
    fun `stray fields are dropped, both ways, as they always have been`() {
        // A command carries its own fields, renamed text included, and
        // nothing another kind owns.
        val tile = validTile(
            command(
                TileConfig(
                    actionId = Actions.CHROME,
                    label = "Web",
                    icon = "CAMERA",
                    stat = StatMetric.CPU,
                    drive = "C:",
                    note = "A note",
                    appId = logoId,
                    appLabel = "OBS",
                    commandId = commandId,
                    commandLabel = "Screenshot",
                    commandDetail = "Win+Shift+S",
                    shortcutIds = Actions.defaultHomeShortcutIds,
                    titleOverride = "Snap",
                    subtitleOverride = "Region",
                    shortcutLabels = listOf("One"),
                ),
            ),
        )
        assertEquals(
            TileConfig(
                icon = "CAMERA",
                commandId = commandId,
                commandLabel = "Screenshot",
                commandDetail = "Win+Shift+S",
                titleOverride = "Snap",
                subtitleOverride = "Region",
            ),
            tile?.config,
        )
        // And no other kind can carry command fields into a layout.
        val stray = TileConfig(
            commandId = commandId,
            commandLabel = "Screenshot",
            commandDetail = "Win+Shift+S",
        )
        listOf(
            PanelTile(
                "a",
                TileKind.ACTION,
                GridRect(0, 0, 12, 12),
                stray.copy(actionId = Actions.CHROME),
            ),
            PanelTile(
                "b",
                TileKind.PC_APP,
                GridRect(0, 0, 12, 12),
                stray.copy(appId = logoId, appLabel = "OBS"),
            ),
            PanelTile("c", TileKind.NOTE, GridRect(0, 0, 12, 12), stray.copy(note = "Hi")),
            PanelTile("d", TileKind.CLOCK, GridRect(0, 0, 14, 13), stray),
        ).forEach { other ->
            val safe = validTile(other)
            assertNotNull(other.id, safe)
            assertNull(other.id, safe?.config?.commandId)
            assertNull(other.id, safe?.config?.commandLabel)
            assertNull(other.id, safe?.config?.commandDetail)
        }
    }

    @Test
    fun `a command tile round trips through storage and the synced document`() {
        val defaults = defaultPanelLayouts()
        val tile = command(
            TileConfig(
                commandId = commandId,
                commandLabel = "Screenshot",
                commandDetail = "Win+Shift+S",
                icon = "CAMERA",
                logoId = logoId,
                titleOverride = "Snap",
                subtitleOverride = "Region",
            ),
        )
        val layouts = defaults.withPage(
            PanelPage.CONTROLS,
            PageLayout(removeTile(defaults.controls, "controls.0").tiles + tile),
        )
        val encoded = encodePanelLayouts(layouts)
        // The contract's exact keys, and nothing a command could hide in.
        listOf(
            "\"kind\":\"COMMAND\"",
            "\"commandId\":\"$commandId\"",
            "\"commandLabel\":\"Screenshot\"",
            "\"commandDetail\":\"Win+Shift+S\"",
        ).forEach { assertTrue(it, it in encoded) }
        assertEquals(layouts, decodePanelLayouts(encoded, defaults))
        // Strict, whole or not at all, as a PC editor save arrives.
        assertEquals(layouts, decodePanelLayoutsStrict(encodePanelLayoutsJson(layouts)))
        val config = PanelConfig("Rayed", layouts, PanelSettings())
        assertEquals(config, decodePanelConfig(encodePanelConfig(config)))
    }

    @Test
    fun `a layout written before commands reads exactly as it did`() {
        val defaults = defaultPanelLayouts()
        assertEquals(
            defaults,
            decodePanelLayouts(encodePanelLayouts(defaults), defaults),
        )
        // A command claiming a shape nobody here wrote costs its page
        // alone in storage, and the whole document in a synced save.
        val corrupt = encodePanelLayoutsJson(
            defaults.withPage(
                PanelPage.CONTROLS,
                PageLayout(removeTile(defaults.controls, "controls.0").tiles + command()),
            ),
        )
        corrupt.getJSONObject("pages").getJSONArray("controls")
            .getJSONObject(7).put("commandId", "powershell -Command Get-Process")
        assertNull(decodePanelLayoutsStrict(corrupt))
        val stored = decodePanelLayouts(corrupt.toString(), defaults)
        assertEquals(defaults.controls, stored.controls)
        assertEquals(defaults.home, stored.home)
    }
}

class CommandsParsingTests {

    @Test
    fun `ids labels kinds and display text only, deduplicated`() {
        val commands = JsonParsing.parseCommands(
            """{"commands":[
                {"id":"0123456789abcdef0123456789abcdef","label":"Screenshot",
                 "kind":"builtin","detail":"Win+Shift+S","icon":"CAMERA",
                 "shell":"powershell -Command Get-Process","path":"C:/x.exe"},
                {"id":"0123456789abcdef0123456789abcdef","label":"Again","kind":"builtin"},
                {"id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","label":"Mute mic",
                 "kind":"hotkey","detail":"Ctrl+Alt+M","icon":"KEYBOARD"},
                {"id":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","label":"Plain","kind":"hotkey"},
                {"id":"cccccccccccccccccccccccccccccccc","label":"Odd detail",
                 "kind":"builtin","detail":"${"y".repeat(49)}","icon":"BRAND_LOGO"}
            ]}""",
        )
        assertEquals(
            listOf("Screenshot", "Mute mic", "Plain", "Odd detail"),
            commands.map { it.label },
        )
        assertEquals(PcCommandKind.BUILTIN, commands[0].kind)
        assertEquals("Win+Shift+S", commands[0].detail)
        assertEquals("CAMERA", commands[0].icon)
        assertEquals(PcCommandKind.HOTKEY, commands[1].kind)
        assertNull(commands[2].detail)
        assertNull(commands[2].icon)
        // Display text in another shape is dropped, never shown whole.
        assertNull(commands[3].detail)
        assertNull(commands[3].icon)
    }

    @Test
    fun `junk entries cost only themselves`() {
        val commands = JsonParsing.parseCommands(
            """{"commands":[
                "not an object",
                {"id":"C:/apps/evil.exe","label":"Path","kind":"builtin"},
                {"id":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","label":"Upper","kind":"builtin"},
                {"id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","label":"","kind":"builtin"},
                {"id":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","label":"${"x".repeat(41)}",
                 "kind":"builtin"},
                {"id":"cccccccccccccccccccccccccccccccc","label":"Shell","kind":"shell"},
                {"id":"dddddddddddddddddddddddddddddddd","label":"No kind"},
                {"id":42,"label":"Number","kind":"builtin"},
                {"id":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","label":"Search",
                 "kind":"builtin","detail":7,"icon":"SEARCH"}
            ]}""",
        )
        assertEquals(listOf("Search"), commands.map { it.label })
        assertNull(commands.single().detail)
        assertEquals("SEARCH", commands.single().icon)
    }

    @Test
    fun `the list is capped at forty`() {
        val entries = (0 until 45).joinToString(",") { index ->
            val id = "%032x".format(index + 1)
            """{"id":"$id","label":"Command $index","kind":"hotkey"}"""
        }
        val commands = JsonParsing.parseCommands("""{"commands":[$entries]}""")
        assertEquals(40, commands.size)
        assertEquals("Command 39", commands.last().label)
    }

    @Test
    fun `an empty list is ordinary`() {
        assertEquals(emptyList<Any>(), JsonParsing.parseCommands("""{"commands":[]}"""))
    }

    @Test(expected = AgentException::class)
    fun `a body that is not the list is refused`() {
        JsonParsing.parseCommands("""{"commands":{}}""")
    }
}
