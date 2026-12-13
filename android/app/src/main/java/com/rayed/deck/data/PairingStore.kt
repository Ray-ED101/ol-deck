package com.rayed.deck.data

import android.content.Context
import android.content.SharedPreferences
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentAddress
import com.rayed.deck.net.addressFromBaseUrl
import com.rayed.deck.net.prefillAddress
import com.rayed.deck.util.isValidFirstName

/**
 * The one paired PC, the last address paired with, and the user's first
 * name, in the app's private storage (backups are disabled in the manifest,
 * so the token never leaves the phone that way). The pairing code is never
 * stored, and unpairing forgets the token while keeping the last IP and
 * port so the pairing boxes can be prefilled.
 */
class PairingStore(context: Context) {

    private val prefs = context.getSharedPreferences("pairing", Context.MODE_PRIVATE)

    fun load(): Pairing? {
        val baseUrl = prefs.getString(KEY_URL, null) ?: return null
        val token = prefs.getString(KEY_TOKEN, null) ?: return null
        if (baseUrl.isBlank() || token.isBlank()) return null
        // v0.1 stored only the combined address; remember its host and port
        // now so an upgrading user who unpairs still gets prefilled boxes.
        if (prefs.getString(KEY_LAST_HOST, null) == null) {
            addressFromBaseUrl(baseUrl)?.let { remember(it, prefs.edit()).apply() }
        }
        return Pairing(baseUrl, token, prefs.getString(KEY_HOST, "").orEmpty())
    }

    fun save(pairing: Pairing) {
        val editor = prefs.edit()
            .putString(KEY_URL, pairing.baseUrl)
            .putString(KEY_TOKEN, pairing.token)
            .putString(KEY_HOST, pairing.hostName)
        addressFromBaseUrl(pairing.baseUrl)?.let { remember(it, editor) }
        editor.apply()
    }

    /** Forgets the PC and its token; the last address and first name stay. */
    fun clear() {
        val editor = prefs.edit()
        addressFromBaseUrl(prefs.getString(KEY_URL, null))?.let { remember(it, editor) }
        editor
            .remove(KEY_URL)
            .remove(KEY_TOKEN)
            .remove(KEY_HOST)
            .apply()
    }

    /** The IP and port the pairing boxes start with, if there are any. */
    fun lastAddress(): AgentAddress? = prefillAddress(
        lastHost = prefs.getString(KEY_LAST_HOST, null),
        lastPort = prefs.getInt(KEY_LAST_PORT, 0),
        pairedBaseUrl = prefs.getString(KEY_URL, null),
    )

    fun firstName(): String? =
        prefs.getString(KEY_FIRST_NAME, null)?.takeIf(::isValidFirstName)

    fun saveFirstName(name: String) {
        prefs.edit().putString(KEY_FIRST_NAME, name).apply()
    }

    private fun remember(
        address: AgentAddress,
        editor: SharedPreferences.Editor,
    ): SharedPreferences.Editor = editor
        .putString(KEY_LAST_HOST, address.host)
        .putInt(KEY_LAST_PORT, address.port)

    private companion object {
        const val KEY_URL = "baseUrl"
        const val KEY_TOKEN = "token"
        const val KEY_HOST = "hostName"
        const val KEY_LAST_HOST = "lastHost"
        const val KEY_LAST_PORT = "lastPort"
        const val KEY_FIRST_NAME = "firstName"
    }
}
