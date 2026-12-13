package com.rayed.deck.net

import com.rayed.deck.model.DeckState
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** A failure with a message safe to show on the panel. */
class AgentException(message: String, cause: Throwable? = null) : Exception(message, cause) {
    /** HTTP status when the agent answered, so 401 can mean "pair again". */
    var status: Int = 0
        internal set
}

/**
 * The whole network surface: one paired home-LAN agent, protocol v1, plain
 * HTTP in v0.1 (documented in the README; never port-forward the agent).
 * Blocking calls; the UI runs them on an IO dispatcher. No third-party HTTP
 * library, no cloud, no telemetry.
 */
class AgentClient(private val baseUrl: String) {

    fun pair(code: String, deviceName: String): Pair<String, String> {
        val body = JSONObject()
            .put("code", code)
            .put("deviceName", deviceName)
            .toString()
        return JsonParsing.parsePairResponse(request("POST", "/api/v1/pair", null, body))
    }

    fun state(token: String): DeckState =
        JsonParsing.parseState(request("GET", "/api/v1/state", token, null))

    /** Fixed ids only; the agent rejects anything outside its allowlist. */
    fun action(token: String, actionId: String): String =
        JsonParsing.parseMessage(request("POST", "/api/v1/actions/$actionId", token, null))

    fun setVolume(token: String, level: Int) {
        val body = JSONObject().put("level", level.coerceIn(0, 100)).toString()
        request("POST", "/api/v1/volume", token, body)
    }

    fun unpair(token: String) {
        request("POST", "/api/v1/unpair", token, null)
    }

    private fun request(method: String, path: String, token: String?, body: String?): String {
        val connection = try {
            (URL(baseUrl + path).openConnection() as HttpURLConnection).apply {
                requestMethod = method
                connectTimeout = 3_000
                readTimeout = 3_000
                useCaches = false
                setRequestProperty("Accept", "application/json")
                if (token != null) setRequestProperty("Authorization", "Bearer $token")
                if (body != null) {
                    doOutput = true
                    setRequestProperty("Content-Type", "application/json")
                }
            }
        } catch (e: IOException) {
            throw unreachable(e)
        }
        try {
            if (body != null) {
                connection.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val status = connection.responseCode
            val stream = if (status in 200..299) connection.inputStream else connection.errorStream
            val text = stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() }.orEmpty()
            if (status !in 200..299) {
                throw AgentException(
                    JsonParsing.parseError(text) ?: defaultMessage(status),
                ).apply { this.status = status }
            }
            return text
        } catch (e: AgentException) {
            throw e
        } catch (e: IOException) {
            throw unreachable(e)
        } finally {
            connection.disconnect()
        }
    }

    private fun unreachable(cause: IOException) = AgentException(
        "Can't reach the PC. Check the agent is running and both devices are on the same Wi-Fi.",
        cause,
    )

    private fun defaultMessage(status: Int): String = when (status) {
        401 -> "The PC refused this. The code may be wrong, or the pairing was revoked."
        409 -> "That is not available on the PC right now."
        429 -> "Too many wrong codes. Use the fresh code printed on the PC."
        else -> "The PC answered with an error ($status)."
    }
}
