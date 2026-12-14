package com.rayed.deck.util

import kotlin.math.roundToInt

/** This phone's own battery, when Android reports a real one. */
data class PhoneBattery(val percent: Int, val charging: Boolean)

/**
 * A battery broadcast's level and scale as a percentage, or null when
 * Android reports neither (the header then shows nothing rather than a
 * made-up number). Levels outside the scale clamp into it.
 */
fun phoneBattery(level: Int, scale: Int, charging: Boolean): PhoneBattery? {
    if (level < 0 || scale <= 0) return null
    val percent = (level.toDouble() * 100.0 / scale.toDouble())
        .roundToInt()
        .coerceIn(0, 100)
    return PhoneBattery(percent, charging)
}

/** "82%", for the compact header next to the drawn battery. */
fun formatPhoneBattery(battery: PhoneBattery): String = "${battery.percent}%"

/** What a screen reader hears, charging included. */
fun phoneBatteryDescription(battery: PhoneBattery): String =
    "Phone battery ${battery.percent} percent" + if (battery.charging) ", charging" else ""
