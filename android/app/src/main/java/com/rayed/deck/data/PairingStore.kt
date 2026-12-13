package com.rayed.deck.data

import android.content.Context
import com.rayed.deck.model.Pairing

/**
 * The one paired PC, in the app's private storage (backups are disabled in
 * the manifest, so the token never leaves the phone that way).
 */
class PairingStore(context: Context) {

    private val prefs = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)

    fun load(): Pairing? {
        val baseUrl = prefs.getString(KEY_URL, null) ?: return null
        val token = prefs.getString(KEY_TOKEN, null) ?: return null
        if (baseUrl.isBlank() || token.isBlank()) return null
        return Pairing(baseUrl, token, prefs.getString(KEY_HOST, "").orEmpty())
    }

    fun save(pairing: Pairing) {
        prefs.edit()
            .putString(KEY_URL, pairing.baseUrl)
            .putString(KEY_TOKEN, pairing.token)
            .putString(KEY_HOST, pairing.hostName)
            .apply()
    }

    fun clear() {
        prefs.edit().clear().apply()
    }

    private companion object {
        const val KEY_URL = "baseUrl"
        const val KEY_TOKEN = "token"
        const val KEY_HOST = "hostName"
    }
}
