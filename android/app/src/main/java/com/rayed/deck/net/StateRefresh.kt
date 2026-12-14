package com.rayed.deck.net

/**
 * When state is fetched, and how overlapping wishes to fetch it are
 * kept to one request at a time.
 *
 * The panel polls on a steady period, and a successful tap also asks
 * for state at once (plus one short follow-up, for a PC that needs a
 * moment to report a media change). Those wishes overlap freely; this
 * gate is what stops them becoming a storm: at most one fetch runs,
 * and everything asked for while it runs collapses into exactly one
 * more fetch after it, because a second queued copy would only ask
 * the same question again.
 *
 * Not thread-safe by design, like [VolumeCoalescer]: the UI asks and
 * completes on the main thread, and only the blocking HTTP call runs
 * elsewhere.
 */
class StateRefreshGate {

    private var inFlight = false
    private var queued = false

    /**
     * True when the caller should run the fetch loop now; false when a
     * fetch is already running and this wish is the one queued behind
     * it, however many wishes arrive.
     */
    fun request(): Boolean {
        if (inFlight) {
            queued = true
            return false
        }
        inFlight = true
        return true
    }

    /** One fetch finished: true to fetch once more, false to stop. */
    fun complete(): Boolean {
        if (queued) {
            queued = false
            return true
        }
        inFlight = false
        return false
    }

    /** The loop ended some other way (cancelled); nothing is running. */
    fun abandon() {
        inFlight = false
        queued = false
    }
}

/** The steady polling period: about once a second, battery-sensible. */
const val STATE_POLL_PERIOD_MS = 1_000L

/**
 * The one follow-up fetch after a successful action. The immediate
 * fetch can still beat the playing app's own report of a pause or a
 * new track; this catches that without polling hard forever.
 */
const val ACTION_FOLLOW_UP_MS = 400L

/**
 * How long to wait before the next poll tick, so ticks start one
 * period apart instead of a request plus a period apart — the old
 * loop polled every second *and* a request, which is part of why a
 * tap could wait well over a second to show. A tick that overran its
 * period waits nothing; the gate still keeps it to one fetch.
 */
fun pollDelayMs(
    tickStartedAtMs: Long,
    nowMs: Long,
    periodMs: Long = STATE_POLL_PERIOD_MS,
): Long = (periodMs - (nowMs - tickStartedAtMs)).coerceAtLeast(0L)
