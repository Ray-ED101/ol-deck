package com.rayed.deck.util

import kotlin.math.abs
import kotlin.math.ceil
import kotlin.math.floor

/**
 * The mixer's paging and fader-gesture rules, pure (v0.7.2, channel
 * widths reworked for the next update).
 *
 * The v0.7.1 mixer scrolled sideways through its faders, and that
 * one sideways gesture fought two others: a fader under the finger
 * changed volume while the list was being scrolled, and the panel's
 * page swipe claimed drags that started in the card. The redesign
 * removes sideways scrolling from the fader area altogether:
 *
 * - Master is pinned at the left, always visible, never paged away.
 * - App channels are shown one whole page at a time, and the only
 *   way to the rest is a dedicated button strip under the faders
 *   (previous / "1 of 3" / next). Buttons are taps in their own
 *   strip, so moving between app pages can neither move a fader nor
 *   be claimed by the panel pager, and the whole card holds the
 *   panel pager still while a finger is anywhere on it.
 * - A fader takes only a vertical drag (or a tap): see
 *   [faderGesture].
 *
 * The first paging version gave every channel one fixed width grown
 * with the tile's content scale and showed however many whole ones
 * fitted beside Master. At the phone this was sized on that meant
 * three app sliders a page at the minimum tile and at many sizes
 * narrower or taller than the default — with the room that was not
 * quite a fourth fixed channel standing empty at the card's edge —
 * and a tall narrow tile could fall to two because its scale had
 * grown the channels. [mixerChannels] shares the room instead.
 */

/** One page of app channels: which, of how many, and its slice. */
data class MixerPage(
    val page: Int,
    val pageCount: Int,
    val start: Int,
    val endExclusive: Int,
) {
    val canPrevious: Boolean get() = page > 0
    val canNext: Boolean get() = page < pageCount - 1
}

/** App sliders a page holds wherever one can stay usable (below). */
const val MIXER_APPS_PER_PAGE = 4

/**
 * The narrowest channel worth drawing, dp: the 32dp mute switch
 * with a little room either side, the fader's 20dp thumb and its
 * touch strip, a whole "100%", and a name that ellipsises rather
 * than clips. A page gives a channel up before it goes under this.
 */
const val MIXER_MIN_CHANNEL_DP = 36f

/** Between two app channels, dp. */
const val MIXER_CHANNEL_GAP_DP = 4f

/** Either side of the 1dp rule that sets Master apart, dp. */
const val MIXER_DIVIDER_SPACE_DP = 6f

/** How the measured room divides: apps a page, and every channel. */
data class MixerChannels(
    val appsPerPage: Int,
    /** Master and each app alike, dp. */
    val channelWidth: Float,
)

/**
 * The width a channel would like, dp: the shipped 58dp grown a
 * little with the tile's content scale, so a tile given a page does
 * not keep default-sized faders. A preference, never a promise —
 * [mixerChannels] is what the room really allows.
 */
fun mixerPreferredChannel(scale: Float): Float =
    58f * scale.coerceAtMost(1.6f)

/**
 * Master and the app channels sharing [available] dp — the card's
 * whole inner width, divider included — equally.
 *
 * Four app sliders a page is the mixer's shape, so four is the
 * floor wherever each channel can stay at least
 * [MIXER_MIN_CHANNEL_DP] wide: Master gives room up with the rest
 * rather than keeping a fixed width and starving the page, and no
 * slack stands empty at the card's edge. A tile with room to spare
 * shows more, but only as many as fit at the [preferred] width, so
 * growing a tile widens its faders first and adds one only when a
 * whole comfortable channel really fits — never a page of thin ones
 * because the arithmetic allowed it. Room too narrow for four
 * usable channels (a much smaller phone than the minimum tile was
 * sized on) shows fewer whole ones instead of clipping a mute
 * switch, and degenerate room still answers one channel rather
 * than an empty mixer.
 *
 * The width is the page's capacity, not its contents: a last page
 * of two apps, or a mixer with one app on the PC, keeps the same
 * channels as a full page instead of stretching to fill the card.
 */
fun mixerChannels(available: Float, preferred: Float): MixerChannels {
    val divider = MIXER_DIVIDER_SPACE_DP * 2f + 1f
    fun width(apps: Int): Float =
        (available - divider - (apps - 1) * MIXER_CHANNEL_GAP_DP) / (apps + 1)
    // Master, the divider, the apps and the gaps between them at
    // the preferred width, solved for the apps.
    val comfortable = if (preferred <= 0f) {
        1
    } else {
        floor(
            (available - divider - preferred + MIXER_CHANNEL_GAP_DP) /
                (preferred + MIXER_CHANNEL_GAP_DP),
        ).toInt()
    }
    var apps = maxOf(MIXER_APPS_PER_PAGE, comfortable)
    while (apps > 1 && width(apps) < MIXER_MIN_CHANNEL_DP) apps--
    return MixerChannels(apps, width(apps).coerceAtLeast(0f))
}

/**
 * The page to show for [total] apps at [perPage] a page, holding a
 * remembered [requested] page to the pages that still exist: apps
 * closing under a later page land on the last real page, never a
 * blank one, and no apps is one empty page with nowhere to go.
 */
fun mixerPage(total: Int, perPage: Int, requested: Int): MixerPage {
    val safeTotal = total.coerceAtLeast(0)
    val safePerPage = perPage.coerceAtLeast(1)
    val pageCount = maxOf(1, ceil(safeTotal.toDouble() / safePerPage).toInt())
    val page = requested.coerceIn(0, pageCount - 1)
    val start = page * safePerPage
    return MixerPage(
        page = page,
        pageCount = pageCount,
        start = start,
        endExclusive = minOf(safeTotal, start + safePerPage),
    )
}

/** What a finger on a vertical fader has turned out to be doing. */
enum class FaderGesture {
    /** Still inside touch slop: a tap if it lifts, undecided if not. */
    UNDECIDED,

    /** Vertical enough: the fader owns it until the finger lifts. */
    FADER,

    /**
     * Sideways: nobody owns it. The fader does not move, there is no
     * sideways scroll in the fader area to take it, and the card is
     * already holding the panel pager still, so it ends where it
     * started instead of becoming a page swipe.
     */
    IGNORED,
}

/**
 * A fader touch judged by how far it has moved from where it landed.
 * Inside [slop] it is undecided (a tap on lift sets the level, as
 * the sliders always have). Past slop the dominant axis decides
 * once: vertical (ties included, a fader is the thing touched) is a
 * fader drag, sideways is ignored whole, so a sideways brush across
 * the channels can never change a volume on its way.
 */
fun faderGesture(dx: Float, dy: Float, slop: Float): FaderGesture = when {
    abs(dx) <= slop && abs(dy) <= slop -> FaderGesture.UNDECIDED
    abs(dy) >= abs(dx) -> FaderGesture.FADER
    else -> FaderGesture.IGNORED
}

/**
 * Horizontal mixers and the brightness mixer (v0.7.8), on the same
 * rules as the vertical app mixer: whole sliders only, a dedicated
 * button strip for the rest, no scrolling in the slider area, and
 * the card holding the panel pager still while a finger is on it.
 * A horizontal page holds as many whole rows as its measured height
 * really fits — Master pinned first where there is one, the paging
 * strip reserved only when the rest cannot all fit — so a minimum
 * tile pages through usable rows instead of clipping four thin ones,
 * and a tall tile shows its four and more.
 */

/**
 * One horizontal mixer row, dp. The vertical channels the user
 * called perfect sit on a 40..62dp pitch (a 36..58dp channel plus
 * its 4dp gap); horizontal rows used to pack onto 36dp, so tracks
 * crowded each other and a finger covered two. A 38dp touch row
 * with a 14dp gap is a 52dp pitch, inside that same range: a page
 * holds fewer whole rows and pages sooner, never cramped ones.
 * App volume and the brightness mixer share these constants; single
 * volume/brightness sliders keep their own 48dp strip (30dp only
 * where a short tile would otherwise lose its selector chip).
 */
const val MIXER_ROW_DP = 38f

/** Between two horizontal rows, dp. */
const val MIXER_ROW_GAP_DP = 14f

/** The paging strip and the room over it, dp. */
const val MIXER_PAGING_DP = 37f

/**
 * Rows of [total] a horizontal page holds in [available] dp, under
 * [pinned] rows that never page away (the app mixer's Master; the
 * brightness mixer has none). Everything that fits whole is shown
 * with no strip; otherwise the strip's room is reserved first and
 * the page holds what is left, at least one row rather than an empty
 * mixer in degenerate room.
 */
fun mixerRowsPerPage(total: Int, available: Float, pinned: Int): Int {
    val safeTotal = total.coerceAtLeast(0)
    if (safeTotal == 0) return 1
    fun rowsIn(room: Float): Int {
        val pinnedRoom = pinned.coerceAtLeast(0) * (MIXER_ROW_DP + MIXER_ROW_GAP_DP)
        val left = room - pinnedRoom
        if (left < MIXER_ROW_DP) return 0
        return (1 + ((left - MIXER_ROW_DP) / (MIXER_ROW_DP + MIXER_ROW_GAP_DP)).toInt())
            .coerceAtLeast(0)
    }
    if (rowsIn(available) >= safeTotal) return safeTotal
    return rowsIn(available - MIXER_PAGING_DP).coerceIn(1, safeTotal)
}

/**
 * The brightness mixer's vertical channels: no Master and no
 * divider, so the whole inner width is the displays'. Four a page
 * is the floor wherever a channel can stay usable, more only where
 * a whole comfortable channel fits, fewer rather than clipped in
 * room too narrow — [mixerChannels]' shape, without the pinned
 * channel. The width is the page's capacity, not its contents.
 */
fun displayChannels(available: Float, preferred: Float): MixerChannels {
    fun width(count: Int): Float =
        (available - (count - 1) * MIXER_CHANNEL_GAP_DP) / count
    val comfortable = if (preferred <= 0f) {
        1
    } else {
        floor((available + MIXER_CHANNEL_GAP_DP) / (preferred + MIXER_CHANNEL_GAP_DP))
            .toInt()
    }
    var count = maxOf(MIXER_APPS_PER_PAGE, comfortable)
    while (count > 1 && width(count) < MIXER_MIN_CHANNEL_DP) count--
    return MixerChannels(count, width(count).coerceAtLeast(0f))
}
