package com.rayed.deck.net

import com.rayed.deck.model.DeckState
import com.rayed.deck.model.DiskState
import com.rayed.deck.model.MediaState
import com.rayed.deck.model.MemoryState
import com.rayed.deck.model.NetworkState
import com.rayed.deck.model.ProcessState
import com.rayed.deck.model.VolumeState
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject

/**
 * Boundary parsing for protocol v1. Required fields must be present and of
 * the right kind; numbers are clamped to sane ranges so a broken or hostile
 * response can never draw nonsense or crash the panel. Anything else throws
 * [AgentException] with a message the user can act on.
 */
object JsonParsing {

    fun parseState(body: String): DeckState {
        val root = jsonObject(body)
        return try {
            val memory = root.getJSONObject("memory")
            val network = root.getJSONObject("network")
            val volume = root.getJSONObject("volume")
            val media = root.getJSONObject("media")
            DeckState(
                hostName = root.getString("hostName"),
                uptimeSeconds = root.getLong("uptimeSeconds").coerceAtLeast(0L),
                cpuPercent = root.getDouble("cpuPercent").finite().coerceIn(0.0, 100.0),
                cpuHistory = doubles(root.getJSONArray("cpuHistory"))
                    .map { it.coerceIn(0.0, 100.0) },
                memory = MemoryState(
                    totalBytes = memory.getLong("totalBytes").coerceAtLeast(0L),
                    usedBytes = memory.getLong("usedBytes").coerceAtLeast(0L),
                ),
                network = NetworkState(
                    downBytesPerSecond = network.getDouble("downBytesPerSecond")
                        .finite().coerceAtLeast(0.0),
                    upBytesPerSecond = network.getDouble("upBytesPerSecond")
                        .finite().coerceAtLeast(0.0),
                    historyDownBytesPerSecond =
                        doubles(network.getJSONArray("historyDownBytesPerSecond"))
                            .map { it.coerceAtLeast(0.0) },
                ),
                disks = objects(root.getJSONArray("disks")) { disk ->
                    DiskState(
                        name = disk.getString("name"),
                        label = disk.optString("label"),
                        totalBytes = disk.getLong("totalBytes").coerceAtLeast(0L),
                        freeBytes = disk.getLong("freeBytes").coerceAtLeast(0L),
                    )
                },
                processes = objects(root.getJSONArray("processes")) { process ->
                    ProcessState(
                        name = process.getString("name"),
                        cpuPercent = process.getDouble("cpuPercent")
                            .finite().coerceIn(0.0, 100.0),
                        memoryBytes = process.getLong("memoryBytes").coerceAtLeast(0L),
                    )
                },
                volume = VolumeState(
                    available = volume.getBoolean("available"),
                    level = volume.getInt("level").coerceIn(0, 100),
                    muted = volume.getBoolean("muted"),
                ),
                media = MediaState(
                    available = media.getBoolean("available"),
                    title = media.nullableString("title"),
                    artist = media.nullableString("artist"),
                    isPlaying = media.getBoolean("isPlaying"),
                ),
                actions = objects(root.getJSONArray("actions")) { action ->
                    action.getString("id") to action.getBoolean("available")
                }.toMap(),
            )
        } catch (e: JSONException) {
            throw AgentException("The PC sent an unexpected response. Is the agent up to date?", e)
        }
    }

    fun parsePairResponse(body: String): Pair<String, String> {
        val root = jsonObject(body)
        return try {
            val token = root.getString("token")
            if (token.isBlank()) throw JSONException("empty token")
            token to root.getString("hostName")
        } catch (e: JSONException) {
            throw AgentException("Pairing reply was incomplete. Try again.", e)
        }
    }

    fun parseMessage(body: String): String = try {
        JSONObject(body).optString("message")
    } catch (_: JSONException) {
        ""
    }

    /** The agent's {"error": "..."} text, or null when the body is not that. */
    fun parseError(body: String): String? = try {
        JSONObject(body).optString("error").takeIf { it.isNotBlank() }
    } catch (_: JSONException) {
        null
    }

    private fun jsonObject(body: String): JSONObject = try {
        JSONObject(body)
    } catch (e: JSONException) {
        throw AgentException("The PC did not answer like a rayed. deck agent.", e)
    }

    private fun Double.finite(): Double = if (isFinite()) this else 0.0

    private fun JSONObject.nullableString(key: String): String? =
        if (isNull(key)) null else optString(key).takeIf { it.isNotBlank() }

    private fun doubles(array: JSONArray): List<Double> =
        (0 until array.length()).map { array.getDouble(it).finite() }

    private fun <T> objects(array: JSONArray, parse: (JSONObject) -> T): List<T> =
        (0 until array.length()).map { parse(array.getJSONObject(it)) }
}
