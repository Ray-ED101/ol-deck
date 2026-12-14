package com.rayed.deck.util

/** What can stay hot long enough to be worth saying so. */
enum class SustainedAlert { CPU, MEMORY }

const val SUSTAINED_ALERT_PERCENT = 90.0
const val SUSTAINED_CLEAR_PERCENT = 85.0
const val SUSTAINED_ALERT_AFTER_MS = 30_000L

/** How long a raised alert stays before it dismisses itself. */
const val SUSTAINED_ALERT_SHOW_MS = 10_000L

/**
 * The sustained-load banner's rules, as pure state over an injected
 * monotonic clock. CPU and memory are tracked separately: each must sit
 * at or above the chosen level (90% unless
 * settings changed it) continuously for thirty seconds before it says
 * anything, so a spike, a compile burst or one hot poll never raises
 * the banner, and dipping under 90% before the thirty seconds starts
 * that clock again.
 *
 * Once raised, an alert has hysteresis: its episode lasts until its
 * level falls below 85%, so hovering around 90% cannot flap it. The
 * banner itself is shorter than the episode: each metric shows for
 * ten seconds from its own raising, then dismisses itself exactly as
 * a tap on Dismiss would, and only a fresh thirty hot seconds after
 * the clear can raise it again. A metric joining later is its own
 * episode, with its own ten seconds, whether the first banner is
 * still up, dismissed or expired; the same episode never reappears.
 *
 * [drainNewlyRaised] names the episodes that began since it was last
 * drained, so the UI can sound once per new episode and never per
 * poll. Making the sound is not this class's business.
 */
class SustainedAlertTracker(
    alertPercent: Double? = SUSTAINED_ALERT_PERCENT,
    private val afterMs: Long = SUSTAINED_ALERT_AFTER_MS,
) {
    // Null is Off: no level raises anything. The clearing level is
    // always five points under the raising one, the shipped 90/85
    // hysteresis at every threshold settings offers.
    private var alertPercent: Double? = alertPercent
    private val clearPercent: Double
        get() = (alertPercent ?: SUSTAINED_ALERT_PERCENT) -
            (SUSTAINED_ALERT_PERCENT - SUSTAINED_CLEAR_PERCENT)

    /**
     * Applies a new threshold from settings, null for Off. Everything
     * is forgotten first: seconds counted hot at one level were not
     * observed hot at another, and Off clears a banner already showing.
     */
    fun setThreshold(percent: Double?) {
        alertPercent = percent
        reset()
    }

    private class Level {
        var hotSinceMs: Long? = null
        var raised: Boolean = false
        var dismissed: Boolean = false

        /** When this episode raised, which its ten seconds run from. */
        var raisedAtMs: Long? = null
    }

    private val newlyRaised = mutableListOf<SustainedAlert>()

    private val levels = SustainedAlert.entries.associateWith { Level() }

    /** Feeds one poll and returns the alerts that should be on screen. */
    fun update(nowMs: Long, cpuPercent: Double, memoryPercent: Double): List<SustainedAlert> {
        if (alertPercent == null) return emptyList()
        advance(SustainedAlert.CPU, nowMs, cpuPercent)
        advance(SustainedAlert.MEMORY, nowMs, memoryPercent)
        expire(nowMs)
        return visible()
    }

    /**
     * The episodes that began since the last drain, CPU first within a
     * poll, forgotten as they are handed over. Two metrics raising in
     * one poll are one list, so the UI sounds once, not twice.
     */
    fun drainNewlyRaised(): List<SustainedAlert> {
        val drained = newlyRaised.toList()
        newlyRaised.clear()
        return drained
    }

    /**
     * Dismisses every showing alert whose ten seconds are up at
     * [nowMs] and returns what still shows. The UI calls this on its
     * timer as well as through [update], so a delayed poll cannot
     * keep a banner up past its ten seconds.
     */
    fun expire(nowMs: Long): List<SustainedAlert> {
        levels.values.forEach { level ->
            val raisedAt = level.raisedAtMs
            if (level.raised && !level.dismissed && raisedAt != null &&
                nowMs - raisedAt >= SUSTAINED_ALERT_SHOW_MS
            ) {
                level.dismissed = true
            }
        }
        return visible()
    }

    /**
     * When the next showing alert dismisses itself, or null while
     * none shows. Stable across polls of the same episodes, so a UI
     * timer keyed on it never restarts because a poll arrived.
     */
    fun nextAutoDismissAtMs(): Long? = levels.values
        .filter { it.raised && !it.dismissed }
        .mapNotNull { it.raisedAtMs?.plus(SUSTAINED_ALERT_SHOW_MS) }
        .minOrNull()

    /** The alerts on screen right now, CPU first. */
    fun visible(): List<SustainedAlert> =
        SustainedAlert.entries.filter { alert ->
            val level = levels.getValue(alert)
            level.raised && !level.dismissed
        }

    /** Hides [alerts] until each one's level clears below the hysteresis. */
    fun dismiss(alerts: Collection<SustainedAlert>) {
        alerts.forEach { alert ->
            val level = levels.getValue(alert)
            if (level.raised) level.dismissed = true
        }
    }

    /**
     * Forgets everything, for a PC that stopped answering: a gap in the
     * polls is not thirty continuous hot seconds anyone observed.
     */
    fun reset() {
        levels.values.forEach { level ->
            level.hotSinceMs = null
            level.raised = false
            level.dismissed = false
            level.raisedAtMs = null
        }
        newlyRaised.clear()
    }

    private fun advance(alert: SustainedAlert, nowMs: Long, percent: Double) {
        val level = levels.getValue(alert)
        val value = if (percent.isFinite()) percent else 0.0
        when {
            value < clearPercent -> {
                level.hotSinceMs = null
                level.raised = false
                level.dismissed = false
                level.raisedAtMs = null
            }
            value >= (alertPercent ?: SUSTAINED_ALERT_PERCENT) -> {
                val since = level.hotSinceMs
                if (since == null || nowMs < since) {
                    level.hotSinceMs = nowMs
                } else if (nowMs - since >= afterMs && !level.raised) {
                    level.raised = true
                    level.raisedAtMs = nowMs
                    newlyRaised += alert
                }
            }
            else -> {
                // Between clearing and hot: a raised alert holds (the
                // hysteresis), but an unraised clock was not continuous.
                if (!level.raised) level.hotSinceMs = null
            }
        }
    }
}

/** "CPU at 90% or more for 30 seconds", at the chosen level, naming both. */
fun sustainedAlertText(
    alerts: List<SustainedAlert>,
    percent: Double = SUSTAINED_ALERT_PERCENT,
): String {
    val names = alerts.map { if (it == SustainedAlert.CPU) "CPU" else "Memory" }
    return "${names.joinToString(" and ")} at ${percent.toInt()}% or more for 30 seconds"
}
