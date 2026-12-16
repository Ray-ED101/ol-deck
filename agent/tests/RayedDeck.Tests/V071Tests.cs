using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The v0.7.1 shared contract on the agent side: no size cap,
/// per-tile themes and icon theming, element offsets, phone dimensions,
/// the audited catalogue, tile icons, temperatures
/// and bounded quitting.</summary>
public class V071Tests
{
    private const string Logo = "0123456789abcdef0123456789abcdef";

    private static bool Parse(JsonNode node, out PanelConfigDocument? document)
    {
        using var json = JsonDocument.Parse(node.ToJsonString());
        return PanelConfigCodec.TryParse(json.RootElement, out document, out _);
    }

    private static PanelConfigDocument Document(PanelTile tile) => new(
        "Rayed",
        PanelLayoutRules.Defaults().WithPage(PanelPage.Home, new PageLayout([tile])),
        new PanelSettings());

    [Fact]
    public void NoKindHasAMaximumOnlyItsMinimumAndTheGrid()
    {
        var minimums = new Dictionary<TileKind, (int, int)>
        {
            [TileKind.Clock] = (10, 8),
            [TileKind.Cpu] = (8, 8),
            [TileKind.Memory] = (8, 8),
            [TileKind.Network] = (9, 8),
            [TileKind.Media] = (19, 10),
            [TileKind.Shortcuts] = (10, 10),
            [TileKind.Volume] = (10, 9),
            [TileKind.CpuHistory] = (16, 8),
            [TileKind.SystemMemory] = (10, 8),
            [TileKind.Storage] = (13, 9),
            [TileKind.SystemNetwork] = (10, 8),
            [TileKind.Processes] = (13, 9),
            [TileKind.Gpu] = (10, 8),
            [TileKind.AppVolume] = (14, 10),
            [TileKind.Action] = (8, 8),
            [TileKind.Stat] = (8, 8),
            [TileKind.Note] = (8, 8),
            [TileKind.PcApp] = (8, 8),
            [TileKind.Command] = (8, 8),
            [TileKind.Brightness] = (10, 8),
            [TileKind.TaskbarApp] = (8, 8),
            [TileKind.WindowsControl] = (8, 8),
            [TileKind.BrightnessMixer] = (14, 10),
        };
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            var limits = PanelLayoutRules.Limits(kind);
            Assert.Equal((48, 24), (limits.MaxWidth, limits.MaxHeight));
            Assert.Equal(minimums[kind], (limits.MinWidth, limits.MinHeight));
            // A whole page of one tile is valid; one cell under the
            // minimum still is not.
            var sample = PanelLayoutTests.Sample(kind, "t");
            Assert.NotNull(PanelLayoutRules.ValidTile(
                sample with { Rect = new GridRect(0, 0, 48, 24) }));
            Assert.Null(PanelLayoutRules.ValidTile(sample with
            {
                Rect = new GridRect(0, 0, limits.MinWidth - 1, limits.MinHeight),
            }));
        }

        // Resize grows to the grid when nothing is in the way.
        var alone = new PageLayout([new PanelTile("a", TileKind.Clock, new(0, 0, 14, 13))]);
        Assert.Equal(new GridRect(0, 0, 48, 24),
            PanelLayoutEngine.ResizeTile(alone, "a", 90, 90).Tile("a")!.Rect);
    }

    [Fact]
    public void ElementsAreTheContractPerKind()
    {
        // The v0.7.5 contract ungrouped these; V075Tests holds every
        // kind's exact list.
        Assert.Equal(["title", "value", "date", "detail", "ci"],
            PanelLayoutRules.ElementsFor(TileKind.Clock));
        Assert.Equal(["icon", "title", "subtitle"], PanelLayoutRules.ElementsFor(TileKind.Action));
        Assert.Equal(["title", "body"], PanelLayoutRules.ElementsFor(TileKind.Note));
        Assert.All(Enum.GetValues<TileKind>(), kind =>
        {
            var ids = PanelLayoutRules.ElementsFor(kind);
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.True(ids.Count <= PanelLayoutRules.MaxElementOffsets);
        });
    }

    [Fact]
    public void OffsetsCanonicaliseFirstValidWinsAndDropTheRest()
    {
        var offsets = PanelLayoutRules.CanonicalOffsets(TileKind.Cpu,
        [
            new("graph", 100, -50),
            new("graph", 5, 5),          // duplicate: first wins
            new("artwork", 10, 10),      // not this kind's
            new("nonsense", 10, 10),     // unknown
            new("value", 901, 0),        // out of range
            new("value", -900, 900),     // first valid for value
            new("title", 0, 0),          // dropped, and wins its place
            new("title", 40, 40),
            new("detail", 0, 12),
        ]);
        Assert.Equal(
            [new ElementOffset("graph", 100, -50), new("value", -900, 900),
             new("detail", 0, 12)],
            offsets);

        var config = PanelLayoutRules.WithOffset(TileKind.Cpu, new TileConfig(), "graph", 5000, -3);
        Assert.Equal([new ElementOffset("graph", 900, -3)], config.ElementOffsets);
        Assert.Empty(PanelLayoutRules.WithOffset(TileKind.Cpu, config, "graph", 0, 0)
            .ElementOffsets);
    }

    [Fact]
    public void ThemesIconsAndOffsetsRoundTripByTheirWireNames()
    {
        var tile = new PanelTile("s", TileKind.Shortcuts, new(0, 0, 20, 16), new TileConfig
        {
            ShortcutIds = ["chrome", "vscode", "files", "lock-pc"],
            ShortcutLogoIds = [Logo, "", Logo],
            ThemeAccent = "#30d158",
            ThemeBackground = "#101820",
            ThemeText = "#F0F0F0",
            IconThemed = false,
            ElementOffsets = [new("controls", 25, -40)],
        });
        var json = PanelConfigCodec.ToJson(Document(tile));
        var written = json["layout"]!["pages"]!["home"]![0]!.AsObject();
        Assert.Equal("#30D158", written["themeAccent"]!.GetValue<string>());
        Assert.Equal("#101820", written["themeBackground"]!.GetValue<string>());
        Assert.Equal("#F0F0F0", written["themeText"]!.GetValue<string>());
        Assert.False(written["iconThemed"]!.GetValue<bool>());
        Assert.Equal(3, written["shortcutLogoIds"]!.AsArray().Count);
        var offset = written["elementOffsets"]![0]!.AsObject();
        // A grouped v0.7.4 move expands to the four buttons.
        Assert.Equal(4, written["elementOffsets"]!.AsArray().Count);
        Assert.Equal(("button1", 25, -40),
            (offset["id"]!.GetValue<string>(), offset["x"]!.GetValue<int>(),
             offset["y"]!.GetValue<int>()));
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());

        // The default icon theming rides absent, and a plain tile
        // carries none of the new fields at all.
        var plain = PanelConfigCodec.ToJson(
            Document(new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
        var clock = plain["layout"]!["pages"]!["home"]![0]!.AsObject();
        Assert.All(
            new[] { "themeAccent", "themeBackground", "themeText", "iconThemed",
                    "shortcutLogoIds", "elementOffsets" },
            name => Assert.False(clock.ContainsKey(name)));
    }

    [Fact]
    public void InvalidColoursAndLogoIdsDropWithoutCostingThePage()
    {
        var json = PanelConfigCodec.ToJson(Document(new PanelTile(
            "s", TileKind.Shortcuts, new(0, 0, 20, 16), new TileConfig
            {
                ShortcutIds = ["chrome", "vscode", "files", "lock-pc"],
            })));
        var tile = json["layout"]!["pages"]!["home"]![0]!.AsObject();
        tile["themeAccent"] = "blue";
        tile["themeBackground"] = 12345;
        tile["themeText"] = "#12ABEF";
        tile["shortcutLogoIds"] = new JsonArray(@"C:\evil.png", Logo, "", "");
        tile["elementOffsets"] = new JsonArray(
            new JsonObject { ["id"] = "graph", ["x"] = 1, ["y"] = 1 },
            new JsonObject { ["id"] = "title", ["x"] = 9999, ["y"] = 0 });
        Assert.True(Parse(json, out var parsed));
        var config = parsed!.Layout.Home.Tiles[0].Config;
        Assert.Null(config.ThemeAccent);
        Assert.Null(config.ThemeBackground);
        Assert.Equal("#12ABEF", config.ThemeText);
        Assert.Equal(["", Logo], config.ShortcutLogoIds);
        Assert.Empty(config.ElementOffsets);
        Assert.True(config.IconThemed);

        // Shape is still strict: an unknown field, a mistyped axis and
        // a non-boolean iconThemed refuse the document.
        var unknown = PanelConfigCodec.ToJson(Document(
            new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
        unknown["layout"]!["pages"]!["home"]![0]!.AsObject()["wallpaper"] = "x";
        Assert.False(Parse(unknown, out _));
        var mistyped = PanelConfigCodec.ToJson(Document(
            new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
        mistyped["layout"]!["pages"]!["home"]![0]!.AsObject()["iconThemed"] = "yes";
        Assert.False(Parse(mistyped, out _));
        var axis = PanelConfigCodec.ToJson(Document(
            new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
        axis["layout"]!["pages"]!["home"]![0]!.AsObject()["elementOffsets"] = new JsonArray(
            new JsonObject { ["id"] = "title", ["x"] = 1.5, ["y"] = 0 });
        Assert.False(Parse(axis, out _));

        // Written list bounds are the contract's exactly.
        var tooManyOffsets = PanelConfigCodec.ToJson(Document(
            new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
        tooManyOffsets["layout"]!["pages"]!["home"]![0]!.AsObject()["elementOffsets"] =
            new JsonArray(Enumerable.Range(0, 25).Select(_ => (JsonNode)new JsonObject
            {
                ["id"] = "title",
                ["x"] = 1,
                ["y"] = 0,
            }).ToArray());
        Assert.False(Parse(tooManyOffsets, out _));
        var tooManyLogos = PanelConfigCodec.ToJson(Document(new PanelTile(
            "s", TileKind.Shortcuts, new(0, 0, 20, 16), new TileConfig
            {
                ShortcutIds = ["chrome", "vscode", "files", "lock-pc"],
            })));
        tooManyLogos["layout"]!["pages"]!["home"]![0]!.AsObject()["shortcutLogoIds"] =
            new JsonArray(Logo, Logo, Logo, Logo, Logo);
        Assert.False(Parse(tooManyLogos, out _));
    }

    [Fact]
    public void PhoneDimensionsRidePreservedAndInvalidIsAbsent()
    {
        var document = Document(new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13)))
            with
        { Phone = new PhoneDimensions(2400, 1080, 440) };
        var json = PanelConfigCodec.ToJson(document);
        Assert.Equal(2400, json["phone"]!["widthPx"]!.GetValue<int>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(new PhoneDimensions(2400, 1080, 440), parsed!.Phone);
        Assert.Equal("2400x1080 · 440dpi", PanelConfigRules.PhoneLabel(parsed.Phone));
        // A PC edit preserves it through validation.
        Assert.True(PanelConfigRules.TryValidate(
            parsed with { Name = "Rayed" }, out var safe, out _));
        Assert.Equal(parsed.Phone, safe!.Phone);

        foreach (var bad in new JsonNode[]
                 {
                     new JsonObject { ["widthPx"] = 100, ["heightPx"] = 1080, ["densityDpi"] = 440 },
                     new JsonObject { ["widthPx"] = 2400, ["heightPx"] = 1080, ["densityDpi"] = 20 },
                     new JsonObject { ["widthPx"] = "2400", ["heightPx"] = 1080, ["densityDpi"] = 440 },
                     new JsonObject { ["widthPx"] = 2400 },
                     new JsonObject
                     {
                         ["widthPx"] = 2400, ["heightPx"] = 1080,
                         ["densityDpi"] = 440, ["model"] = "x",
                     },
                     JsonValue.Create("2400x1080")!,
                 })
        {
            var attempt = PanelConfigCodec.ToJson(Document(
                new PanelTile("c", TileKind.Clock, new(0, 0, 14, 13))));
            attempt["phone"] = bad.DeepClone();
            Assert.True(Parse(attempt, out var tolerated));
            Assert.Null(tolerated!.Phone);
        }
    }

    [Fact]
    public void TheCanvasIsThePhonesAspectOrTheLabelledFallback()
    {
        var (width, height, header) =
            WindowLayout.PhoneCanvas(1000, 600, new PhoneDimensions(2400, 1080, 440));
        Assert.Equal(2400.0 / 1080, width / height, precision: 6);
        Assert.True(width <= 1000 && height <= 600 && header is >= 30 and <= 58);
        var fallback = WindowLayout.PhoneCanvas(1000, 600, null);
        Assert.Equal(WindowLayout.FallbackPhoneAspect,
            fallback.Width / fallback.Height, precision: 6);
        Assert.Contains("unknown", PanelConfigRules.PhoneLabel(null));
        // A small column still fits whole.
        var small = WindowLayout.PhoneCanvas(320, 240, new PhoneDimensions(2400, 1080, 440));
        Assert.True(small.Width <= 320 && small.Height <= 240);
    }

    [Fact]
    public void TheCatalogueHasNoDuplicatesAndEveryStyleIsItsOwnEntry()
    {
        var dynamic = CommandRules.Builtins.Select(TileCatalogue.Command)
            .Concat(
            [
                TileCatalogue.PcApp(Logo, "Steam", "steam.exe"),
                TileCatalogue.PcApp("fedcba9876543210fedcba9876543210", "Steam", "steam.exe"),
            ]);
        var all = TileCatalogue.All(
            DeckActions.DefaultHomeShortcutIds, ["C:", "D:", "C:"], dynamic);
        Assert.Equal(all.Count, all.Select(TileCatalogue.Fingerprint).Distinct().Count());
        Assert.Equal(all.Count, all.Select(e => e.Key).Distinct().Count());

        // Every honest style, labelled with what it adds; no entry
        // promises three styles and adds one.
        var stats = TileCatalogue.Stats(["C:"]);
        Assert.Contains(stats, e => e.Label == "CPU — Graph"
            && e.Config.Style == StatStyle.Graph);
        Assert.Contains(stats, e => e.Label == "GPU — Meter (bar)"
            && e.Config.Style == StatStyle.Meter);
        Assert.Contains(stats, e => e.Label == "Drive C: — Number");
        Assert.Contains(stats, e => e.Label == "Drive C: — Meter (bar)");
        Assert.DoesNotContain(stats, e => e.Config.Stat == StatMetric.Ping
            && e.Config.Style != StatStyle.Number);
        Assert.All(all, e => Assert.DoesNotContain("Number, Meter, Graph", e.Detail));

        // Buttons say button; graph and bar cards say so.
        Assert.All(TileCatalogue.Actions(), e => Assert.Contains("button", e.Detail));
        Assert.Contains("graph", PanelLayoutRules.CatalogueDetail(TileKind.CpuHistory));
        Assert.Contains("VRAM bar", PanelLayoutRules.CatalogueDetail(TileKind.Gpu));
        Assert.Contains("Vertical", PanelLayoutRules.CatalogueDetail(TileKind.AppVolume));
        Assert.Contains("master", PanelLayoutRules.CatalogueDetail(TileKind.AppVolume));

        // Every entry is a tile the rules accept at its default size.
        Assert.All(all, entry =>
        {
            var (w, h) = PanelLayoutRules.DefaultSize(entry.Kind);
            Assert.NotNull(PanelLayoutRules.ValidTile(
                new PanelTile("t", entry.Kind, new GridRect(0, 0, w, h), entry.Config)));
        });
    }

    private static byte[] Png(int width = 64, int height = 64, int bytes = 64)
    {
        var png = new byte[Math.Max(33, bytes)];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(png, 0);
        png[11] = 13;
        "IHDR"u8.CopyTo(png.AsSpan(12));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(
            png.AsSpan(16), (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(
            png.AsSpan(20), (uint)height);
        return png;
    }

    [Fact]
    public void TileIconsArePerDeviceBoundedAndNamedByIdAlone()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ol-deck-icons-{Guid.NewGuid():N}");
        try
        {
            var store = new TileIconStore(folder);
            var phone = Guid.NewGuid();
            var other = Guid.NewGuid();
            Assert.Equal(TileIconWriteStatus.Stored, store.Put(phone, Logo, Png()));
            Assert.Equal(Png(), store.Get(phone, Logo));
            Assert.Null(store.Get(other, Logo));
            Assert.Null(store.Get(phone, "../../etc/passwd"));
            Assert.Equal(TileIconWriteStatus.Invalid, store.Put(phone, "../x", Png()));
            Assert.Equal(TileIconWriteStatus.Invalid,
                store.Put(phone, Logo, "not a png"u8.ToArray()));
            Assert.Equal(TileIconWriteStatus.Invalid,
                store.Put(phone, Logo, Png(width: 4096)));
            Assert.Equal(TileIconWriteStatus.Invalid,
                store.Put(phone, Logo, Png(bytes: TileIconStore.MaxBytes + 1)));
            // Replacement is the same id, new picture.
            Assert.Equal(TileIconWriteStatus.Stored, store.Put(phone, Logo, Png(32, 32)));
            Assert.Equal(Png(32, 32), store.Get(phone, Logo));

            for (var i = 1; i < TileIconStore.MaxPerDevice; i++)
            {
                Assert.Equal(TileIconWriteStatus.Stored,
                    store.Put(phone, i.ToString("x32"), Png()));
            }

            Assert.Equal(TileIconWriteStatus.Full,
                store.Put(phone, "f".PadLeft(32, 'f'), Png()));
            // Full never blocks replacing one already held.
            Assert.Equal(TileIconWriteStatus.Stored, store.Put(phone, Logo, Png()));
            store.RemoveDevice(phone);
            Assert.Null(store.Get(phone, Logo));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public void IconThemingKeepsAlphaLiftsDarkAndReadsAsTheAccent()
    {
        var accent = (R: 0x29, G: 0x97, B: 0xFF);
        Assert.Equal(((byte)1, (byte)2, (byte)3, (byte)0),
            IconTheming.Duotone(1, 2, 3, 0, accent));
        var dark = IconTheming.Duotone(0, 0, 0, 255, accent);
        Assert.True(dark.B > 60 && dark.A == 255); // Lifted, not vanished.
        var light = IconTheming.Duotone(255, 255, 255, 200, accent);
        Assert.Equal(200, light.A);
        Assert.True(light.R > dark.R && light.B >= dark.B);
        // Blue stays the dominant channel of a blue accent.
        var mid = IconTheming.Duotone(128, 128, 128, 255, accent);
        Assert.True(mid.B > mid.G && mid.G > mid.R);
    }

    [Fact]
    public void TemperaturesAreSaneOrAbsentAndMatchedByName()
    {
        Assert.Equal(52, TemperatureRules.FromNvml(52));
        Assert.Equal(125, TemperatureRules.Sane(125));
        Assert.Null(TemperatureRules.Sane(125.1));
        Assert.Null(TemperatureRules.Sane(-1));
        Assert.Null(TemperatureRules.Sane(double.NaN));
        Assert.Null(TemperatureRules.FromNvml(4000));

        Assert.Equal(1, TemperatureRules.MatchNvmlDevice(
            "NVIDIA GeForce RTX 4070",
            ["NVIDIA GeForce GTX 1650", "NVIDIA GeForce RTX 4070"]));
        Assert.Equal(0, TemperatureRules.MatchNvmlDevice(
            "NVIDIA GeForce RTX 4070 Laptop GPU", ["NVIDIA GeForce RTX 4070"]));
        Assert.Equal(0, TemperatureRules.MatchNvmlDevice(
            "NVIDIA RTX A2000", ["Something Else"])); // Single device, NVIDIA adapter.
        Assert.Null(TemperatureRules.MatchNvmlDevice(
            "Intel(R) UHD Graphics", ["NVIDIA GeForce RTX 4070"]));
        Assert.Null(TemperatureRules.MatchNvmlDevice(
            "NVIDIA GeForce RTX 4070",
            ["NVIDIA GeForce RTX 4070", "NVIDIA GeForce RTX 4070"]));
        Assert.Null(TemperatureRules.MatchNvmlDevice(null, ["NVIDIA GeForce RTX 4070"]));
        Assert.Null(TemperatureRules.MatchNvmlDevice("NVIDIA GeForce RTX 4070", []));
    }

    [Fact]
    public async Task QuittingBeginsOnceAndTheStopIsBounded()
    {
        var coordinator = new ShutdownCoordinator();
        Assert.True(coordinator.TryBegin());
        Assert.False(coordinator.TryBegin());
        Assert.True(coordinator.Begun);

        Assert.Equal(ShutdownOutcome.Completed,
            await ShutdownCoordinator.StopBoundedAsync(
                () => Task.CompletedTask, TimeSpan.FromSeconds(5)));
        Assert.Equal(ShutdownOutcome.TimedOut,
            await ShutdownCoordinator.StopBoundedAsync(
                () => Task.Delay(TimeSpan.FromSeconds(30)), TimeSpan.FromMilliseconds(60)));
        Assert.Equal(ShutdownOutcome.Failed,
            await ShutdownCoordinator.StopBoundedAsync(
                () => throw new IOException("host"), TimeSpan.FromSeconds(5)));
        // A synchronization context that never turns again — the
        // shut-down WPF dispatcher of the v0.7.0 bug — cannot strand
        // the stop: it runs off the caller's context whole.
        Assert.Equal(ShutdownOutcome.Completed, await StopUnderDeadContext());
    }

    private static async Task<ShutdownOutcome> StopUnderDeadContext()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DeadContext());
        try
        {
            return await ShutdownCoordinator.StopBoundedAsync(
                    async () => await Task.Delay(10), TimeSpan.FromSeconds(5))
                .ConfigureAwait(false);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class DeadContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Posted to a loop that will never turn again.
        }
    }

}
