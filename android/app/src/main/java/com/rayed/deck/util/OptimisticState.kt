package com.rayed.deck.util

import kotlin.math.abs

/**
 * What the panel shows in the moment between a tap and the PC's next
 * honest report, pure so the races can be unit tested.
 *
 * A poll that was already in flight when the user tapped pause still
 * says "playing"; showing it would snap the icon back for up to a
 * second, which is exactly the delay this panel used to have. So a tap
 * records the value it asked for, and that value stands until the PC
 * reports it (caught up), the thing it belonged to changes (a new
 * track), the request fails, or a short grace runs out — whichever
 * comes first. The PC always wins in the end; nothing here can keep a
 * wrong icon on screen past the grace.
 */

/** How long a tapped play/pause or mute may outvote a stale report. */
const val OPTIMISTIC_TOGGLE_TIMEOUT_MS = 3_000L

/** How long a finished volume drag may outvote a stale report. */
const val OPTIMISTIC_VOLUME_TIMEOUT_MS = 3_000L

/**
 * How long a seek may outvote a stale report. A little longer than the
 * toggles: the playing app has to act on the seek and then report its
 * new timeline, and some apps are slow at the second part.
 */
const val OPTIMISTIC_SEEK_TIMEOUT_MS = 4_000L

/**
 * A reported position this close to where the seek should have landed
 * is the seek, arrived. Apps report timelines coarsely, so exact
 * equality would hold the grace for its full length almost every time.
 */
const val SEEK_CAUGHT_UP_TOLERANCE_MS = 2_500L

/**
 * Which track a report is about, or null when nothing is playing.
 * Title and artist only: the artwork id can arrive a poll late for the
 * same track, and that must not read as a track change.
 */
fun mediaIdentity(title: String?, artist: String?): String? =
    title?.let { "$it\u0000${artist.orEmpty()}" }

/**
 * A toggle the user tapped and the PC has not confirmed yet.
 * [sequence] tells taps apart, so the failure of an older tap can never
 * revert a newer one, and [identity] is what the tap belonged to (the
 * track, for play/pause; null for mute, which belongs to the PC).
 */
data class PendingToggle(
    val value: Boolean,
    val tappedAtMs: Long,
    val identity: String?,
    val sequence: Long,
)

/** One tap: always the opposite of what the user was looking at. */
fun pendingToggleAfterTap(
    displayed: Boolean,
    nowMs: Long,
    identity: String?,
    sequence: Long,
): PendingToggle = PendingToggle(!displayed, nowMs, identity, sequence)

/**
 * The pending toggle after a report, or null when it is done: the PC
 * now reports the tapped value, the track changed under it, or the
 * grace ran out. A report that still says the old value inside the
 * grace is a stale poll, not news, and changes nothing.
 */
fun reconciledPendingToggle(
    pending: PendingToggle?,
    authoritative: Boolean,
    nowMs: Long,
    identity: String?,
    timeoutMs: Long = OPTIMISTIC_TOGGLE_TIMEOUT_MS,
): PendingToggle? = when {
    pending == null -> null
    pending.identity != identity -> null
    authoritative == pending.value -> null
    nowMs - pending.tappedAtMs >= timeoutMs -> null
    else -> pending
}

/** A failed request reverts its own tap only, never a newer one. */
fun pendingToggleAfterFailure(pending: PendingToggle?, sequence: Long): PendingToggle? =
    if (pending?.sequence == sequence) null else pending

/** A volume level the finger chose and the PC has not reported yet. */
data class PendingVolume(val level: Int, val atMs: Long)

/**
 * The pending volume after a report. While the finger is down it
 * always stands — even held still past the grace, and even in the
 * moment the touch watcher reports the lift before the slider reports
 * the final level, which is where a stale poll used to slip in. After
 * the drag it stands until the PC reports that level or the grace runs
 * out (the send failed, or someone changed it on the PC).
 */
fun reconciledPendingVolume(
    pending: PendingVolume?,
    authoritativeLevel: Int,
    nowMs: Long,
    interacting: Boolean,
    timeoutMs: Long = OPTIMISTIC_VOLUME_TIMEOUT_MS,
): PendingVolume? = when {
    pending == null -> null
    interacting -> pending
    authoritativeLevel == pending.level -> null
    nowMs - pending.atMs >= timeoutMs -> null
    else -> pending
}

/** A seek the user made and the playing app has not reported yet. */
data class PendingSeek(
    val positionMs: Long,
    val atMs: Long,
    val identity: String?,
    val sequence: Long,
)

/** Where a pending seek puts the bar now, advancing while playing. */
fun pendingSeekPositionMs(
    pending: PendingSeek,
    nowMs: Long,
    isPlaying: Boolean,
    durationMs: Long,
): Long {
    val advanced = if (isPlaying) (nowMs - pending.atMs).coerceAtLeast(0L) else 0L
    return (pending.positionMs + advanced).coerceIn(0L, durationMs.coerceAtLeast(0L))
}

/**
 * The pending seek after a report, or null when it is done: the PC
 * reports a position where the seek should have landed (within
 * [SEEK_CAUGHT_UP_TOLERANCE_MS]), the track changed, or the grace ran
 * out. A stale poll still reporting the old position inside the grace
 * cannot snap the bar back.
 */
fun reconciledPendingSeek(
    pending: PendingSeek?,
    authoritativePositionMs: Long,
    nowMs: Long,
    identity: String?,
    isPlaying: Boolean,
    timeoutMs: Long = OPTIMISTIC_SEEK_TIMEOUT_MS,
): PendingSeek? = when {
    pending == null -> null
    pending.identity != identity -> null
    nowMs - pending.atMs >= timeoutMs -> null
    abs(
        authoritativePositionMs -
            pendingSeekPositionMs(pending, nowMs, isPlaying, Long.MAX_VALUE),
    ) <= SEEK_CAUGHT_UP_TOLERANCE_MS -> null
    else -> pending
}

/** A refused seek reverts its own drag only, never a newer one. */
fun pendingSeekAfterFailure(pending: PendingSeek?, sequence: Long): PendingSeek? =
    if (pending?.sequence == sequence) null else pending
