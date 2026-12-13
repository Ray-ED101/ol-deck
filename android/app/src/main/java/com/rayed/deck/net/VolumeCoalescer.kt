package com.rayed.deck.net

/**
 * Coalesces live volume-drag values into at most one request in flight.
 *
 * [offer] returns the level to send now, or null when a request is already
 * running and this level has been remembered as the newest pending one
 * (replacing any older pending level, so stale values are never sent).
 * [complete] is called when the running request finishes and returns the
 * pending level to send next, so the value the finger ended on is always
 * the last one sent and responses can never arrive out of order: there is
 * only ever one request at a time.
 *
 * Not thread-safe by design: the UI offers levels and completes requests on
 * the main thread, and only the blocking HTTP call runs elsewhere.
 */
class VolumeCoalescer {

    private var inFlight: Int? = null
    private var pending: Int? = null

    fun offer(level: Int): Int? {
        val clamped = level.coerceIn(0, 100)
        val running = inFlight
        if (running == null) {
            inFlight = clamped
            return clamped
        }
        // Dragging back to the level already being sent needs no follow-up.
        pending = clamped.takeIf { it != running }
        return null
    }

    /** Marks [sent] finished and returns the next level to send, if any. */
    fun complete(sent: Int): Int? {
        check(inFlight == sent) { "completed $sent but $inFlight was in flight" }
        val next = pending
        pending = null
        inFlight = next
        return next
    }
}
