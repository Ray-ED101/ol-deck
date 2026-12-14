namespace RayedDeck.Core;

/// <summary>One line of a note as it is shown: a bullet with its marker
/// taken off, or an ordinary line exactly as written.</summary>
public sealed record NoteLine(bool IsBullet, string Text);

/// <summary>
/// A note's lines, the phone's rule mirrored exactly so the PC preview
/// and the panel can never disagree about what a note says. The raw
/// text splits on newlines; a line beginning with exactly "- " is a
/// bullet whose text is the rest of the line, and every other line is
/// ordinary and unchanged — blank lines stay blank, and "-x", a lone
/// "-" or a dash after a space are words, not markers. Display only:
/// the stored note is never rewritten, so the "- " the user typed is
/// still there when they edit it again.
/// </summary>
public static class NoteText
{
    public static IReadOnlyList<NoteLine> Parse(string raw) =>
        raw.Split('\n')
            .Select(line => line.StartsWith("- ", StringComparison.Ordinal)
                ? new NoteLine(true, line[2..])
                : new NoteLine(false, line))
            .ToList();
}
