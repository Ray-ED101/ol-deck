package com.rayed.deck.util

import com.rayed.deck.model.GpuState

/**
 * How the GPU reads on the panel, pure so the honest cases can be
 * unit tested: a PC that has not reported one, one that reports no
 * data, and a level with whichever names and memory figures the
 * driver actually gave.
 */

/** The level worth drawing, or null when there is no measurement. */
fun gpuUtilization(gpu: GpuState?): Double? =
    gpu?.takeIf { it.available }?.utilizationPercent

/**
 * Why there is no level, in words a person can act on: an agent too
 * old to report a GPU at all is a different problem from a PC whose
 * driver gives it nothing, and neither is dressed up as 0%.
 */
fun gpuUnavailableText(gpu: GpuState?): String = when {
    // Short enough for a minimum stat tile's one line, whole.
    gpu == null -> "Update PC agent"
    !gpu.available -> "No GPU data"
    else -> "Level not reported"
}

/**
 * The adapter and engine the PC named, either alone, or null when
 * it named neither and the card keeps to its catalogue detail.
 */
fun gpuDetailText(gpu: GpuState): String? =
    listOfNotNull(gpu.adapterName, gpu.engineName)
        .takeIf { it.isNotEmpty() }
        ?.joinToString(" · ")

/**
 * Dedicated graphics memory as the card's bar: the fraction used and
 * the whole percentage beside it, or null when either figure is absent
 * or the pair is not sane — a bar needs a real whole, and a total the
 * driver never gave is not one. Shared memory is not drawn: the bar
 * the user asked for is VRAM, like RAM's, and a second figure in text
 * was the clutter it replaced.
 */
data class GpuVram(val fraction: Float, val percent: Double)

fun gpuVram(gpu: GpuState): GpuVram? {
    val used = gpu.dedicatedUsedBytes ?: return null
    val total = gpu.dedicatedTotalBytes ?: return null
    if (total <= 0L || used < 0L || used > total) return null
    return GpuVram(Format.fraction(used, total), usedPercent(used, total))
}
