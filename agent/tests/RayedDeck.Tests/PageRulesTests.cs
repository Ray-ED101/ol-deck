using System.Text.Json;
using System.Text.Json.Nodes;
using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>Any page deletable or renamed, the shared 2026-12-16
/// contract on the agent side: optional deletedCorePages and
/// corePageNames, one to eight visible pages, start-page fallback,
/// and old documents byte-for-byte the shape they were.</summary>
public class PageRulesTests
{
    private static bool Parse(JsonNode node, out PanelConfigDocument? document)
    {
        using var json = JsonDocument.Parse(node.ToJsonString());
        return PanelConfigCodec.TryParse(json.RootElement, out document, out _);
    }

    private static JsonObject Json(PanelLayouts layout, PanelSettings? settings = null) =>
        PanelConfigCodec.ToJson(new PanelConfigDocument(
            "Rayed", layout, settings ?? new PanelSettings()));

    [Fact]
    public void CorePagesDeleteRenameAndRoundTrip()
    {
        var layout = PanelLayoutRules.Defaults();
        layout = PageRules.Rename(layout, "controls", "  Desk  ");
        layout = PageRules.Delete(layout, "home");
        Assert.Equal(["system", "controls"], layout.PageKeys);
        Assert.Empty(layout.Home.Tiles);
        Assert.Null(layout.PageByKey("home"));
        Assert.Equal("Desk", layout.PageName("controls"));
        Assert.Equal("Desk", EditorPages.SelectorLabel(layout, "controls"));

        var json = Json(layout);
        Assert.Equal(["home"],
            json["layout"]!["deletedCorePages"]!.AsArray()
                .Select(node => node!.GetValue<string>()));
        Assert.Equal("Desk",
            json["layout"]!["corePageNames"]!["controls"]!.GetValue<string>());
        Assert.True(Parse(json, out var parsed));
        Assert.Equal(json.ToJsonString(), PanelConfigCodec.ToJson(parsed!).ToJsonString());
        Assert.Equal(["system", "controls"], parsed!.Layout.PageKeys);
    }

    [Fact]
    public void OnePageIsTheFloorAndEightVisibleTheCeiling()
    {
        var layout = PanelLayoutRules.Defaults();
        layout = PageRules.Delete(PageRules.Delete(layout, "system"), "controls");
        Assert.Equal(["home"], layout.PageKeys);
        Assert.Same(layout, PageRules.Delete(layout, "home"));

        // Every core page gone leaves room for eight extras, no more.
        layout = ExtraPageRules.Add(layout, "Only", "page-only0001");
        layout = PageRules.Delete(layout, "home");
        for (var i = 2; i <= 8; i++)
        {
            layout = ExtraPageRules.Add(layout, $"Page {i}", $"page-extra00{i}");
        }

        Assert.Equal(8, layout.PageKeys.Count);
        Assert.Equal(8, layout.ExtraPages.Count);
        Assert.Same(layout, ExtraPageRules.Add(layout, "Ninth", "page-ninth001"));
        Assert.True(Parse(Json(layout), out _));

        // Three core pages plus six extras is nine visible: refused
        // whole even though extras alone are under their bound.
        var over = PanelLayoutRules.Defaults() with
        {
            ExtraPages = layout.ExtraPages.Take(6).ToList(),
        };
        Assert.False(PanelConfigRules.TryValidate(
            new PanelConfigDocument("Rayed", over, new PanelSettings()), out _, out _));
    }

    [Fact]
    public void InvalidPageFieldsAreRefused()
    {
        var plain = Json(PanelLayoutRules.Defaults());
        Assert.False(plain["layout"]!.AsObject().ContainsKey("deletedCorePages"));
        Assert.False(plain["layout"]!.AsObject().ContainsKey("corePageNames"));

        foreach (var mutate in new Action<JsonObject>[]
                 {
                     json => json["layout"]!["deletedCorePages"] =
                         new JsonArray("home", "home"),
                     json => json["layout"]!["deletedCorePages"] = new JsonArray("desk"),
                     json => json["layout"]!["deletedCorePages"] =
                         new JsonArray("system", "home", "controls"),
                     json => json["layout"]!["corePageNames"] =
                         new JsonObject { ["desk"] = "Desk" },
                     json => json["layout"]!["corePageNames"] =
                         new JsonObject { ["home"] = "  " },
                     json => json["layout"]!["corePageNames"] =
                         new JsonObject { ["home"] = new string('x', 25) },
                     json => json["layout"]!["deletedCorePages"] = "home",
                 })
        {
            var json = Json(PanelLayoutRules.Defaults());
            mutate(json);
            Assert.False(Parse(json, out _), json.ToJsonString());
        }
    }

    [Fact]
    public void StartPageFallsBackInContractOrderAndDeletedTilesClear()
    {
        var layout = ExtraPageRules.Add(
            PanelLayoutRules.Defaults(), "Stream", "page-stream01");
        layout = PageRules.Delete(layout, "home");
        var document = new PanelConfigDocument("Rayed", layout,
            new PanelSettings { StartPage = "HOME", StartPageId = "page-stream01" });
        Assert.Equal("page-stream01", ExtraPageRules.StartPageKey(document));
        Assert.Equal("system", ExtraPageRules.StartPageKey(document with
        {
            Settings = new PanelSettings { StartPage = "HOME" },
        }));
        Assert.Equal("controls", ExtraPageRules.StartPageKey(document with
        {
            Settings = new PanelSettings { StartPage = "CONTROLS" },
        }));

        // A document that marks a page deleted but still carries its
        // tiles is canonicalised empty, never shown with them.
        var stale = PanelLayoutRules.Defaults() with { DeletedCorePages = ["home"] };
        Assert.True(PanelConfigRules.TryValidate(
            new PanelConfigDocument("Rayed", stale, new PanelSettings()),
            out var safe, out _));
        Assert.Empty(safe!.Layout.Home.Tiles);
    }

    [Fact]
    public void RenameRefusalsAndDefaultName()
    {
        var layout = PageRules.Rename(PanelLayoutRules.Defaults(), "home", "Desk");
        Assert.Equal("Desk", layout.PageName("home"));
        Assert.Same(layout, PageRules.Rename(layout, "home", " "));
        Assert.Same(layout, PageRules.Rename(layout, "gone", "Desk"));
        var restored = PageRules.Rename(layout, "home", "Home");
        Assert.Empty(restored.CorePageNames);
        var deleted = PageRules.Delete(layout, "home");
        Assert.Same(deleted, PageRules.Rename(deleted, "home", "Back"));
    }
}
