using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>Command tiles at every boundary: the fixed catalogue, the
/// hotkey rules, the store, and the synced tile that may name an opaque
/// id and nothing else.</summary>
public class CommandTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), "ol-deck-commands-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "commands.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void BuiltinsAreTheFixedWindowsShortcuts()
    {
        Assert.Equal(
            [
                ("Region screenshot", "Win+Shift+S"),
                ("Full screenshot", "Win+Print Screen"),
                ("Game Bar", "Win+G"),
                ("Start/stop recording", "Win+Alt+R"),
                ("Recording microphone", "Win+Alt+M"),
                ("Game Bar screenshot", "Win+Alt+Print Screen"),
                ("Task View", "Win+Tab"),
                ("Show desktop", "Win+D"),
                ("Emoji panel", "Win+."),
                ("Clipboard history", "Win+V"),
                ("Windows search", "Win+S"),
                ("Windows settings", "Win+I"),
            ],
            CommandRules.Builtins.Select(c => (c.Label, c.Detail)));
        Assert.All(CommandRules.Builtins, command =>
        {
            Assert.True(CustomAppRules.IsValidId(command.Id));
            Assert.Equal("builtin", command.Kind);
            Assert.True(command.Label.Length <= PanelLayoutRules.MaxCommandLabelLength);
            Assert.True(command.Detail.Length <= PanelLayoutRules.MaxCommandDetailLength);
            Assert.Contains(command.Icon, PanelLayoutRules.IconNames);
            Assert.Null(CommandRules.Problem(command.Modifiers, command.KeyId));
        });
        Assert.Equal(CommandRules.Builtins.Count,
            CommandRules.Builtins.Select(c => c.Id).Distinct().Count());
    }

    [Fact]
    public void BuiltinIdsAreDeterministicAndNamespaced()
    {
        Assert.Equal(CommandRules.BuiltinId("region-screenshot"),
            CommandRules.Builtins[0].Id);
        Assert.Equal(32, CommandRules.BuiltinId("region-screenshot").Length);
        Assert.NotEqual(CommandRules.BuiltinId("region-screenshot"),
            CommandRules.BuiltinId("full-screenshot"));
    }

    [Theory]
    [InlineData(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, "DELETE")]
    [InlineData(HotkeyModifiers.Win, "L")]
    [InlineData(HotkeyModifiers.None, "A")]
    [InlineData(HotkeyModifiers.None, "SPACE")]
    [InlineData(HotkeyModifiers.None, "ENTER")]
    [InlineData(HotkeyModifiers.Ctrl, "NOPE")]
    [InlineData(HotkeyModifiers.Ctrl, null)]
    [InlineData((HotkeyModifiers)16, "A")]
    public void ImpossibleAndTypingChordsAreRefused(HotkeyModifiers modifiers, string? key) =>
        Assert.NotNull(CommandRules.Problem(modifiers, key));

    [Theory]
    [InlineData(HotkeyModifiers.None, "F9")]
    [InlineData(HotkeyModifiers.None, "PRINT_SCREEN")]
    [InlineData(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "P")]
    [InlineData(HotkeyModifiers.Alt, "F4")]
    [InlineData(HotkeyModifiers.Win, "E")]
    public void OrdinaryChordsAreAllowed(HotkeyModifiers modifiers, string key) =>
        Assert.Null(CommandRules.Problem(modifiers, key));

    [Fact]
    public void DangerousAndSystemChordsWarnWithoutRefusing()
    {
        Assert.Contains("closes", CommandRules.Warning(HotkeyModifiers.Alt, "F4"));
        Assert.Contains("Recycle Bin",
            CommandRules.Warning(HotkeyModifiers.Shift, "DELETE"));
        Assert.Contains("built-in",
            CommandRules.Warning(HotkeyModifiers.Win | HotkeyModifiers.Shift, "S"));
        Assert.Null(CommandRules.Warning(
            HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "P"));
    }

    [Fact]
    public void TheKeyListIsBoundedAndUnique()
    {
        Assert.Equal(CommandRules.Keys.Count,
            CommandRules.Keys.Select(k => k.Id).Distinct().Count());
        Assert.All(CommandRules.Keys, key => Assert.InRange(key.VirtualKey, 1, 0xFF));
        // No Windows key itself, no media key, no lock key to name.
        Assert.DoesNotContain(CommandRules.Keys,
            k => k.VirtualKey is 0x5B or 0x5C or 0xB3 or 0x14);
    }

    [Fact]
    public void AChordPressesModifiersFirstAndReleasesInReverse()
    {
        var (press, release) = CommandRules.Sequence(
            HotkeyModifiers.Win | HotkeyModifiers.Shift, "S");
        Assert.Equal([0x5B, 0x10, 'S'], press.Select(e => e.VirtualKey));
        Assert.All(press, e => Assert.False(e.KeyUp));
        Assert.True(press[0].Extended); // the left Windows key
        Assert.Equal(['S', 0x10, 0x5B], release.Select(e => e.VirtualKey));
        Assert.All(release, e => Assert.True(e.KeyUp));
    }

    [Fact]
    public void NavigationKeysAreExtended()
    {
        foreach (var id in new[]
                 { "LEFT", "UP", "RIGHT", "DOWN", "DELETE", "HOME", "PRINT_SCREEN" })
        {
            Assert.True(CommandRules.Key(id)!.Extended, id);
        }
    }

    [Fact]
    public void CustomHotkeysRoundTripThroughTheStore()
    {
        var store = new CommandStore(FilePath);
        Assert.Null(store.TryAdd("  OBS scene  ",
            HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "1", "RECORD", out var added));
        Assert.NotNull(added);
        Assert.Equal("OBS scene", added.Label);
        Assert.True(CustomAppRules.IsValidId(added.Id));

        var reloaded = new CommandStore(FilePath);
        var command = Assert.Single(reloaded.Custom);
        Assert.Equal(added, command);
        var state = reloaded.States()[^1];
        Assert.Equal(("hotkey", "Ctrl+Shift+1", "RECORD"),
            (state.Kind, state.Detail, state.Icon));
        Assert.Equal(CommandRules.Builtins.Count + 1, reloaded.States().Count);
    }

    [Fact]
    public void TheStoreRefusesBadChordsLabelsAndTheTwentyFifth()
    {
        var store = new CommandStore(FilePath);
        Assert.NotNull(store.TryAdd("Lock", HotkeyModifiers.Win, "L", null, out _));
        Assert.NotNull(store.TryAdd("  ", HotkeyModifiers.Ctrl, "A", null, out _));
        Assert.Empty(store.Custom);
        for (var i = 0; i < CommandRules.MaxCustomCommands; i++)
        {
            Assert.Null(store.TryAdd($"Hotkey {i}", HotkeyModifiers.Ctrl, "A", "NOPE", out var c));
            Assert.Equal("KEYBOARD", c!.Icon); // an unknown icon is not stored
        }

        Assert.NotNull(store.TryAdd("One more", HotkeyModifiers.Ctrl, "B", null, out _));
        Assert.Equal(24, store.Custom.Count);
    }

    [Fact]
    public void UpdateKeepsTheIdAndRemoveEndsIt()
    {
        var store = new CommandStore(FilePath);
        store.TryAdd("Scene", HotkeyModifiers.Ctrl, "1", null, out var added);
        Assert.Null(store.TryUpdate(added!.Id, "Scene two",
            HotkeyModifiers.Alt, "F9", "CAMERA"));
        var found = store.Lookup(added.Id);
        Assert.Equal(CommandLookupStatus.Found, found.Status);
        Assert.Equal("Alt+F9", found.Command!.Detail);

        Assert.True(store.Remove(added.Id));
        Assert.Equal(CommandLookupStatus.Unknown, store.Lookup(added.Id).Status);
        Assert.False(store.Remove(added.Id));
        // A built-in cannot be edited or removed through the store.
        Assert.NotNull(store.TryUpdate(CommandRules.Builtins[0].Id, "X",
            HotkeyModifiers.Ctrl, "A", null));
        Assert.False(store.Remove(CommandRules.Builtins[0].Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    [InlineData("Win+Shift+S")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    public void AnythingButAnIssuedIdIsMalformed(string? id) =>
        Assert.Equal(CommandLookupStatus.MalformedId,
            new CommandStore(FilePath).Lookup(id).Status);

    [Fact]
    public void ACorruptStoreIsPreservedNotWiped()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, "{not json");
        var store = new CommandStore(FilePath);
        Assert.Empty(store.Custom);
        Assert.NotNull(store.LoadWarning);
        Assert.Equal("{not json", File.ReadAllText(FilePath + ".corrupt"));
        Assert.Null(store.TryAdd("Fresh", HotkeyModifiers.Ctrl, "A", null, out _));
    }

    [Fact]
    public void HandEditedEntriesThatBreakTheRulesAreLeftOut()
    {
        Directory.CreateDirectory(_directory);
        var good = CustomAppRules.NewId();
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new[]
        {
            new { Id = good, Label = "Good", Modifiers = new[] { "Ctrl" }, Key = "A", Icon = "KEYBOARD" },
            new { Id = good, Label = "Dupe", Modifiers = new[] { "Ctrl" }, Key = "B", Icon = "KEYBOARD" },
            new
            {
                Id = CommandRules.Builtins[0].Id, Label = "Borrowed",
                Modifiers = new[] { "Ctrl" }, Key = "C", Icon = "KEYBOARD",
            },
            new
            {
                Id = CustomAppRules.NewId(), Label = "Shell",
                Modifiers = new[] { "Ctrl", "Alt" }, Key = "DELETE", Icon = "KEYBOARD",
            },
            new
            {
                Id = CustomAppRules.NewId(), Label = "Odd",
                Modifiers = new[] { "Super" }, Key = "A", Icon = "KEYBOARD",
            },
        }));
        var store = new CommandStore(FilePath);
        Assert.Equal("Good", Assert.Single(store.Custom).Label);
        Assert.NotNull(store.LoadWarning);
    }

    private static PanelTile CommandTile(TileConfig? config = null) => new(
        "controls.command", TileKind.Command, new GridRect(0, 0, 12, 12),
        config ?? new TileConfig
        {
            CommandId = CommandRules.Builtins[0].Id,
            CommandLabel = "Region screenshot",
            CommandDetail = "Win+Shift+S",
            Icon = "CAMERA",
        });

    [Fact]
    public void ACommandTileIsCustomOnEveryPageAtTheContractSize()
    {
        Assert.Equal(new TileLimits(8, 8, 24, 16), PanelLayoutRules.Limits(TileKind.Command));
        Assert.Equal((12, 12), PanelLayoutRules.DefaultSize(TileKind.Command));
        foreach (var page in Enum.GetValues<PanelPage>())
        {
            var document = PanelConfigTests.Rich() with
            {
                Layout = PanelConfigTests.Rich().Layout.WithPage(
                    page, new PageLayout([CommandTile()])),
            };
            Assert.True(PanelConfigRules.TryValidate(document, out _, out _));
        }

        var tile = CommandTile();
        Assert.Equal("Region screenshot", PanelLayoutRules.Title(tile));
        Assert.Equal("Win+Shift+S", PanelLayoutRules.Subtitle(tile));
    }

    [Fact]
    public void ACommandTileCarriesNothingElse()
    {
        var good = CommandTile().Config;
        foreach (var bad in new[]
                 {
                     good with { ActionId = "chrome" },
                     good with { Label = "X" },
                     good with { Note = "X" },
                     good with { AppId = PanelConfigTests.AppId, AppLabel = "OBS" },
                     good with { Stat = StatMetric.Cpu },
                     good with { ShortcutIds = ["chrome"] },
                     good with { CommandId = "Win+Shift+S" },
                     good with { CommandId = null },
                     good with { CommandLabel = "  " },
                     good with { CommandLabel = new string('x', 41) },
                     good with { CommandDetail = new string('x', 49) },
                     good with { Icon = "SHELL" },
                     good with { LogoId = "../x" },
                 })
        {
            Assert.Null(PanelLayoutRules.ValidTile(CommandTile(bad)));
        }

        // And no other kind may carry command fields.
        Assert.Null(PanelLayoutRules.ValidTile(new PanelTile(
            "a", TileKind.Action, new GridRect(0, 0, 12, 12),
            new TileConfig { ActionId = "chrome", CommandId = good.CommandId })));
        Assert.Null(PanelLayoutRules.ValidTile(new PanelTile(
            "c", TileKind.Clock, new GridRect(0, 0, 14, 13),
            new TileConfig { CommandLabel = "Shot" })));
    }

    [Fact]
    public void CommandTilesRoundTripTheStrictCodecAndOldDocumentsStillParse()
    {
        var document = PanelConfigTests.Rich();
        var withCommand = document with
        {
            Layout = document.Layout.WithPage(PanelPage.Controls, new PageLayout(
            [
                CommandTile() with
                {
                    Config = CommandTile().Config with
                    {
                        LogoId = PanelConfigTests.LogoId,
                        TitleOverride = "Snip",
                    },
                },
            ])),
        };
        var json = PanelConfigCodec.ToJson(withCommand).ToJsonString();
        Assert.Contains("\"kind\":\"COMMAND\"", json);
        Assert.Contains("\"commandId\":", json);
        Assert.Contains("\"commandLabel\":\"Region screenshot\"", json);
        // System.Text.Json escapes the plus signs on the wire; the
        // parsed value below is the contract.
        Assert.Contains("\"commandDetail\":\"Win", json);
        using var parsed = JsonDocument.Parse(json);
        Assert.True(PanelConfigCodec.TryParse(parsed.RootElement, out var back, out _));
        Assert.Equal(json, PanelConfigCodec.ToJson(back!).ToJsonString());
        Assert.Equal("Win+Shift+S",
            back!.Layout.Controls.Tiles[0].Config.CommandDetail);

        // A v0.5 document has none of the new fields and still parses.
        var old = PanelConfigCodec.ToJson(document).ToJsonString();
        Assert.DoesNotContain("command", old);
        using var oldParsed = JsonDocument.Parse(old);
        Assert.True(PanelConfigCodec.TryParse(oldParsed.RootElement, out _, out _));

        // An unknown field beside a command is still refused whole.
        var smuggled = json.Replace("\"commandDetail\"", "\"shell\":\"calc\",\"commandDetail\"");
        using var bad = JsonDocument.Parse(smuggled);
        Assert.False(PanelConfigCodec.TryParse(bad.RootElement, out _, out _));
    }

    [Fact]
    public void TheNewIconsAreKnownOnBothKindsThatWearIcons()
    {
        foreach (var icon in new[]
                 { "CAMERA", "RECORD", "KEYBOARD", "CLIPBOARD", "DESKTOP", "SEARCH" })
        {
            Assert.Contains(icon, PanelLayoutRules.IconNames);
            Assert.NotNull(PanelLayoutRules.ValidTile(
                CommandTile(CommandTile().Config with { Icon = icon })));
        }
    }
}
