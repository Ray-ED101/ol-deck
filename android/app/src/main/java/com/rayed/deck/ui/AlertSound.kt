package com.rayed.deck.ui

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioManager
import android.media.Ringtone
import android.media.RingtoneManager

/**
 * The sustained-load banner's one short sound: the phone's own default
 * notification sound, played as a notification, with no permission, no
 * bundled audio and no notification posted.
 *
 * It respects the phone rather than bypassing it: silent or vibrate
 * mode and a muted notification stream stay quiet, and the sound is
 * routed as a notification so Do Not Disturb handling is the device's
 * own. A phone with no default notification sound, or any failure
 * playing it, is simply silent; the banner is the alert either way.
 * Whether a given phone's Do Not Disturb also silences a directly
 * played notification sound is the device's decision, so it is a
 * real-device check, not a promise here.
 */
class AlertSound(private val context: Context) {

    private var playing: Ringtone? = null

    /** Plays it once, stopping an earlier one still sounding first. */
    fun play() {
        try {
            val audio = context.getSystemService(Context.AUDIO_SERVICE) as? AudioManager
            if (audio == null || audio.ringerMode != AudioManager.RINGER_MODE_NORMAL) return
            if (audio.getStreamVolume(AudioManager.STREAM_NOTIFICATION) <= 0) return
            val uri = RingtoneManager.getDefaultUri(RingtoneManager.TYPE_NOTIFICATION)
                ?: return
            val ringtone = RingtoneManager.getRingtone(context, uri) ?: return
            playing?.stop()
            ringtone.audioAttributes = AudioAttributes.Builder()
                .setUsage(AudioAttributes.USAGE_NOTIFICATION)
                .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                .build()
            playing = ringtone
            ringtone.play()
        } catch (e: Exception) {
            // No sound is a fine outcome; a crash over one is not.
            playing = null
        }
    }
}
