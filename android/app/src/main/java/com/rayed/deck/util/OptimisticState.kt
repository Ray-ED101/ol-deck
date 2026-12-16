package com.rayed.deck.util

import com.rayed.deck.model.AppAudioState
import com.rayed.deck.model.DisplayState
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

/**
 * What one app audio session's finger asked for and the PC has not
 * reported yet, a level and a mute held apart: a drag must never
 * keep a stale mute alive, or a mute tap a stale level. The panel
 * owns one map of these by opaque session id, which is what makes
 * duplicate mixer cards one mixer — every card shows the same
 * pending level in the same frame, and no card has a private copy
 * a poll could snap back on its own.
 */
data class PendingAppAudio(
    val level: PendingVolume? = null,
    val muted: PendingToggle? = null,
)

/** A level the finger chose, recorded before anything is sent. */
fun pendingAppAudioWithLevel(
    pending: Map<String, PendingAppAudio>,
    sessionId: String,
    level: Int,
    nowMs: Long,
): Map<String, PendingAppAudio> = pending +
    (sessionId to (pending[sessionId] ?: PendingAppAudio()).copy(
        level = PendingVolume(level.coerceIn(0, 100), nowMs),
    ))

/** One mute tap: always the opposite of what the user was looking at. */
fun pendingAppAudioWithMuteTap(
    pending: Map<String, PendingAppAudio>,
    sessionId: String,
    displayedMuted: Boolean,
    nowMs: Long,
    sequence: Long,
): Map<String, PendingAppAudio> = pending +
    (sessionId to (pending[sessionId] ?: PendingAppAudio()).copy(
        muted = pendingToggleAfterTap(displayedMuted, nowMs, sessionId, sequence),
    ))

/**
 * The pending app audio after a report. A session the PC no longer
 * lists takes its pending change with it — a slider for an app that
 * ended is never kept alive here — and an absent or unavailable
 * mixer clears the map whole. What remains follows the master
 * volume's rules session by session: a level under a finger always
 * stands, then stands until the PC reports it or the grace runs
 * out; a mute stands until the PC reports it or its grace does.
 */
fun reconciledPendingAppAudio(
    pending: Map<String, PendingAppAudio>,
    audio: AppAudioState?,
    nowMs: Long,
    interactingIds: Set<String>,
): Map<String, PendingAppAudio> {
    if (audio == null || !audio.available) return emptyMap()
    val sessions = audio.sessions.associateBy { it.id }
    return pending.mapNotNull { (id, change) ->
        val session = sessions[id] ?: return@mapNotNull null
        val kept = PendingAppAudio(
            level = reconciledPendingVolume(
                change.level,
                session.level,
                nowMs,
                interacting = id in interactingIds,
            ),
            muted = reconciledPendingToggle(change.muted, session.muted, nowMs, id),
        )
        if (kept.level == null && kept.muted == null) null else id to kept
    }.toMap()
}

/**
 * The pending app audio with every grace that has run out dropped,
 * for the panel's timer when no poll has landed to do it. A level
 * still under a finger is never expired, however long it is held.
 */
fun expiredPendingAppAudio(
    pending: Map<String, PendingAppAudio>,
    nowMs: Long,
    interactingIds: Set<String>,
): Map<String, PendingAppAudio> = pending.mapNotNull { (id, change) ->
    val kept = PendingAppAudio(
        level = change.level?.takeIf {
            id in interactingIds || nowMs - it.atMs < OPTIMISTIC_VOLUME_TIMEOUT_MS
        },
        muted = change.muted?.takeIf {
            nowMs - it.tappedAtMs < OPTIMISTIC_TOGGLE_TIMEOUT_MS
        },
    )
    if (kept.level == null && kept.muted == null) null else id to kept
}.toMap()

/** A refused mute reverts its own tap only, never a newer one or a drag. */
fun pendingAppAudioAfterMuteFailure(
    pending: Map<String, PendingAppAudio>,
    sessionId: String,
    sequence: Long,
): Map<String, PendingAppAudio> {
    val change = pending[sessionId] ?: return pending
    val kept = change.copy(muted = pendingToggleAfterFailure(change.muted, sequence))
    return if (kept.level == null && kept.muted == null) {
        pending - sessionId
    } else {
        pending + (sessionId to kept)
    }
}

/**
 * One mixer report as every card should show it: a change still
 * inside its grace outvotes the stale field it changed, session by
 * session, and nothing else — a name, an active mark, the device —
 * is touched.
 */
fun shownAppAudio(
    audio: AppAudioState?,
    pending: Map<String, PendingAppAudio>,
): AppAudioState? {
    if (audio == null || pending.isEmpty()) return audio
    return audio.copy(
        sessions = audio.sessions.map { session ->
            val change = pending[session.id] ?: return@map session
            session.copy(
                level = change.level?.level ?: session.level,
                muted = change.muted?.value ?: session.muted,
            )
        },
    )
}

/**
 * A toggle state the PC itself read back in its answer — an app now
 * running or closed, a control now on or off — held only until a
 * state report agrees with it or a short grace runs out. This is not
 * an optimistic guess: nothing here is recorded before the PC
 * answers. It exists so a poll that was already in flight when the
 * tap landed cannot snap a tile back to what it was for a second;
 * the report after that, which the panel asks for at once, is the
 * truth either way, and the grace ends it even if no report lands.
 */
data class ConfirmedToggle(val value: Boolean, val atMs: Long)

/**
 * The readbacks after a report. One whose id the report no longer
 * carries, one the report now agrees with, and one past its grace
 * are all done; a report that still says the old value, or cannot
 * read the state at all (null), leaves a fresh readback standing.
 */
fun reconciledConfirmedToggles(
    readbacks: Map<String, ConfirmedToggle>,
    reported: Map<String, Boolean?>,
    nowMs: Long,
    timeoutMs: Long = OPTIMISTIC_TOGGLE_TIMEOUT_MS,
): Map<String, ConfirmedToggle> = readbacks.filter { (id, readback) ->
    id in reported &&
        reported[id] != readback.value &&
        nowMs - readback.atMs < timeoutMs
}

/** The readbacks whose grace has run out dropped, for the panel's timer. */
fun expiredConfirmedToggles(
    readbacks: Map<String, ConfirmedToggle>,
    nowMs: Long,
    timeoutMs: Long = OPTIMISTIC_TOGGLE_TIMEOUT_MS,
): Map<String, ConfirmedToggle> = readbacks.filter { (_, readback) ->
    nowMs - readback.atMs < timeoutMs
}

/**
 * Display brightness on the master volume's terms (v0.7.7), one map
 * by opaque display id for the whole panel: duplicate tiles for one
 * display are one slider, a tile for another display is untouched,
 * and the display selector can never carry one screen's level onto
 * another. A level is a [PendingVolume] in shape — a chosen percent
 * and when — so it reconciles by exactly the volume rules.
 */

/** A brightness level the finger chose, recorded before anything is sent. */
fun pendingBrightnessWithLevel(
    pending: Map<String, PendingVolume>,
    displayId: String,
    level: Int,
    nowMs: Long,
): Map<String, PendingVolume> = pending +
    (displayId to PendingVolume(level.coerceIn(0, 100), nowMs))

/**
 * The pending brightness after a report. A display the PC no longer
 * lists, or one whose brightness it can no longer read, takes its
 * pending level with it; what remains follows the volume rules
 * display by display — a level under a finger always stands, then
 * stands until the PC reports it or the grace runs out, so a change
 * made on the PC or the monitor shows as soon as the grace is over
 * and at once when no drag is in the way.
 */
fun reconciledPendingBrightness(
    pending: Map<String, PendingVolume>,
    displays: List<DisplayState>?,
    nowMs: Long,
    interactingIds: Set<String>,
): Map<String, PendingVolume> {
    if (displays == null) return emptyMap()
    val reported = displays.associateBy { it.id }
    return pending.mapNotNull { (id, level) ->
        val brightness = reported[id]?.brightness ?: return@mapNotNull null
        reconciledPendingVolume(
            level,
            brightness,
            nowMs,
            interacting = id in interactingIds,
        )?.let { id to it }
    }.toMap()
}

/** The pending brightness with every grace run out dropped, fingers aside. */
fun expiredPendingBrightness(
    pending: Map<String, PendingVolume>,
    nowMs: Long,
    interactingIds: Set<String>,
): Map<String, PendingVolume> = pending.filter { (id, level) ->
    id in interactingIds || nowMs - level.atMs < OPTIMISTIC_VOLUME_TIMEOUT_MS
}

/**
 * The PC's readback for a sent brightness level. It wins — a monitor
 * with coarse steps may land beside what was asked — but only over
 * the level that was sent: a finger that has already moved on keeps
 * its newer level, whose own send is queued behind this one.
 */
fun pendingBrightnessAfterReadback(
    pending: Map<String, PendingVolume>,
    displayId: String,
    sentLevel: Int,
    readbackLevel: Int,
    nowMs: Long,
): Map<String, PendingVolume> =
    if (pending[displayId]?.level == sentLevel) {
        pending + (displayId to PendingVolume(readbackLevel.coerceIn(0, 100), nowMs))
    } else {
        pending
    }

/**
 * A refused brightness send reverts its own level only, never a newer
 * one the finger has chosen since; the tile then shows the PC's last
 * report again rather than a level nothing took.
 */
fun pendingBrightnessAfterFailure(
    pending: Map<String, PendingVolume>,
    displayId: String,
    sentLevel: Int,
): Map<String, PendingVolume> =
    if (pending[displayId]?.level == sentLevel) pending - displayId else pending

/**
 * One display report as every brightness tile should show it: a level
 * still inside its grace outvotes the stale brightness it changed,
 * display by display, and nothing else is touched.
 */
fun shownDisplays(
    displays: List<DisplayState>?,
    pending: Map<String, PendingVolume>,
): List<DisplayState>? {
    if (displays == null || pending.isEmpty()) return displays
    return displays.map { display ->
        val level = pending[display.id] ?: return@map display
        if (display.brightness == null) display else display.copy(brightness = level.level)
    }
}
