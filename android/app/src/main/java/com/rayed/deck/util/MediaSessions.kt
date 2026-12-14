package com.rayed.deck.util

import com.rayed.deck.model.MediaSelectionMode
import com.rayed.deck.model.MediaSessionState
import com.rayed.deck.model.MediaSessionsState

/**
 * When the now-playing card offers a choice of media source, and how
 * the picker marks what the PC reported. Pure, so the one-session card
 * can be proved identical to the card an older agent gets, and a
 * pinned session can never be marked like one Auto merely landed on.
 */

/**
 * How many sources the switch in the card's header should say, or
 * null for no switch at all. One session is no choice, and no report
 * (an older agent) is not a choice either; both leave the card
 * exactly as it was.
 */
fun mediaSwitchCount(mediaSessions: MediaSessionsState?): Int? =
    mediaSessions?.sessions?.size?.takeIf { it >= 2 }

/** Auto carries the check exactly while the PC says the mode is Auto. */
fun isMediaAutoChecked(mediaSessions: MediaSessionsState): Boolean =
    mediaSessions.mode == MediaSelectionMode.AUTO

/** What one session row is, beside playing or paused. */
enum class MediaSessionMark {
    /** Neither shown nor chosen. */
    NONE,

    /** The session Auto is showing; Auto keeps the check, not this row. */
    SHOWING,

    /** The session the user pinned; this row carries the check. */
    PINNED,
}

fun mediaSessionMark(
    mediaSessions: MediaSessionsState,
    session: MediaSessionState,
): MediaSessionMark = when {
    session.id != mediaSessions.selectedId -> MediaSessionMark.NONE
    mediaSessions.mode == MediaSelectionMode.PINNED -> MediaSessionMark.PINNED
    else -> MediaSessionMark.SHOWING
}

/**
 * What a session is playing, in one line. An app that reports no title
 * or artist says so rather than leaving a row that looks broken.
 */
fun mediaSessionSubtitle(session: MediaSessionState): String =
    listOfNotNull(session.title, session.artist)
        .joinToString(" \u00b7 ")
        .ifEmpty { "No title reported" }
