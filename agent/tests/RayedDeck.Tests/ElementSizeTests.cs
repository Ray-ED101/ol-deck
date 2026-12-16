using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>v0.7.7 sections 4 and 6: the selected element's size, in
/// the words both tile editors show and take back. The same cases
/// stand in the phone's ElementSizeTests.kt, so the two editors
/// cannot drift apart. That the bar and fields follow the mouse is
/// WPF behaviour no Linux test proves; the numbers they show and
/// accept are these.</summary>
public class ElementSizeTests
{
    [Fact]
    public void PermilleIsShownExactlyOneDecimalAndNoTrailingNoise()
    {
        Assert.Equal("100", ElementSize.PercentText(PanelLayoutRules.DefaultElementScalePermille));
        Assert.Equal("40", ElementSize.PercentText(PanelLayoutRules.MinElementScalePermille));
        Assert.Equal("300", ElementSize.PercentText(PanelLayoutRules.MaxElementScalePermille));
        Assert.Equal("123.4", ElementSize.PercentText(1234));
        Assert.Equal("120", ElementSize.PercentText(1200));
        Assert.Equal("120.9", ElementSize.PercentText(1209));
        Assert.Equal("99.5", ElementSize.PercentText(995));
        Assert.Equal("40.1", ElementSize.PercentText(401));
        Assert.Equal("299.9", ElementSize.PercentText(2999));
    }

    [Fact]
    public void TheBarNamesTheElementThenWidthByHeight()
    {
        Assert.Equal("Graph · size 120% × 80.5%", ElementSize.Text("Graph", 1200, 805));
        Assert.Equal(
            "Temperature · size 300% × 40%",
            ElementSize.Text(
                "Temperature",
                PanelLayoutRules.MaxElementScalePermille,
                PanelLayoutRules.MinElementScalePermille));
        Assert.Equal(
            "Title · size 100% × 100%",
            ElementSize.Text(
                "Title",
                PanelLayoutRules.DefaultElementScalePermille,
                PanelLayoutRules.DefaultElementScalePermille));
    }

    [Fact]
    public void ATypedSizeKeepsItsDecimalAndTheContractsEnds()
    {
        Assert.Equal(1234, ElementSize.ParsePercent("123.4"));
        Assert.Equal(1234, ElementSize.ParsePercent("123,4"));
        Assert.Equal(1200, ElementSize.ParsePercent("120"));
        Assert.Equal(1200, ElementSize.ParsePercent("120."));
        Assert.Equal(1200, ElementSize.ParsePercent(" 120.0% "));
        Assert.Equal(400, ElementSize.ParsePercent("40"));
        Assert.Equal(3000, ElementSize.ParsePercent("300"));
        Assert.Equal(2999, ElementSize.ParsePercent("299.9"));
        Assert.Equal(400, ElementSize.ParsePercent("040"));
        // Every stored scale round-trips through the fields unchanged.
        for (var permille = PanelLayoutRules.MinElementScalePermille;
             permille <= PanelLayoutRules.MaxElementScalePermille;
             permille++)
        {
            Assert.Equal(permille, ElementSize.ParsePercent(ElementSize.PercentText(permille)));
        }
    }

    [Fact]
    public void NothingIsRoundedClampedOrGuessedIntoASize()
    {
        // Outside 40..300%, ends included in the refusal a tenth out.
        foreach (var raw in new[] { "39.9", "300.1", "0", "1000", "999999" })
        {
            Assert.Null(ElementSize.ParsePercent(raw));
        }

        // More precision than permille holds, signs, letters, a
        // second separator, nothing at all, and a number long enough
        // to overflow a careless parse.
        foreach (var raw in new[]
        {
            "123.45", "123.40", "-120", "+120", "abc", "12a", "1.2.3",
            "1,2.3", ".5", "", "  ", "%", "12 0", "1234567",
            "99999999999999999999",
        })
        {
            Assert.Null(ElementSize.ParsePercent(raw));
        }

        Assert.Null(ElementSize.ParsePercent(null));
    }
}
