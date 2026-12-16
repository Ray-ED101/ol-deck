package com.rayed.deck.util

import com.rayed.deck.model.ScreenRecordingState
import com.rayed.deck.model.WindowsControl
import com.rayed.deck.model.WindowsControlState

/**
 * What one Windows control tile says, pure so every honest state can
 * be unit tested (v0.7.7).
 *
 * A genuine toggle shows the on/off the PC reported, with its detail
 * where one is needed — the VPN connection's name, "Priority only" —
 * and a renamed subtitle never replaces that state. An unavailable
 * control is dimmed with the PC's reason ("No Wi-Fi", "Device off",
 * "Policy locked"), never a Settings shortcut dressed as a toggle:
 * Network in particular stays unavailable rather than risking the
 * connection carrying ol-deck. All settings, Connect, Project and
 * Screen snip are actions and say what they do. An older agent, whose
 * controls opened Settings pages, gets update wording for every
 * toggle; only the actions it really ran stay on offer.
 */
data class WindowsControlDisplay(
    val subtitle: String,
    val enabled: Boolean,
    /** Highlighted means on, and only ever what the PC reported. */
    val active: Boolean,
)

fun windowsControlDisplay(
    control: WindowsControl,
    /** The whole report, or null from an agent with no controls at all. */
    controls: List<WindowsControlState>?,
    /** Whether the report came from a v0.7.7 agent (detail field sent). */
    current: Boolean,
    subtitleOverride: String? = null,
): WindowsControlDisplay {
    val reported = controls?.firstOrNull { it.id == control.id }
    if (controls == null) {
        return WindowsControlDisplay("Update the PC agent", enabled = false, active = false)
    }
    if (!current && control.toggle) {
        return WindowsControlDisplay("Update the PC agent", enabled = false, active = false)
    }
    if (reported == null) {
        return WindowsControlDisplay("Unavailable on this PC", enabled = false, active = false)
    }
    val detail = reported.detail?.takeIf { it.isNotBlank() }
    if (!reported.available) {
        val reason = detail?.takeIf { it != "Unavailable" }
        val subtitle = when {
            reported.active != null && reason != null ->
                "${if (reported.active) "On" else "Off"} · $reason"
            reason != null -> "Unavailable · $reason"
            else -> "Unavailable on this PC"
        }
        return WindowsControlDisplay(subtitle, enabled = false, active = reported.active == true)
    }
    if (!control.toggle) {
        return WindowsControlDisplay(
            subtitleOverride ?: detail ?: control.subtitle,
            enabled = true,
            active = false,
        )
    }
    val active = reported.active
        ?: return WindowsControlDisplay(
            detail?.let { "State unavailable · $it" } ?: "State unavailable",
            enabled = false,
            active = false,
        )
    // Focus assist names its own mode (v0.7.8: Off, Priority only,
    // Alarms only), and that name is the whole subtitle — "On ·
    // Priority only" said the state twice and was the first line a
    // small tile ellipsised. A detail that only repeats on or off
    // is dropped the same way; any other detail (a VPN's name)
    // still rides beside the state.
    val state = if (active) "On" else "Off"
    return WindowsControlDisplay(
        subtitle = when {
            detail in FOCUS_MODE_DETAILS -> detail.orEmpty()
            detail == null || detail == state -> state
            else -> "$state · $detail"
        },
        enabled = true,
        active = active,
    )
}

/** The three Focus assist modes, in the PC's own words. */
val FOCUS_MODE_DETAILS = setOf("Off", "Priority only", "Alarms only")

/**
 * Whether this command tile is the recording one and the PC says a
 * recording is really running (v0.7.8). Only an exact opaque-id
 * match with active true highlights: unknown (null), stopped, an
 * older agent and every other command are all no highlight, and a
 * tap of ours is never evidence either way.
 */
fun screenRecordingActive(
    recording: ScreenRecordingState?,
    commandId: String?,
): Boolean =
    recording != null && recording.active == true &&
        commandId != null && recording.commandId == commandId

/**
 * Which agent answered, for the header's connection detail: the
 * admin program, the non-admin one, or nothing at all from an older
 * agent that never said — unknown is never dressed up as a mode.
 */
fun agentModeText(agentAdmin: Boolean?): String? = when (agentAdmin) {
    true -> "Admin"
    false -> "Non-admin"
    null -> null
}
