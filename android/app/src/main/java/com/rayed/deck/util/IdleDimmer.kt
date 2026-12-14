package com.rayed.deck.util

/** How long the panel sits untouched before it dims, until settings say otherwise. */
const val IDLE_DIM_TIMEOUT_MS = 5L * 60L * 1_000L

/**
 * A touch, in platform-free terms, so the idle rules can be unit tested
 * without Android. The activity maps MotionEvent actions onto these.
 */
enum class IdleTouch { DOWN, POINTER_DOWN, MOVE, POINTER_UP, UP, CANCEL }

/**
 * Idle dimming for the always-on panel, as pure state over an injected
 * monotonic clock (the UI passes SystemClock.uptimeMillis).
 *
 * The panel dims after the chosen timeout without a touch (five minutes
 * unless settings change it, or never when dimming is off), but never
 * while a finger is down and never while a dialog is open: an open
 * dialog holds the timer at zero, so the full timeout runs again from
 * the moment it closes. Polling is not this class's business and carries
 * on while dimmed.
 *
 * The waking touch is swallowed whole. [onTouch] returns true for the
 * touch that wakes the panel and for every move and lift of that same
 * gesture, so a tap, swipe or slider drag on a dimmed panel only wakes
 * it and can never trigger the control underneath. That is why the UI
 * feeds this from the activity's dispatchTouchEvent, before Compose sees
 * anything, rather than from an overlay: the volume slider deliberately
 * accepts already-consumed downs (see VolumeSlider.kt), so an overlay
 * consuming the touch in Compose could not promise the slider stays put.
 */
class IdleDimmer(
    startedAtMs: Long,
    timeoutMs: Long? = IDLE_DIM_TIMEOUT_MS,
) {

    var isDimmed: Boolean = false
        private set

    private var timeoutMs: Long? = timeoutMs?.takeIf { it > 0L }
    private var lastInteractionAtMs: Long = startedAtMs
    private var touchInProgress: Boolean = false

    /** True while the gesture that woke the panel is still being swallowed. */
    private var swallowingGesture: Boolean = false

    /**
     * Applies a new timeout from settings, null for off. The panel wakes
     * and the full new timeout runs from now, so shortening it can never
     * dim the panel under the person who just changed it, and turning it
     * off never dims at all.
     */
    fun setTimeout(timeoutMs: Long?, nowMs: Long) {
        this.timeoutMs = timeoutMs?.takeIf { it > 0L }
        lastInteractionAtMs = nowMs
        isDimmed = false
    }

    /**
     * Records a touch at [nowMs] and returns whether it must be consumed
     * instead of reaching the panel. Any touch that does reach the panel
     * — tap, swipe or slider drag — resets the timer.
     */
    fun onTouch(touch: IdleTouch, nowMs: Long): Boolean {
        lastInteractionAtMs = nowMs
        when (touch) {
            IdleTouch.DOWN, IdleTouch.POINTER_DOWN -> touchInProgress = true
            IdleTouch.UP, IdleTouch.CANCEL -> touchInProgress = false
            IdleTouch.MOVE, IdleTouch.POINTER_UP -> Unit
        }
        if (swallowingGesture) {
            if (touch == IdleTouch.UP || touch == IdleTouch.CANCEL) {
                swallowingGesture = false
            }
            return true
        }
        if (isDimmed) {
            isDimmed = false
            // Swallow the rest of this gesture too, unless the waking
            // touch is already its end (a stray lift, say).
            swallowingGesture = touch != IdleTouch.UP && touch != IdleTouch.CANCEL
            return true
        }
        return false
    }

    /**
     * Advances the timer to [nowMs] and returns whether the panel should
     * be dimmed now. The UI calls this about once a second; [dialogOpen]
     * postpones dimming for as long as settings or a confirmation is on
     * screen, and dimming turned off never dims.
     */
    fun update(nowMs: Long, dialogOpen: Boolean): Boolean {
        val timeout = timeoutMs
        if (dialogOpen || timeout == null) {
            lastInteractionAtMs = nowMs
            isDimmed = false
            return false
        }
        if (!isDimmed && !touchInProgress && nowMs - lastInteractionAtMs >= timeout) {
            isDimmed = true
        }
        return isDimmed
    }
}
