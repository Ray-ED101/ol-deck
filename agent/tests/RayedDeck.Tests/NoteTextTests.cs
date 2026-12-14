using RayedDeck.Core;

namespace RayedDeck.Tests;

/// <summary>The note rule both editors share: exactly "- " at the start
/// of a line is a bullet, and everything else is the user's words,
/// untouched. The raw text is never rewritten; this is display.</summary>
public class NoteTextTests
{
    [Fact]
    public void ADashAndASpaceAtTheStartOfALineIsABullet()
    {
        Assert.Equal(
            [
                new NoteLine(true, "water the plant"),
                new NoteLine(true, "stretch"),
                new NoteLine(false, "and then tea"),
            ],
            NoteText.Parse("- water the plant\n- stretch\nand then tea"));
        // Only the two marker characters come off: a second space and a
        // dash of the user's own stay in the text.
        Assert.Equal([new NoteLine(true, " indented")], NoteText.Parse("-  indented"));
        Assert.Equal([new NoteLine(true, "- nested in words")],
            NoteText.Parse("- - nested in words"));
        Assert.Equal([new NoteLine(true, "")], NoteText.Parse("- "));
    }

    [Fact]
    public void EverythingElseIsAnOrdinaryLineExactlyAsWritten()
    {
        Assert.Equal(
            [
                new NoteLine(false, "-x"),
                new NoteLine(false, "-"),
                new NoteLine(false, " - after a space"),
                new NoteLine(false, "a - b"),
                new NoteLine(false, "– an en dash"),
                new NoteLine(false, "• already a dot"),
            ],
            NoteText.Parse("-x\n-\n - after a space\na - b\n– an en dash\n• already a dot"));
    }

    [Fact]
    public void BlankLinesStayBlankWhereverTheyAre()
    {
        Assert.Equal(
            [
                new NoteLine(true, "one"),
                new NoteLine(false, ""),
                new NoteLine(true, "two"),
                new NoteLine(false, ""),
            ],
            NoteText.Parse("- one\n\n- two\n"));
        Assert.Equal([new NoteLine(false, "")], NoteText.Parse(string.Empty));
        Assert.Equal(
            [new NoteLine(false, ""), new NoteLine(false, "")], NoteText.Parse("\n"));
    }

    [Fact]
    public void ParsingNeverRewritesTheStoredNote()
    {
        // The marker comes off for display alone: a tile validated,
        // synced and edited again still carries what was typed.
        var tile = PanelLayoutRules.ValidTile(new PanelTile(
            "n", TileKind.Note, new GridRect(0, 0, 12, 11),
            new TileConfig { Note = "- one\ntwo" }));
        Assert.Equal("- one\ntwo", tile!.Config.Note);
        Assert.Equal("- one\ntwo", PanelLayoutRules.DefaultSubtitle(tile));
        // A subtitle the user set replaces the body whole, as before,
        // and the note under it is still the note.
        var renamed = tile with
        {
            Config = tile.Config with { SubtitleOverride = "Today" },
        };
        Assert.Equal("Today", PanelLayoutRules.Subtitle(renamed));
        Assert.Equal("- one\ntwo", renamed.Config.Note);
    }
}
