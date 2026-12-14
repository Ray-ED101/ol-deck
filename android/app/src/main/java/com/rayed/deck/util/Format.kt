package com.rayed.deck.util

import java.util.Locale
import kotlin.math.roundToInt

/** Pure display formatting, kept out of the UI so it can be unit tested. */
object Format {

    fun percent(value: Double): String = "${value.coerceIn(0.0, 100.0).roundToInt()}"

    fun fraction(used: Long, total: Long): Float =
        if (total <= 0L) 0f else (used.toDouble() / total.toDouble()).coerceIn(0.0, 1.0).toFloat()

    /** 9.8 GB style, binary units like Windows shows. */
    fun bytes(value: Long): String {
        if (value < 1024L) return "$value B"
        val units = listOf("KB", "MB", "GB", "TB")
        var amount = value.toDouble()
        var unit = -1
        while (amount >= 1024.0 && unit < units.lastIndex) {
            amount /= 1024.0
            unit++
        }
        val text = if (amount >= 100.0) {
            String.format(Locale.US, "%.0f", amount)
        } else {
            String.format(Locale.US, "%.1f", amount)
        }
        return "$text ${units[unit]}"
    }

    /** Network rate as Mb/s, the unit home connections are sold in. */
    fun megabitsPerSecond(bytesPerSecond: Double): String {
        val mbps = (bytesPerSecond.coerceAtLeast(0.0) * 8.0) / 1_000_000.0
        return when {
            mbps >= 100.0 -> String.format(Locale.US, "%.0f", mbps)
            mbps >= 10.0 -> String.format(Locale.US, "%.1f", mbps)
            else -> String.format(Locale.US, "%.2f", mbps)
        }
    }

    /** "Ping 12 ms", or "Ping —" when the PC reports no ping. */
    fun ping(pingMs: Int?): String =
        if (pingMs == null) "Ping \u2014" else "Ping ${pingMs.coerceAtLeast(0)} ms"

    fun uptime(seconds: Long): String {
        val safe = seconds.coerceAtLeast(0L)
        val days = safe / 86_400L
        val hours = (safe % 86_400L) / 3_600L
        val minutes = (safe % 3_600L) / 60L
        return when {
            days > 0 -> "${days}d ${hours}h"
            hours > 0 -> "${hours}h ${minutes}m"
            else -> "${minutes}m"
        }
    }
}
