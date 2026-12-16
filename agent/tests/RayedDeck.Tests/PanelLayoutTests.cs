using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The layout engine mirrored from the phone. The swap cases are
/// the phone's own real ones — the shipped Home page, where a different
/// shape trade either fits with each card keeping its size or is refused —
/// so the two editors agreeing is tested, not assumed.</summary>
public class PanelLayoutTests
{
    private static PageLayout Home => PanelLayoutRules.Defaults().Home;

    private static PanelTile Tile(PageLayout layout, string id) => layout.Tile(id)!;

    [Fact]
    public void DefaultsAreTheShippedPanelAndValidOnEveryPage()
    {
        var defaults = PanelLayoutRules.Defaults();
        Assert.NotNull(PanelLayoutRules.ValidPage(defaults.System.Tiles));
        Assert.NotNull(PanelLayoutRules.ValidPage(defaults.Home.Tiles));
        Assert.NotNull(PanelLayoutRules.ValidPage(defaults.Controls.Tiles));
        Assert.Equal(new GridRect(0, 0, 14, 13), Tile(defaults.Home, "home.clock").Rect);
        Assert.Equal(8, defaults.Controls.Tiles.Count);
        Assert.Equal(DeckActions.DefaultHomeShortcutIds,
            Tile(defaults.Home, "home.shortcuts").Config.ShortcutIds);
        // A selection that is not the fixed shape resets to the shipped one.
        var odd = PanelLayoutRules.Defaults(["chrome"], ["not-an-action"]);
        Assert.Equal(DeckActions.Chrome, odd.Controls.Tiles[0].Config.ActionId);
        Assert.Equal(8, odd.Controls.Tiles.Count);
    }

    [Fact]
    public void MoveIntoEmptyCellsKeepsTheCardAndItsShape()
    {
        var layout = new PageLayout([new PanelTile("a", TileKind.Clock, new(0, 0, 14, 13))]);
        var result = PanelLayoutEngine.MoveTile(layout, "a", new GridRect(20, 5, 1, 1));
        Assert.Equal(MoveKind.Moved, result.Kind);
        Assert.Equal(new GridRect(20, 5, 14, 13), Tile(result.Layout!, "a").Rect);
        // Off the grid, and a tile nobody has, are refusals.
        Assert.Equal(MoveKind.Invalid,
            PanelLayoutEngine.MoveTile(layout, "a", new GridRect(40, 0, 14, 13)).Kind);
        Assert.Equal(MoveKind.Invalid,
            PanelLayoutEngine.MoveTile(layout, "ghost", new GridRect(0, 0, 8, 8)).Kind);
    }

    [Fact]
    public void GlancingOverlapIsASnapBackNotASwap()
    {
        var layout = new PageLayout(
        [
            new PanelTile("a", TileKind.Action, new(0, 0, 12, 12),
                new TileConfig { ActionId = "chrome" }),
            new PanelTile("b", TileKind.Action, new(12, 0, 12, 12),
                new TileConfig { ActionId = "files" }),
        ]);
        Assert.Equal(MoveKind.Invalid,
            PanelLayoutEngine.MoveTile(layout, "a", new GridRect(2, 0, 12, 12)).Kind);
    }

    [Fact]
    public void DifferentShapesTradePlacesKeepingTheirOwnSizes()
    {
        // Clock 14x13 onto CPU 11x13 on the full shipped Home page.
        var result = PanelLayoutEngine.MoveTile(Home, "home.clock", new GridRect(14, 0, 14, 13));
        Assert.Equal(MoveKind.Swapped, result.Kind);
        Assert.Equal("home.cpu", result.OtherId);
        Assert.False(result.Reflowed);
        var clock = Tile(result.Layout!, "home.clock");
        var cpu = Tile(result.Layout!, "home.cpu");
        Assert.Equal((14, 13), (clock.Rect.Width, clock.Rect.Height));
        Assert.Equal((11, 13), (cpu.Rect.Width, cpu.Rect.Height));
        Assert.True(cpu.Rect.Column < clock.Rect.Column);
        // Nobody else moved, and the page is still a page.
        Assert.Equal(Tile(Home, "home.media").Rect, Tile(result.Layout!, "home.media").Rect);
        Assert.NotNull(PanelLayoutRules.ValidPage(result.Layout!.Tiles));
    }

    [Fact]
    public void MediaAndShortcutsSwapOnTheShippedPage()
    {
        var result = PanelLayoutEngine.MoveTile(Home, "home.media", new GridRect(11, 13, 25, 11));
        Assert.Equal(MoveKind.Swapped, result.Kind);
        Assert.Equal("home.shortcuts", result.OtherId);
        Assert.Equal((25, 11), (Tile(result.Layout!, "home.media").Rect.Width,
            Tile(result.Layout!, "home.media").Rect.Height));
        Assert.NotNull(PanelLayoutRules.ValidPage(result.Layout!.Tiles));
    }

    [Fact]
    public void AFullRowBandReflowsWhenTheTwoAloneCannot()
    {
        // Clock across the full top row onto Network: the cards between
        // keep their order and sizes and shift, in the same span.
        var result = PanelLayoutEngine.MoveTile(Home, "home.clock", new GridRect(34, 0, 14, 13));
        Assert.Equal(MoveKind.Swapped, result.Kind);
        Assert.Equal("home.network", result.OtherId);
        Assert.True(result.Reflowed);
        var page = result.Layout!;
        Assert.Equal(0, Tile(page, "home.network").Rect.Column);
        Assert.Equal(34, Tile(page, "home.clock").Rect.Column);
        Assert.True(Tile(page, "home.cpu").Rect.Column < Tile(page, "home.memory").Rect.Column);
        Assert.Equal(Tile(Home, "home.media").Rect, Tile(page, "home.media").Rect);
        Assert.NotNull(PanelLayoutRules.ValidPage(page.Tiles));
    }

    [Theory]
    [InlineData("home.clock", 0, 11)] // Clock onto Media
    [InlineData("home.cpu", 25, 11)] // CPU onto Shortcuts
    public void SwapsThatCannotFitAreRefusedWhole(string id, int column, int row)
    {
        var tile = Tile(Home, id);
        var result = PanelLayoutEngine.MoveTile(
            Home, id, new GridRect(column, row, tile.Rect.Width, tile.Rect.Height));
        Assert.Equal(MoveKind.Invalid, result.Kind);
        Assert.Null(result.Layout);
    }

    [Fact]
    public void ResizeClampsAtNeighboursLimitsAndTheGrid()
    {
        // Clock growing right stops at CPU; shrinking always applies, to
        // the kind's floor and no further.
        var grown = PanelLayoutEngine.ResizeTile(Home, "home.clock", 28, 18);
        Assert.Equal(14, Tile(grown, "home.clock").Rect.Width);
        var shrunk = PanelLayoutEngine.ResizeTile(Home, "home.clock", 1, 1);
        Assert.Equal(new GridRect(0, 0, 10, 8), Tile(shrunk, "home.clock").Rect);
        var alone = new PageLayout([new PanelTile("a", TileKind.Note, new(40, 16, 8, 8),
            new TileConfig { Note = "hi" })]);
        var edge = PanelLayoutEngine.ResizeTile(alone, "a", 32, 18);
        Assert.Equal(new GridRect(40, 16, 8, 8), Tile(edge, "a").Rect);
    }

    [Fact]
    public void AddFirstFitRemoveAndConfigureFollowThePhone()
    {
        var page = PanelLayoutEngine.RemoveTile(Home, "home.cpu");
        Assert.Null(page.Tile("home.cpu"));
        var added = PanelLayoutEngine.AddTile(page, "note.1", TileKind.Note,
            new TileConfig { Note = "Water the plant" });
        Assert.NotNull(added);
        Assert.Equal(new GridRect(14, 0, 8, 8), Tile(added!, "note.1").Rect);
        // A taken id and a bad config are no tile at all; the card
        // already there is welcome again, in the tests below.
        Assert.Null(PanelLayoutEngine.AddTile(page, "home.clock", TileKind.Note,
            new TileConfig { Note = "hi" }));
        Assert.Null(PanelLayoutEngine.AddTile(page, "x", TileKind.Action,
            new TileConfig { ActionId = @"C:\Windows\cmd.exe" }));
        // A full page says so by returning nothing.
        Assert.Null(PanelLayoutEngine.FirstFit(
            PanelLayoutRules.Defaults().Controls, TileKind.Note));
        var configured = PanelLayoutEngine.ConfigureTile(added!, "note.1",
            new TileConfig { Note = "Done", TitleOverride = "Plant" });
        Assert.Equal("Plant", PanelLayoutRules.Title(Tile(configured!, "note.1")));
        Assert.Null(PanelLayoutEngine.ConfigureTile(added!, "note.1",
            new TileConfig { Note = "   " }));
    }

    [Fact]
    public void OverridesReplaceDefaultWordsAndBlankShortcutLabelsDoNot()
    {
        var clock = new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13),
            new TileConfig { TitleOverride = "Dhaka", SubtitleOverride = "Home" });
        Assert.Equal("Dhaka", PanelLayoutRules.Title(clock));
        Assert.Equal("Home", PanelLayoutRules.Subtitle(clock));
        Assert.Equal("Clock", PanelLayoutRules.DefaultTitle(clock));

        var shortcuts = Tile(Home, "home.shortcuts") with
        {
            Config = Tile(Home, "home.shortcuts").Config with
            {
                ShortcutLabels = ["Web", "", "  ", "Bye"],
            },
        };
        Assert.Equal("Web", PanelLayoutRules.ShortcutLabel(shortcuts, 0));
        Assert.Equal("VS Code", PanelLayoutRules.ShortcutLabel(shortcuts, 1));
        Assert.Equal("Bye", PanelLayoutRules.ShortcutLabel(shortcuts, 3));
    }

    [Fact]
    public void ValidationRefusesWhatNeitherEditorCanMake()
    {
        static PanelTile? Valid(PanelTile tile) => PanelLayoutRules.ValidTile(tile);
        // A card outside its limits, a kind nobody has, a media key as
        // a tile, a path as an action, a field of another kind.
        Assert.Null(Valid(new("c", (TileKind)99, new(0, 0, 14, 13))));
        Assert.Null(Valid(new("c", TileKind.Clock, new(0, 0, 9, 13))));
        Assert.Null(Valid(new("a", TileKind.Action, new(0, 0, 12, 12),
            new TileConfig { ActionId = "media-next" })));
        Assert.Null(Valid(new("a", TileKind.Action, new(0, 0, 12, 12),
            new TileConfig { ActionId = "https://example.com/run" })));
        Assert.Null(Valid(new("c", TileKind.Clock, new(0, 0, 14, 13),
            new TileConfig { Note = "smuggled" })));
        // A graph ping cannot wear, a drive stat with no drive, a logo id
        // that is a traversal, text past its bound or carrying controls.
        Assert.Null(Valid(new("s", TileKind.Stat, new(0, 0, 11, 11),
            new TileConfig { Stat = StatMetric.Ping, Style = StatStyle.Graph })));
        Assert.Null(Valid(new("s", TileKind.Stat, new(0, 0, 11, 11),
            new TileConfig { Stat = StatMetric.Drive })));
        Assert.Null(Valid(new("a", TileKind.Action, new(0, 0, 12, 12),
            new TileConfig { ActionId = "chrome", LogoId = "../secret.png" })));
        Assert.Null(Valid(new("c", TileKind.Clock, new(0, 0, 14, 13),
            new TileConfig { TitleOverride = new string('x', 33) })));
        Assert.Null(Valid(new("c", TileKind.Clock, new(0, 0, 14, 13),
            new TileConfig { SubtitleOverride = "bad\u0001text" })));
        // A note may keep its lines; a missing stat style is the number.
        var note = Valid(new("n", TileKind.Note, new(0, 0, 12, 11),
            new TileConfig { Note = "one\ntwo" }));
        Assert.Equal("one\ntwo", note!.Config.Note);
        var stat = Valid(new("s", TileKind.Stat, new(0, 0, 11, 11),
            new TileConfig { Stat = StatMetric.Ping }));
        Assert.Equal(StatStyle.Number, stat!.Config.Style);
    }

    [Fact]
    public void APagesTilesMustHaveTheirOwnIdsAndSitApart()
    {
        var clock = new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13));
        // The same instance twice, two tiles overlapping, a duplicate
        // wearing another kind's config, and a document past the safety
        // bound are still not pages.
        Assert.Null(PanelLayoutRules.ValidPage(
            [clock, clock with { Rect = new GridRect(14, 0, 14, 13) }]));
        Assert.Null(PanelLayoutRules.ValidPage(
            [clock, new PanelTile("c2", TileKind.Clock, new(10, 0, 14, 13))]));
        Assert.Null(PanelLayoutRules.ValidPage(
            [clock, new PanelTile("n", TileKind.Note, new(10, 0, 12, 11),
                new TileConfig { Note = "hi" })]));
        Assert.Null(PanelLayoutRules.ValidPage(
            [clock, new PanelTile("c2", TileKind.Clock, new(14, 0, 14, 13),
                new TileConfig { Note = "smuggled" })]));
        Assert.Null(PanelLayoutRules.ValidPage(
            Enumerable.Range(0, 33).Select(i => new PanelTile(
                $"n{i}", TileKind.Note, new(0, 0, 8, 8),
                new TileConfig { Note = "hi" })).ToList()));
        // Two Clocks with their own ids are a page, duplicate titles and
        // all: the id tells them apart, never the kind or the words.
        var pair = PanelLayoutRules.ValidPage(
            [clock, new PanelTile("c2", TileKind.Clock, new(14, 0, 14, 13))]);
        Assert.Equal(2, pair!.Tiles.Count);
        Assert.All(pair.Tiles, tile => Assert.Equal("Clock", PanelLayoutRules.Title(tile)));
    }

    /// <summary>One valid config a kind can wear, for the systematic
    /// tests: the fixed and opaque ids the editors really write, never a
    /// shape validation would have to forgive.</summary>
    internal static TileConfig SampleConfig(TileKind kind) => kind switch
    {
        TileKind.Shortcuts => new() { ShortcutIds = [.. DeckActions.DefaultHomeShortcutIds] },
        TileKind.Action => new() { ActionId = DeckActions.Chrome },
        TileKind.Stat => new() { Stat = StatMetric.Cpu, Style = StatStyle.Number },
        TileKind.Note => new() { Note = "- one\ntwo" },
        TileKind.PcApp => new() { AppId = PanelConfigTests.AppId, AppLabel = "OBS Studio" },
        TileKind.Command => new()
        {
            CommandId = CommandRules.Builtins[0].Id,
            CommandLabel = CommandRules.Builtins[0].Label,
            CommandDetail = CommandRules.Builtins[0].Detail,
            Icon = CommandRules.Builtins[0].Icon,
        },
        TileKind.TaskbarApp => new()
        {
            TaskbarId = "0123456789abcdef0123456789abcdef",
            TaskbarLabel = "Chrome",
        },
        TileKind.WindowsControl => new()
        {
            ControlId = WindowsControls.NightLight,
            Icon = "MOON",
        },
        _ => new(),
    };

    internal static PanelTile Sample(TileKind kind, string id, int column = 0, int row = 0)
    {
        var limits = PanelLayoutRules.Limits(kind);
        return new PanelTile(id, kind,
            new GridRect(column, row, limits.MinWidth, limits.MinHeight), SampleConfig(kind));
    }

    [Fact]
    public void TheBuiltInCatalogueIsAllSixteenCardsInOrderOnNoPageInParticular()
    {
        Assert.Equal(
            [
                TileKind.Clock, TileKind.Cpu, TileKind.Memory, TileKind.Network,
                TileKind.Media, TileKind.Shortcuts, TileKind.Volume, TileKind.CpuHistory,
                TileKind.SystemMemory, TileKind.Storage, TileKind.SystemNetwork,
                TileKind.Processes, TileKind.Gpu, TileKind.AppVolume,
                TileKind.Brightness, TileKind.BrightnessMixer,
            ],
            PanelLayoutRules.BuiltInKinds);
        // Built-in and custom together are every kind there is, once each.
        Assert.Equal(Enum.GetValues<TileKind>().OrderBy(kind => kind),
            PanelLayoutRules.BuiltInKinds.Concat(PanelLayoutRules.CustomKinds)
                .OrderBy(kind => kind));
        // The catalogue tells the shared-title pairs apart; a placed tile
        // keeps the title it always had.
        Assert.Equal(
            [
                "Clock", "CPU · number + graph", "Memory · number + bar",
                "Network · graph", "Now playing", "Shortcuts · 4 buttons",
                "Master volume", "CPU history · wide graph",
                "Memory detailed · bar + totals", "Storage · drive bars",
                "Network large · number + graph", "Top processes",
                "GPU · graph + VRAM bar", "App volume · mixer",
                "Display brightness · slider",
                "Brightness mixer · all displays",
            ],
            PanelLayoutRules.BuiltInKinds.Select(PanelLayoutRules.CatalogueLabel));
        Assert.Equal("Memory", PanelLayoutRules.PrebuiltLabel(TileKind.SystemMemory));
        Assert.Equal("Network", PanelLayoutRules.PrebuiltLabel(TileKind.SystemNetwork));
        Assert.Equal("Memory",
            PanelLayoutRules.Title(Sample(TileKind.SystemMemory, "m")));
        Assert.Equal("Network",
            PanelLayoutRules.Title(Sample(TileKind.SystemNetwork, "n")));
        // The inspector's kind line reads CatalogueLabel too, so the
        // detailed and large cards are told apart there; a custom kind
        // is labelled exactly as it was, and its tile title still comes
        // from its own words.
        Assert.Equal("Memory detailed · bar + totals",
            PanelLayoutRules.CatalogueLabel(TileKind.SystemMemory));
        Assert.Equal("Network large · number + graph",
            PanelLayoutRules.CatalogueLabel(TileKind.SystemNetwork));
        Assert.Equal(
            ["Action", "Stat", "Note", "PC app", "Command", "Taskbar app",
             "Windows control"],
            PanelLayoutRules.CustomKinds.Select(PanelLayoutRules.CatalogueLabel));
        Assert.Equal(
            PanelLayoutRules.CustomKinds.Select(PanelLayoutRules.PrebuiltLabel),
            PanelLayoutRules.CustomKinds.Select(PanelLayoutRules.CatalogueLabel));
    }

    [Fact]
    public void EveryKindTwiceIsValidOnEveryPage()
    {
        // The whole contract in one sweep: every kind, all three pages,
        // two instances of the kind side by side with their own ids and
        // their own words, validated as the document the wire carries.
        foreach (var page in Enum.GetValues<PanelPage>())
        {
            foreach (var kind in Enum.GetValues<TileKind>())
            {
                var first = Sample(kind, "one") with
                {
                    Config = SampleConfig(kind) with { TitleOverride = "First" },
                };
                var second = Sample(kind, "two", PanelLayoutRules.Limits(kind).MinWidth) with
                {
                    Config = SampleConfig(kind) with { TitleOverride = "Second" },
                };
                var document = new PanelConfigDocument("Rayed",
                    PanelLayoutRules.Defaults().WithPage(page, new PageLayout([first, second])),
                    new PanelSettings());
                Assert.True(PanelConfigRules.TryValidate(document, out var safe, out var error),
                    $"{kind} twice on {page}: {error}");
                Assert.Equal(["First", "Second"],
                    safe!.Layout.Page(page).Tiles.Select(PanelLayoutRules.Title));
            }
        }
    }

    [Fact]
    public void AddingTheSameKindAgainAlwaysPlacesANewInstance()
    {
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            var once = PanelLayoutEngine.AddTile(
                new PageLayout([]), "one", kind, SampleConfig(kind));
            var twice = PanelLayoutEngine.AddTile(once!, "two", kind,
                SampleConfig(kind) with { TitleOverride = "Again" });
            Assert.NotNull(twice);
            Assert.Equal(2, twice!.Tiles.Count(tile => tile.Kind == kind));
            Assert.Null(Tile(twice, "one").Config.TitleOverride);
            Assert.Equal("Again", Tile(twice, "two").Config.TitleOverride);
            Assert.NotNull(PanelLayoutRules.ValidPage(twice.Tiles));
        }

        // And again, until the grid and nothing else says no: four Clocks
        // fit an empty page at the sizes the editor asks for, and a page
        // that already carries one takes another in its free cells.
        var page = new PageLayout([]);
        for (var i = 0; i < 4; i++)
        {
            page = PanelLayoutEngine.AddTile(page, $"clock.{i}", TileKind.Clock)!;
        }

        Assert.Equal(4, page.Tiles.Count);
        var home = PanelLayoutEngine.RemoveTile(Home, "home.cpu");
        Assert.NotNull(PanelLayoutEngine.AddTile(home, "clock.again", TileKind.Clock));
        // A full page still refuses whole, whatever the kind.
        Assert.Null(PanelLayoutEngine.AddTile(
            PanelLayoutRules.Defaults().Controls, "x", TileKind.Clock));
    }

    [Fact]
    public void DuplicateShortcutsCardsKeepTheirOwnActionsAndLabels()
    {
        var page = PanelLayoutEngine.AddTile(new PageLayout([]), "one", TileKind.Shortcuts,
            SampleConfig(TileKind.Shortcuts));
        page = PanelLayoutEngine.AddTile(page!, "two", TileKind.Shortcuts,
            SampleConfig(TileKind.Shortcuts));
        // Both start from the settings shortcuts, as the editor offers
        // them; editing the selected instance leaves its twin untouched.
        var edited = PanelLayoutEngine.ConfigureTile(page!, "two", new TileConfig
        {
            ShortcutIds = ["brave", "notepad", "calculator", "sleep-pc"],
            ShortcutLabels = ["Web", "", "Maths"],
        });
        Assert.Equal(DeckActions.DefaultHomeShortcutIds, Tile(edited!, "one").Config.ShortcutIds);
        Assert.Empty(Tile(edited!, "one").Config.ShortcutLabels);
        Assert.Equal("brave", Tile(edited!, "two").Config.ShortcutIds[0]);
        Assert.Equal("Maths", PanelLayoutRules.ShortcutLabel(Tile(edited!, "two"), 2));
        // Moving, resizing and removing name an instance, not a kind.
        var moved = PanelLayoutEngine.RemoveTile(edited!, "one");
        Assert.Equal("two", Assert.Single(moved.Tiles).Id);
    }

    [Fact]
    public void EighteenMinimumTilesAreTheMostAPageCanPhysicallyHold()
    {
        // Every kind is at least 8 by 8, so 18 tiles of 64 cells are the
        // grid's whole 1152: the 32 in the rules is a document safety
        // bound no placement can reach.
        Assert.All(Enum.GetValues<TileKind>(), kind =>
        {
            var limits = PanelLayoutRules.Limits(kind);
            Assert.True(limits.MinWidth >= 8 && limits.MinHeight >= 8);
        });
        Assert.Equal(18, PanelLayoutRules.Columns * PanelLayoutRules.Rows / 64);
        Assert.True(PanelLayoutRules.MaxTilesPerPage > 18);
        var full = Enumerable.Range(0, 18).Select(i => new PanelTile(
            $"n{i}", TileKind.Note, new GridRect(i % 6 * 8, i / 6 * 8, 8, 8),
            new TileConfig { Note = "hi" })).ToList();
        Assert.NotNull(PanelLayoutRules.ValidPage(full));
        Assert.Null(PanelLayoutEngine.AddTile(new PageLayout(full), "n18", TileKind.Note,
            new TileConfig { Note = "one too many" }));
    }

    [Fact]
    public void TheDefaultsAndAResetAreTheShippedPagesExactly()
    {
        // Every id, kind and rectangle, so letting cards roam cannot have
        // quietly moved the panel anyone already has or resets to.
        static List<(string, TileKind, GridRect)> Shape(PageLayout page) =>
            page.Tiles.Select(tile => (tile.Id, tile.Kind, tile.Rect)).ToList();
        var defaults = PanelLayoutRules.Defaults();
        Assert.Equal(
            [
                ("system.cpu-history", TileKind.CpuHistory, new GridRect(0, 0, 32, 13)),
                ("system.memory", TileKind.SystemMemory, new GridRect(32, 0, 16, 13)),
                ("system.storage", TileKind.Storage, new GridRect(0, 13, 18, 11)),
                ("system.network", TileKind.SystemNetwork, new GridRect(18, 13, 14, 11)),
                ("system.processes", TileKind.Processes, new GridRect(32, 13, 16, 11)),
            ],
            Shape(defaults.System));
        Assert.Equal(
            [
                ("home.clock", TileKind.Clock, new GridRect(0, 0, 14, 13)),
                ("home.cpu", TileKind.Cpu, new GridRect(14, 0, 11, 13)),
                ("home.memory", TileKind.Memory, new GridRect(25, 0, 11, 13)),
                ("home.network", TileKind.Network, new GridRect(36, 0, 12, 13)),
                ("home.media", TileKind.Media, new GridRect(0, 13, 25, 11)),
                ("home.shortcuts", TileKind.Shortcuts, new GridRect(25, 13, 11, 11)),
                ("home.volume", TileKind.Volume, new GridRect(36, 13, 12, 11)),
            ],
            Shape(defaults.Home));
        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => ($"controls.{i}", TileKind.Action,
                new GridRect(i % 4 * 12, i / 4 * 12, 12, 12))).ToList(),
            Shape(defaults.Controls));
        Assert.Equal(DeckActions.DefaultControlIds,
            defaults.Controls.Tiles.Select(tile => tile.Config.ActionId!));

        // A reset keeps the selections the settings record, in their
        // places, and touches only the page asked for.
        var controls = new[]
        {
            "brave", "files", "notepad", "calculator",
            "settings", "task-manager", "sleep-pc", "display-off",
        };
        var shortcuts = new[] { "brave", "notepad", "calculator", "sleep-pc" };
        var reset = PanelLayoutRules.Defaults(controls, shortcuts);
        Assert.Equal(controls, reset.Controls.Tiles.Select(tile => tile.Config.ActionId!));
        Assert.Equal(shortcuts, Tile(reset.Home, "home.shortcuts").Config.ShortcutIds);
        var roaming = defaults.WithPage(PanelPage.Controls,
            new PageLayout([Sample(TileKind.Clock, "clock")]));
        Assert.Equal(Shape(defaults.Home),
            Shape(roaming.WithPage(PanelPage.Controls, reset.Controls).Home));
    }

    [Fact]
    public void TheGpuAndAppVolumeCardsAreTheSharedContract()
    {
        // The exact limits, first sizes and words the phone carries, so
        // a card added on either side is the same card.
        Assert.Equal(new TileLimits(10, 8, 48, 24), PanelLayoutRules.Limits(TileKind.Gpu));
        Assert.Equal(new TileLimits(14, 10, 48, 24),
            PanelLayoutRules.Limits(TileKind.AppVolume));
        Assert.Equal((16, 11), PanelLayoutRules.DefaultSize(TileKind.Gpu));
        Assert.Equal((20, 13), PanelLayoutRules.DefaultSize(TileKind.AppVolume));
        var gpu = new PanelTile("g", TileKind.Gpu, new(0, 0, 16, 11));
        var mixer = new PanelTile("m", TileKind.AppVolume, new(16, 0, 20, 13));
        Assert.Equal("GPU", PanelLayoutRules.Title(gpu));
        Assert.Equal("Graphics", PanelLayoutRules.Subtitle(gpu));
        Assert.Equal("App volume", PanelLayoutRules.Title(mixer));
        Assert.Equal("Per-app mixer", PanelLayoutRules.Subtitle(mixer));

        // Built-in cards like the rest: no config of their own, the two
        // overrides every kind may wear, and nothing smuggled in beside.
        Assert.NotNull(PanelLayoutRules.ValidTile(gpu with
        {
            Config = new TileConfig { TitleOverride = "RTX", SubtitleOverride = "Game" },
        }));
        Assert.NotNull(PanelLayoutRules.ValidTile(mixer));
        Assert.Null(PanelLayoutRules.ValidTile(gpu with
        {
            Config = new TileConfig { Note = "smuggled" },
        }));
        Assert.Null(PanelLayoutRules.ValidTile(mixer with
        {
            Config = new TileConfig { AppId = PanelConfigTests.AppId, AppLabel = "OBS" },
        }));
        Assert.Null(PanelLayoutRules.ValidTile(
            new PanelTile("g", TileKind.Gpu, new(0, 0, 9, 11))));
        Assert.Null(PanelLayoutRules.ValidTile(
            new PanelTile("m", TileKind.AppVolume, new(0, 0, 20, 9))));

        // GPU utilization has a real whole and a real minute of history,
        // so its stat wears every style CPU does.
        Assert.Equal("GPU", PanelLayoutRules.StatLabel(StatMetric.Gpu));
        Assert.Equal(
            [StatStyle.Number, StatStyle.Meter, StatStyle.Graph],
            PanelLayoutRules.StatStyles(StatMetric.Gpu));
        foreach (var style in PanelLayoutRules.StatStyles(StatMetric.Gpu))
        {
            Assert.NotNull(PanelLayoutRules.ValidTile(new PanelTile(
                "s", TileKind.Stat, new(0, 0, 11, 11),
                new TileConfig { Stat = StatMetric.Gpu, Style = style })));
        }

        Assert.Null(PanelLayoutRules.ValidTile(new PanelTile(
            "s", TileKind.Stat, new(0, 0, 11, 11),
            new TileConfig { Stat = StatMetric.Gpu, Drive = "C:" })));
    }
}
