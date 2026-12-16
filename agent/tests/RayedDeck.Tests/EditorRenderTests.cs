using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.4: the phone renders its own tiles for the PC editor's
/// draft. One request a device, named by the exact draft and page,
/// pictures published only whole, the previous page kept beside the
/// current one and nothing more, and every byte the phone sends
/// bounded and checked at the boundary. Linux tests are logic proof
/// only; no phone rendered anything here.</summary>
public class EditorRenderTests
{
    private static readonly Guid Device = Guid.NewGuid();

    private static PanelConfigDocument Draft(string name = "Rayed") =>
        new(name, PanelLayoutRules.Defaults(), new PanelSettings());

    private static byte[] FakePng(int width, int height, int length = 64)
    {
        var bytes = new byte[Math.Max(length, 33)];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(8), 13);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        return bytes;
    }

    private static JsonObject Completion(IReadOnlyList<string> tileIds)
    {
        var tiles = new JsonArray();
        foreach (var id in tileIds)
        {
            tiles.Add(new JsonObject
            {
                ["id"] = id,
                ["widthPx"] = 800,
                ["heightPx"] = 400,
                ["elements"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["id"] = "title", ["x"] = -100, ["y"] = 0,
                        ["width"] = 500, ["height"] = 200,
                    },
                    new JsonObject
                    {
                        ["id"] = "value", ["x"] = 100, ["y"] = 300,
                        ["width"] = 800, ["height"] = 400,
                    },
                },
            });
        }

        return new JsonObject { ["version"] = 1, ["tiles"] = tiles };
    }

    private static EditorRenderWriteStatus Complete(
        EditorRenderService service, string? id, string json, Guid? device = null)
    {
        using var document = JsonDocument.Parse(json);
        return service.Complete(device ?? Device, id, document.RootElement);
    }

    /// <summary>The pending page uploaded and completed whole, the way
    /// the phone does it.</summary>
    private static string Render(EditorRenderService service, Guid? device = null)
    {
        var pending = service.PendingRequest(device ?? Device)!;
        for (var index = 0; index < pending.TileIds.Count; index++)
        {
            Assert.Equal(EditorRenderWriteStatus.Accepted,
                service.PutTile(device ?? Device, pending.Id, index,
                    FakePng(800, 400, 64 + index)));
        }

        Assert.Equal(EditorRenderWriteStatus.Accepted,
            Complete(service, pending.Id, Completion(pending.TileIds).ToJsonString(), device));
        return pending.Id;
    }

    [Fact]
    public void ARequestIsTheExactDraftAndPageAndIsNeverAskedForTwice()
    {
        var service = new EditorRenderService();
        Assert.Null(service.PendingRequest(Device));

        var id = service.SetRequest(Device, PanelPage.Home, Draft());
        Assert.NotNull(id);
        Assert.Equal(64, id.Length);
        Assert.All(id, c => Assert.True(char.IsAsciiHexDigitLower(c)));
        var pending = service.PendingRequest(Device)!;
        Assert.Equal(id, pending.Id);
        Assert.Equal("home", pending.Page);
        Assert.Equal(EditorRenderService.RequestId(PanelPage.Home, pending.ConfigJson), id);
        Assert.Equal(
            PanelLayoutRules.Defaults().Home.Tiles.Select(tile => tile.Id), pending.TileIds);

        // The wire whole: the version, the id, the page's own name and
        // the existing panel-config document.
        var wire = pending.ToJson();
        Assert.Equal(1, wire["version"]!.GetValue<int>());
        Assert.Equal(id, wire["id"]!.GetValue<string>());
        Assert.Equal("home", wire["page"]!.GetValue<string>());
        Assert.Equal(pending.ConfigJson, wire["config"]!.ToJsonString());
        Assert.True(PanelConfigCodec.TryParse(
            JsonDocument.Parse(pending.ConfigJson).RootElement, out _, out _));

        // The same draft and page again changes nothing an editor or a
        // phone could see, finished or not.
        var version = service.Version;
        Assert.Equal(id, service.SetRequest(Device, PanelPage.Home, Draft()));
        Assert.Equal(version, service.Version);
        Render(service);
        Assert.Null(service.PendingRequest(Device));
        Assert.Equal(id, service.SetRequest(Device, PanelPage.Home, Draft()));
        Assert.Null(service.PendingRequest(Device));

        // Another page, and another draft, are other requests.
        Assert.NotEqual(id, service.SetRequest(Device, PanelPage.System, Draft()));
        Assert.Equal("system", service.PendingRequest(Device)!.ToJson()["page"]!.GetValue<string>());
        var renamed = service.SetRequest(Device, PanelPage.System, Draft("Roo"));
        Assert.NotEqual(id, renamed);
        Assert.Equal(renamed, service.PendingRequest(Device)!.Id);
    }

    [Fact]
    public void ADraftThatIsNotAPanelYetIsNeverSentToThePhone()
    {
        var service = new EditorRenderService();
        var id = service.SetRequest(Device, PanelPage.Home, Draft());
        Render(service);
        var version = service.Version;

        Assert.Null(service.SetRequest(Device, PanelPage.Home, Draft("  ")));
        Assert.Null(service.SetRequest(Device, PanelPage.Home,
            Draft() with
            {
                Settings = new PanelSettings { GithubRepo = "not a repo" },
            }));

        // The last request and its pictures stand, untouched.
        Assert.Equal(version, service.Version);
        var snapshot = service.Snapshot(Device);
        Assert.Equal(id, snapshot.RequestId);
        Assert.True(snapshot.IsComplete);
        Assert.NotNull(snapshot.Tile(PanelPage.Home, "home.clock"));
    }

    [Fact]
    public void ATileIsABoundedPngInThePageAndAStaleRequestIsUnknown()
    {
        Assert.Equal(2 * 1024 * 1024, EditorRenderService.MaxTileBytes);
        Assert.Equal(64 * 1024, EditorRenderService.MaxCompleteBytes);
        Assert.True(EditorRenderService.IsAcceptablePng(FakePng(4096, 1000)));
        Assert.True(EditorRenderService.IsAcceptablePng(
            FakePng(800, 400, EditorRenderService.MaxTileBytes)));
        Assert.False(EditorRenderService.IsAcceptablePng(null));
        Assert.False(EditorRenderService.IsAcceptablePng([]));
        Assert.False(EditorRenderService.IsAcceptablePng(FakePng(800, 400)[..32]));
        Assert.False(EditorRenderService.IsAcceptablePng(FakePng(4097, 10)));
        Assert.False(EditorRenderService.IsAcceptablePng(FakePng(10, 4097)));
        // Inside both sides, past the pixels.
        Assert.False(EditorRenderService.IsAcceptablePng(FakePng(3000, 3000)));
        Assert.False(EditorRenderService.IsAcceptablePng(
            FakePng(800, 400, EditorRenderService.MaxTileBytes + 1)));
        var notPng = FakePng(800, 400);
        notPng[1] = 0;
        Assert.False(EditorRenderService.IsAcceptablePng(notPng));

        var service = new EditorRenderService();
        var stale = service.SetRequest(Device, PanelPage.Home, Draft());
        var id = service.SetRequest(Device, PanelPage.Home, Draft("Roo"));
        Assert.Equal(EditorRenderWriteStatus.UnknownRequest,
            service.PutTile(Device, stale, 0, FakePng(800, 400)));
        Assert.Equal(EditorRenderWriteStatus.UnknownRequest,
            Complete(service, stale, Completion([]).ToJsonString()));
        Assert.Equal(EditorRenderWriteStatus.Invalid,
            service.PutTile(Device, id, -1, FakePng(800, 400)));
        Assert.Equal(EditorRenderWriteStatus.Invalid,
            service.PutTile(Device, id, 99, FakePng(800, 400)));
        Assert.Equal(EditorRenderWriteStatus.Invalid,
            service.PutTile(Device, id, 0, notPng));

        // An upload on its own is not a visible change; the completed
        // page is.
        var version = service.Version;
        Assert.Equal(EditorRenderWriteStatus.Accepted,
            service.PutTile(Device, id, 0, FakePng(800, 400)));
        Assert.Equal(version, service.Version);
        Assert.Empty(service.Snapshot(Device).Tiles);
    }

    [Fact]
    public void CompletionIsStrictWholeAndEveryPictureMustHaveArrived()
    {
        var service = new EditorRenderService();
        var draft = Draft();
        var clock = draft.Layout.Home.Tile("home.clock")!;
        draft = draft with
        {
            Layout = draft.Layout.WithPage(PanelPage.Home, new PageLayout(
                draft.Layout.Home.Tiles.Select(tile => tile.Id == clock.Id
                    ? tile with
                    {
                        Config = tile.Config with
                        {
                            ElementOffsets = [new ElementOffset("title", 100, -50)],
                        },
                    }
                    : tile).ToList())),
        };
        var id = service.SetRequest(Device, PanelPage.Home, draft)!;
        var pending = service.PendingRequest(Device)!;

        // Not one picture yet, however the body reads.
        Assert.Equal(EditorRenderWriteStatus.Incomplete,
            Complete(service, id, Completion(pending.TileIds).ToJsonString()));
        for (var index = 0; index < pending.TileIds.Count; index++)
        {
            service.PutTile(Device, id, index, FakePng(800, 400, 64 + index));
        }

        string Mutated(Action<JsonObject> change)
        {
            var body = Completion(pending.TileIds);
            change(body);
            return body.ToJsonString();
        }

        JsonObject Tile(JsonObject body, int index = 0) =>
            body["tiles"]!.AsArray()[index]!.AsObject();
        JsonObject Element(JsonObject body) =>
            Tile(body)["elements"]!.AsArray()[0]!.AsObject();

        var refused = new[]
        {
            Mutated(body => body["version"] = 2),
            Mutated(body => body["extra"] = true),
            Mutated(body => body.Remove("tiles")),
            Mutated(body => Tile(body)["path"] = "C:\\thing.png"),
            Mutated(body => Tile(body)["id"] = "home.other"),
            Mutated(body => body["tiles"]!.AsArray().RemoveAt(0)),
            // The request's tiles, in another order, are not the page.
            Mutated(body =>
            {
                var tiles = body["tiles"]!.AsArray();
                var first = tiles[0]!.DeepClone();
                tiles[0] = tiles[1]!.DeepClone();
                tiles[1] = first;
            }),
            Mutated(body => Tile(body)["widthPx"] = 0),
            Mutated(body => Tile(body)["heightPx"] = 4097),
            Mutated(body => Tile(body)["widthPx"] = 800.5),
            Mutated(body => Tile(body)["widthPx"] = "800"),
            Mutated(body => Element(body)["x"] = -3001),
            Mutated(body => Element(body)["y"] = 4001),
            Mutated(body => Element(body)["width"] = -1),
            Mutated(body => Element(body)["height"] = 8001),
            Mutated(body => Element(body)["id"] = new string('x', 33)),
            Mutated(body => Element(body)["id"] = " "),
            Mutated(body => Tile(body)["elements"]!.AsArray()[1]!.AsObject()["id"] = "title"),
            Mutated(body => Tile(body)["elements"] = new JsonArray(
                Enumerable.Range(0, 25).Select(index => (JsonNode)new JsonObject
                {
                    ["id"] = $"e{index}", ["x"] = 0, ["y"] = 0,
                    ["width"] = 10, ["height"] = 10,
                }).ToArray())),
            "{\"version\":1,\"version\":1,\"tiles\":[]}",
            "[]",
        };
        foreach (var body in refused)
        {
            Assert.Equal(EditorRenderWriteStatus.Invalid, Complete(service, id, body));
            Assert.False(service.Snapshot(Device).IsComplete);
        }

        Assert.Equal(EditorRenderWriteStatus.Accepted,
            Complete(service, id, Completion(pending.TileIds).ToJsonString()));
        var rendered = service.Snapshot(Device).Tile(PanelPage.Home, "home.clock")!;
        Assert.Equal(id, rendered.RequestId);
        Assert.Equal(800, rendered.WidthPx);
        Assert.Equal(new EditorRenderElement("title", -100, 0, 500, 200),
            rendered.Elements[0]);
        // The offsets baked into the picture, so a stale hotspot can be
        // shifted by exactly how far the draft moved on.
        Assert.Equal([new ElementOffset("title", 100, -50)], rendered.RenderedOffsets);

        // The same completion again is the same success: an answer can
        // be lost on the LAN.
        Assert.Equal(EditorRenderWriteStatus.Accepted,
            Complete(service, id, Completion(pending.TileIds).ToJsonString()));
    }

    [Fact]
    public void AnEmptyPageCompletesWithNoTiles()
    {
        var service = new EditorRenderService();
        var draft = Draft() with
        {
            Layout = Draft().Layout.WithPage(PanelPage.Home, new PageLayout([])),
        };
        var id = service.SetRequest(Device, PanelPage.Home, draft)!;
        Assert.Empty(service.PendingRequest(Device)!.TileIds);
        Assert.Equal(EditorRenderWriteStatus.Accepted,
            Complete(service, id, "{\"version\":1,\"tiles\":[]}"));
        Assert.True(service.Snapshot(Device).IsComplete);
        Assert.Null(service.PendingRequest(Device));
    }

    [Fact]
    public void TheLastPicturesStayWhileANewRenderIsOwedAndPagesAreBounded()
    {
        var service = new EditorRenderService();
        service.SetRequest(Device, PanelPage.Home, Draft());
        var home = Render(service);

        // A draft change: the phone owes a page, and the tile keeps
        // its last picture, by who it is, until the new one lands.
        var changed = service.SetRequest(Device, PanelPage.Home, Draft("Roo"));
        var waiting = service.Snapshot(Device);
        Assert.Equal(changed, waiting.RequestId);
        Assert.False(waiting.IsComplete);
        Assert.Equal(home, waiting.Tile(PanelPage.Home, "home.clock")!.RequestId);
        Render(service);
        Assert.Equal(changed,
            service.Snapshot(Device).Tile(PanelPage.Home, "home.clock")!.RequestId);

        // A page switch keeps the page left behind, and switching
        // back finds its pictures still there.
        service.SetRequest(Device, PanelPage.System, Draft("Roo"));
        Assert.NotNull(service.Snapshot(Device).Tile(PanelPage.Home, "home.clock"));
        Render(service);
        service.SetRequest(Device, PanelPage.Home, Draft("Roo"));
        Assert.NotNull(service.Snapshot(Device).Tile(PanelPage.Home, "home.clock"));
        Assert.NotNull(service.Snapshot(Device).Tile(PanelPage.System, "system.storage"));

        // The third page costs the oldest its pictures: the current
        // page and one previous, never three pages of PNGs.
        service.SetRequest(Device, PanelPage.Controls, Draft("Roo"));
        var bounded = service.Snapshot(Device);
        Assert.NotNull(bounded.Tile(PanelPage.Home, "home.clock"));
        Assert.Null(bounded.Tile(PanelPage.System, "system.storage"));
        Render(service);
        var done = service.Snapshot(Device);
        Assert.Equal(
            ["controls", "home"],
            done.Tiles.Keys.Select(key => key.Page).Distinct().OrderBy(page => page));
    }

    [Fact]
    public void DevicesAreApartAndAPairingTakesItsPicturesWithIt()
    {
        var service = new EditorRenderService();
        var other = Guid.NewGuid();
        var id = service.SetRequest(Device, PanelPage.Home, Draft());
        Assert.Null(service.PendingRequest(other));
        Assert.Equal(EditorRenderWriteStatus.UnknownRequest,
            service.PutTile(other, id, 0, FakePng(800, 400)));
        Render(service);

        var version = service.Version;
        service.RemoveDevice(Device);
        Assert.True(service.Version > version);
        Assert.Null(service.Snapshot(Device).RequestId);
        Assert.Empty(service.Snapshot(Device).Tiles);
        Assert.Null(service.PendingRequest(Device));
    }

    [Fact]
    public void TheStatusLineNeverPassesAStaleOrGuessedTileOffAsThePhone()
    {
        // Connected, valid, current, all shown, has a picture.
        Assert.Equal("Phone preview · sample values",
            EditorRenderStatus.Text(true, true, true, true, true));
        // An empty page has no tile to miss.
        Assert.Equal("Phone preview · sample values",
            EditorRenderStatus.Text(true, true, true, true, false));
        // Finished, but a picture would not decode.
        Assert.Equal("Phone preview incomplete · approximate where a tile is missing",
            EditorRenderStatus.Text(true, true, true, false, true));
        Assert.Equal("Phone preview updating…",
            EditorRenderStatus.Text(true, true, false, false, true));
        // A first open, or a phone too old to render.
        Assert.Equal("Waiting for phone preview… · approximate preview",
            EditorRenderStatus.Text(true, true, false, false, false));
        Assert.Equal("Phone offline · last phone preview",
            EditorRenderStatus.Text(false, true, false, false, true));
        Assert.Equal("Phone offline · approximate preview",
            EditorRenderStatus.Text(false, true, false, false, false));
        Assert.Equal("Draft isn't a valid panel yet · last phone preview",
            EditorRenderStatus.Text(true, false, false, false, true));
        Assert.Equal("Draft isn't a valid panel yet · approximate preview",
            EditorRenderStatus.Text(false, false, false, false, false));
        // A finished render of this exact draft stays current when the
        // phone then goes offline: it is still the phone's picture.
        Assert.Equal("Phone preview · sample values",
            EditorRenderStatus.Text(false, true, true, true, true));
    }
}
