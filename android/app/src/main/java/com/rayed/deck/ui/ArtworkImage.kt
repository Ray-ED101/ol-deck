package com.rayed.deck.ui

import android.graphics.BitmapFactory
import androidx.core.graphics.get
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asAndroidBitmap
import androidx.compose.ui.graphics.asImageBitmap
import com.rayed.deck.net.artworkSampleSize

/**
 * The thin Android half of artwork: decode already-capped bytes
 * downsampled, or null when they are not an image this phone can read.
 * Bounds are read first and the sample size (pure maths in
 * net/Artwork.kt) caps both dimensions, so even a huge image inside the
 * byte cap never decodes at full size. Corrupt bytes simply mean the
 * gradient fallback stays.
 */
fun decodeArtwork(bytes: ByteArray): ImageBitmap? {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
    if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
    val options = BitmapFactory.Options().apply {
        inSampleSize = artworkSampleSize(bounds.outWidth, bounds.outHeight)
    }
    return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
        ?.asImageBitmap()
}

/**
 * A quiet tint from the artwork itself, for the now-playing card's
 * wash: a fixed 12 by 12 sample grid averaged with saturated pixels
 * weighted up, so a mostly-grey cover with a red title still tints
 * red-ish rather than grey. The caller remembers it per artwork, so
 * this runs once per track — no blur, no per-frame sampling, and a
 * bitmap that cannot be read simply means no tint.
 */
fun artworkTint(artwork: ImageBitmap): Color? {
    val bitmap = runCatching { artwork.asAndroidBitmap() }.getOrNull() ?: return null
    if (bitmap.width <= 0 || bitmap.height <= 0) return null
    var red = 0.0
    var green = 0.0
    var blue = 0.0
    var weight = 0.0
    for (row in 0 until 12) {
        for (column in 0 until 12) {
            val pixel = runCatching {
                bitmap[
                    (column * 2 + 1) * bitmap.width / 24,
                    (row * 2 + 1) * bitmap.height / 24,
                ]
            }.getOrNull() ?: return null
            val r = android.graphics.Color.red(pixel)
            val g = android.graphics.Color.green(pixel)
            val b = android.graphics.Color.blue(pixel)
            val saturation = maxOf(r, g, b) - minOf(r, g, b)
            val w = 1.0 + saturation / 32.0
            red += r * w
            green += g * w
            blue += b * w
            weight += w
        }
    }
    if (weight <= 0.0) return null
    return Color(
        (red / weight).toInt().coerceIn(0, 255),
        (green / weight).toInt().coerceIn(0, 255),
        (blue / weight).toInt().coerceIn(0, 255),
    )
}
