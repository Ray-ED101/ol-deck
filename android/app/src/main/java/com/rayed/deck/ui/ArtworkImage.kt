package com.rayed.deck.ui

import android.graphics.BitmapFactory
import androidx.compose.ui.graphics.ImageBitmap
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
