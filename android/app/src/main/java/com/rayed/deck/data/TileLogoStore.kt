package com.rayed.deck.data

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.core.graphics.scale
import com.rayed.deck.net.MAX_LOGO_DIMENSION
import com.rayed.deck.net.MAX_TILE_ICON_BYTES
import com.rayed.deck.net.artworkSampleSize
import com.rayed.deck.net.isPng
import com.rayed.deck.util.isTileLogoId
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.util.UUID

/**
 * Logos the user picked on the phone, in the app's private storage.
 *
 * The photo picker hands over one image the user chose — no storage
 * permission, no library access — and only a copy made here is kept:
 * centre-cropped square, at most
 * [MAX_LOGO_DIMENSION] pixels, as a PNG under an opaque id. A layout
 * stores that id and nothing else, so a moved photo, a revoked grant
 * or a content URI can never break or leak into a saved panel, and a
 * file name is only ever derived from an id in the one validated
 * shape.
 *
 * Files are not deleted the moment a logo is replaced or removed in
 * the editor, because Undo and Cancel must be able to bring the old
 * one back. [cleanup] runs against the saved layout instead, on
 * arrival and after a save, and takes only files in this store's own
 * shape that no saved tile names.
 */
class TileLogoStore(context: Context) {

    private val resolver = context.contentResolver
    private val directory = File(context.filesDir, "tile-logos")

    /**
     * One picked image copied in, as its new id and the square bitmap
     * that was stored, or null when it is not an image this phone can
     * read. Blocking; the editor runs it off the main thread.
     */
    fun store(uri: Uri): Pair<String, Bitmap>? {
        val bitmap = try {
            pickedBitmap(uri)
        } catch (_: IOException) {
            null
        } catch (_: SecurityException) {
            null
        } ?: return null
        val id = UUID.randomUUID().toString().replace("-", "")
        if (!isTileLogoId(id) || !directory.mkdirs() && !directory.isDirectory) {
            return null
        }
        val temporary = File(directory, "$id.tmp")
        val written = try {
            temporary.outputStream().use {
                bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)
            }
        } catch (_: IOException) {
            false
        }
        if (!written || !temporary.renameTo(File(directory, "$id.png"))) {
            temporary.delete()
            return null
        }
        return id to bitmap
    }

    /** A stored logo, or null for a bad id, a missing file or junk. */
    fun load(id: String): Bitmap? {
        if (!isTileLogoId(id)) return null
        val file = File(directory, "$id.png")
        if (!file.isFile || file.length() !in 1..MAX_STORED_LOGO_BYTES) return null
        val bytes = try {
            file.readBytes()
        } catch (_: IOException) {
            return null
        }
        return decodeLogoPng(bytes)
    }

    /**
     * One stored logo as PNG bytes inside the shared sync cap, or null.
     * A picked photograph can compress past the cap at logo size, so it
     * is re-encoded smaller rather than never reaching the PC editor;
     * the phone's own file is untouched.
     */
    fun bytesForSync(id: String): ByteArray? {
        val bitmap = load(id) ?: return null
        var side = minOf(bitmap.width, bitmap.height)
        while (side >= 48) {
            val shown = if (side == bitmap.width && side == bitmap.height) {
                bitmap
            } else {
                bitmap.scale(side, side)
            }
            val out = ByteArrayOutputStream()
            if (shown.compress(Bitmap.CompressFormat.PNG, 100, out)) {
                val bytes = out.toByteArray()
                if (bytes.size <= MAX_TILE_ICON_BYTES) return bytes
            }
            side = side * 3 / 4
        }
        return null
    }

    /**
     * One logo the PC held for this phone, kept under the id the layout
     * already stores, or null when the bytes are not a logo this phone
     * will read. The same decoder and bounds as every other logo, and
     * the file name is derived from the validated id alone.
     */
    fun storeSynced(id: String, bytes: ByteArray): Bitmap? {
        if (!isTileLogoId(id) || bytes.size > MAX_TILE_ICON_BYTES) return null
        val bitmap = decodeLogoPng(bytes) ?: return null
        if (!directory.mkdirs() && !directory.isDirectory) return null
        val temporary = File(directory, "$id.tmp")
        val written = try {
            temporary.outputStream().use {
                bitmap.compress(Bitmap.CompressFormat.PNG, 100, it)
            }
        } catch (_: IOException) {
            false
        }
        if (!written || !temporary.renameTo(File(directory, "$id.png"))) {
            temporary.delete()
            return null
        }
        return bitmap
    }

    /** Stored logos no saved tile names any more, and nothing else. */
    fun cleanup(keep: Set<String>) {
        directory.listFiles()?.forEach { file ->
            val id = file.name.removeSuffix(".png")
            val ours = file.name == "$id.png" && isTileLogoId(id) ||
                file.name.endsWith(".tmp") &&
                isTileLogoId(file.name.removeSuffix(".tmp"))
            if (ours && id !in keep) file.delete()
        }
    }

    /**
     * The picked image at a sane size: bounds first, decoded
     * downsampled so a huge photo never arrives whole, then the
     * centre square at most [MAX_LOGO_DIMENSION] pixels and never
     * upscaled. No EXIF pass: the platform reader carries a lint
     * security warning and a logo is not a camera photo, so an image
     * stored sideways stays sideways rather than gaining a library.
     */
    private fun pickedBitmap(uri: Uri): Bitmap? {
        val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        resolver.openInputStream(uri)?.use {
            BitmapFactory.decodeStream(it, null, bounds)
        } ?: return null
        if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
        val options = BitmapFactory.Options().apply {
            inSampleSize = artworkSampleSize(
                bounds.outWidth,
                bounds.outHeight,
                MAX_PICKED_DIMENSION,
            )
        }
        val decoded = resolver.openInputStream(uri)?.use {
            BitmapFactory.decodeStream(it, null, options)
        } ?: return null
        val side = minOf(decoded.width, decoded.height)
        val square = Bitmap.createBitmap(
            decoded,
            (decoded.width - side) / 2,
            (decoded.height - side) / 2,
            side,
            side,
        )
        val kept = minOf(side, MAX_LOGO_DIMENSION)
        return if (kept == side) {
            square
        } else {
            square.scale(kept, kept)
        }
    }
}

/** A 256-pixel PNG is far under this; anything larger was not stored here. */
private const val MAX_STORED_LOGO_BYTES = 512L * 1_024

/** Picked photos decode to at most this before the square is taken. */
private const val MAX_PICKED_DIMENSION = 1_024

/**
 * Already-capped PNG bytes decoded at logo size, or null. The
 * signature is checked before the decoder, bounds before the pixels,
 * and the sample size caps both dimensions, so a corrupt or hostile
 * image is a generic drawing, never a huge allocation. Used for the
 * PC's extracted icons and this store's own files alike.
 */
fun decodeLogoPng(bytes: ByteArray): Bitmap? {
    if (!isPng(bytes)) return null
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    BitmapFactory.decodeByteArray(bytes, 0, bytes.size, bounds)
    if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
    val options = BitmapFactory.Options().apply {
        inSampleSize = artworkSampleSize(
            bounds.outWidth,
            bounds.outHeight,
            MAX_LOGO_DIMENSION,
        )
    }
    return BitmapFactory.decodeByteArray(bytes, 0, bytes.size, options)
}
