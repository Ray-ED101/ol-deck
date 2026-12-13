package com.rayed.deck.net

const val DEFAULT_PORT = 8767

private val HOST_PATTERN = Regex("""[A-Za-z0-9]([A-Za-z0-9.\-]*[A-Za-z0-9])?""")

/**
 * Turns what the user typed into the agent base URL, or null when it cannot
 * be a PC address. Accepts "192.168.0.10", "192.168.0.10:8767",
 * "http://192.168.0.10:8767" and simple host names. Paths, credentials,
 * queries and https are rejected: v0.1 is one fixed home-LAN HTTP agent.
 */
fun normalizeAddress(input: String): String? {
    var text = input.trim()
    if (text.isEmpty()) return null
    if (text.startsWith("http://", ignoreCase = true)) {
        text = text.substring(7)
    } else if (text.contains("://")) {
        return null
    }
    text = text.trimEnd('/')
    if (text.isEmpty() || text.any { it in "/?#@ \\" }) return null

    val parts = text.split(":")
    if (parts.size > 2) return null
    val host = parts[0]
    if (!HOST_PATTERN.matches(host) || host.contains("..")) return null
    // Something that looks like an IPv4 address must really be one.
    if (host.all { it.isDigit() || it == '.' }) {
        val octets = host.split(".")
        if (octets.size != 4 || octets.any { it.isEmpty() || it.length > 3 || it.toInt() > 255 }) {
            return null
        }
    }
    val port = if (parts.size == 2) {
        parts[1].toIntOrNull()?.takeIf { it in 1..65535 } ?: return null
    } else {
        DEFAULT_PORT
    }
    return "http://$host:$port"
}

/** The pairing code is exactly the 6 digits printed on the PC. */
fun isValidPairingCode(code: String): Boolean =
    code.length == 6 && code.all { it.isDigit() }
