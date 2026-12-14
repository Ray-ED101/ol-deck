package com.rayed.deck.util

/**
 * A note tile's text, read line by line for drawing.
 *
 * The rule is the one the user asked for and nothing wider: a line
 * beginning exactly "- " is a bullet, and every other line is the
 * line as written. The raw text is never rewritten — storage, the
 * synced document and both editors keep the "- " the user typed, and
 * only the drawing trades it for a real bullet — so an older phone
 * or agent shows the same note with its dashes rather than losing a
 * word of it. The C# editor parses by exactly this rule.
 */
sealed interface NoteLine {
    /** A line that began "- "; [text] is what followed the marker. */
    data class Bullet(val text: String) : NoteLine

    /** Any other line, blank ones included, exactly as written. */
    data class Ordinary(val text: String) : NoteLine
}

/**
 * [raw] split on newlines: a line beginning exactly "- " is a
 * [NoteLine.Bullet] of the rest of the line, and anything else —
 * "-x", a bare "-", a dash after spaces, a blank line — is an
 * [NoteLine.Ordinary] line unchanged. Blank lines are kept, so the
 * spacing the user typed is the spacing the tile shows.
 */
fun noteLines(raw: String): List<NoteLine> = raw.split('\n').map { line ->
    if (line.startsWith("- ")) {
        NoteLine.Bullet(line.drop(2))
    } else {
        NoteLine.Ordinary(line)
    }
}
