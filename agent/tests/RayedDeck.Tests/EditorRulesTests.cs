using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The v0.5 editor's real-device failures as pure rules: the
/// accent change that disposed the control inside its own event, the
/// pixel sizes that did not grow with DPI, and the one scroll box the
/// library was.</summary>
public class EditorRulesTests
{
    [Fact]
    public void RebuildsAskedForInsideAnEventCoalesceIntoOneLaterPass()
    {
        var rebuild = new DeferredRebuild();
        // The accent combo's event asks first and is the one that
        // schedules; the library and a second inspector request ride on
        // that same deferred pass instead of rebuilding on the spot.
        Assert.True(rebuild.Request(UiRebuild.Inspector));
        Assert.False(rebuild.Request(UiRebuild.Library));
        Assert.False(rebuild.Request(UiRebuild.Inspector));
        Assert.Equal(UiRebuild.Library | UiRebuild.Inspector, rebuild.Take());
        Assert.Equal(UiRebuild.None, rebuild.Pending);
    }

    [Fact]
    public void ARequestMadeByARebuildItselfSchedulesAFreshPass()
    {
        var rebuild = new DeferredRebuild();
        rebuild.Request(UiRebuild.Inspector);
        Assert.Equal(UiRebuild.Inspector, rebuild.Take());
        Assert.True(rebuild.Request(UiRebuild.Library));
        Assert.False(new DeferredRebuild().Request(UiRebuild.None));
    }

    [Fact]
    public void ChoosingAPresetClearsTheCustomAccentInOneStep()
    {
        var settings = new PanelSettings { Accent = "BLUE", CustomAccent = "#12ABEF" };
        var pink = PanelConfigRules.WithAccentPreset(settings, "PINK");
        Assert.Equal("PINK", pink.Accent);
        Assert.Null(pink.CustomAccent);
        Assert.Equal("#FF6482", PanelConfigRules.EffectiveAccent(pink));
        Assert.Equal(settings, PanelConfigRules.WithAccentPreset(settings, "TEAL"));
        Assert.Equal(settings, PanelConfigRules.WithAccentPreset(settings, null));
    }

    [Theory]
    [InlineData("#12abef", "#12ABEF")]
    [InlineData("12ABEF", "#12ABEF")]
    [InlineData("  #000000 ", "#000000")]
    public void ATypedCustomAccentIsNormalised(string typed, string expected) =>
        Assert.Equal(expected,
            PanelConfigRules.WithCustomAccent(new PanelSettings(), typed).CustomAccent);

    [Theory]
    [InlineData("")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#GGGGGG")]
    [InlineData("blue")]
    [InlineData(null)]
    public void AnUnusableColourChangesNothing(string? typed)
    {
        var settings = new PanelSettings { CustomAccent = "#12ABEF" };
        Assert.Equal(settings, PanelConfigRules.WithCustomAccent(settings, typed));
        Assert.Null(PanelConfigRules.Rgb(typed));
    }

    [Fact]
    public void ColourChannelsComeOnlyFromCleanColours()
    {
        Assert.Equal((0x29, 0x97, 0xFF), PanelConfigRules.Rgb("#2997FF"));
        Assert.Equal((0, 0, 0), PanelConfigRules.Rgb("#000000"));
        foreach (var preset in PanelConfigRules.AccentColours.Values)
        {
            Assert.NotNull(PanelConfigRules.Rgb(preset));
        }
    }

    // WPF units absorb display scaling: a 1920x1040 work area is that
    // at 100%, 1536x832 at 125%, 1280x693 at 150%, 960x520 at 200%.
    [Theory]
    [InlineData(1920, 1040)]
    [InlineData(1536, 832)]
    [InlineData(1280, 693)]
    [InlineData(960, 520)]
    [InlineData(683, 360)]
    public void NoWindowOpensOrStaysLargerThanItsWorkArea(double workW, double workH)
    {
        foreach (var (w, h, minW, minH) in new[]
                 { (1280.0, 800.0, 1024.0, 640.0), (560.0, 780.0, 420.0, 520.0) })
        {
            var fit = WindowLayout.Fit(workW, workH, w, h, minW, minH);
            Assert.True(fit.Width <= workW && fit.Height <= workH);
            Assert.True(fit.MinWidth <= fit.Width && fit.MinHeight <= fit.Height);
        }
    }

    [Theory]
    [InlineData(1920)]
    [InlineData(1536)]
    [InlineData(1280)]
    [InlineData(1024)]
    [InlineData(960)]
    [InlineData(683)]
    [InlineData(480)]
    public void TheThreeEditorColumnsAlwaysFitTheWindowExactly(double width)
    {
        var (library, canvas, inspector) = WindowLayout.EditorColumns(width);
        Assert.Equal(width - WindowLayout.EditorSplitterWidth,
            library + canvas + inspector, 6);
        Assert.True(library > 0 && canvas > 0 && inspector > 0);
        if (width >= 1024)
        {
            // Floors the fields still fit in, at and above the minimum.
            Assert.True(library >= 210);
            Assert.True(inspector >= 240);
            Assert.True(canvas >= 300);
        }
    }

    [Fact]
    public void ARoomyEditorKeepsItsComfortableColumns()
    {
        var (library, canvas, inspector) = WindowLayout.EditorColumns(1280);
        Assert.Equal(232, library);
        Assert.Equal(280, inspector);
        Assert.Equal(1280 - 16 - 232 - 280, canvas);
    }

    [Fact]
    public void EveryKindLivesInExactlyOneLibrarySection()
    {
        Assert.Equal(
            ["Cards", "Actions", "Stats", "PC apps", "Commands", "Notes"],
            TileLibrary.Categories.Select(TileLibrary.Label));
        foreach (var kind in Enum.GetValues<TileKind>())
        {
            Assert.Contains(TileLibrary.CategoryFor(kind), TileLibrary.Categories);
        }

        Assert.Equal(TileLibraryCategory.Cards, TileLibrary.CategoryFor(TileKind.Media));
        Assert.Equal(TileLibraryCategory.Commands, TileLibrary.CategoryFor(TileKind.Command));
        Assert.Equal(TileLibraryCategory.PcApps, TileLibrary.CategoryFor(TileKind.PcApp));
        Assert.Equal(TileLibraryCategory.Notes, TileLibrary.CategoryFor(TileKind.Note));
    }

    [Fact]
    public void OnlyThePageSelectorSaysControl()
    {
        // The button that wrapped "Controls" over a lone "s" on the real
        // PC, and nowhere else: the page's name, the preview header and
        // the internal spelling are Controls still.
        Assert.Equal(["System", "Home", "Control"],
            Enum.GetValues<PanelPage>().Select(EditorPages.SelectorLabel));
        Assert.Equal(["System", "Home", "Controls"],
            Enum.GetValues<PanelPage>().Select(EditorPages.Name));
        Assert.Equal("Controls", PanelPage.Controls.ToString());
        // The pages are a segmented row over the canvas now, not
        // buttons squeezed into the library: at the minimum width
        // the canvas still holds the three core pages whole, and
        // extra pages scroll sideways rather than wrapping or
        // cutting a label.
        var (_, canvas, _) = WindowLayout.EditorColumns(WindowLayout.MinimumEditorWidth);
        Assert.True(80 * 3 + 8 * 2 <= canvas,
            $"the page row needs 256 of the canvas's {canvas}");
    }

    [Fact]
    public void EveryBuiltInCardIsInTheCardsSection()
    {
        Assert.All(PanelLayoutRules.BuiltInKinds, kind =>
            Assert.Equal(TileLibraryCategory.Cards, TileLibrary.CategoryFor(kind)));
        Assert.Equal(16, PanelLayoutRules.BuiltInKinds.Count);
    }
}
