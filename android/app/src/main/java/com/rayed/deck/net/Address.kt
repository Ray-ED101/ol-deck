package com.rayed.deck.net

const val DEFAULT_PORT = 8767

private val HOST_PATTERN = Regex("""[A-Za-z0-9]([A-Za-z0-9.\-]*[A-Za-z0-9])?""")

/** A validated agent host and port, as entered in the two pairing boxes. */
data class AgentAddress(val host: String, val port: Int) {
    val baseUrl: String get() = "http://$host:$port"
}

private fun isValidHost(host: String): Boolean {
    if (!HOST_PATTERN.matches(host) || host.contains("..")) return false
    // Something that looks like an IPv4 address must really be one.
    if (host.all { it.isDigit() || it == '.' }) {
        val octets = host.split(".")
        if (octets.size != 4 || octets.any { it.isEmpty() || it.length > 3 || it.toInt() > 255 }) {
            return false
        }
    }
    return true
}

private fun parsePort(input: String): Int? {
    val text = input.trim()
    if (text.isEmpty() || text.length > 5 || !text.all { it.isDigit() }) return null
    return text.toIntOrNull()?.takeIf { it in 1..65535 }
}

/**
 * Validates the separate IP and port boxes. The host box holds only a host:
 * a scheme, an embedded port, a path, credentials or a query are rejected
 * rather than guessed at, and the port must be 1-65535.
 */
fun parseHostPort(hostInput: String, portInput: String): AgentAddress? {
    val host = hostInput.trim()
    if (host.isEmpty() || host.any { it in ":/?#@ \\" }) return null
    if (!isValidHost(host)) return null
    val port = parsePort(portInput) ?: return null
    return AgentAddress(host, port)
}

/**
 * Turns a stored or typed combined address into the agent base URL, or null
 * when it cannot be a PC address. Accepts "192.168.0.10",
 * "192.168.0.10:8767", "http://192.168.0.10:8767" and simple host names.
 * Paths, credentials, queries and https are rejected: this is one fixed
 * home-LAN HTTP agent. Kept for reading addresses stored by v0.1; new input
 * goes through [parseHostPort].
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
    if (!isValidHost(host)) return null
    val port = if (parts.size == 2) {
        parsePort(parts[1]) ?: return null
    } else {
        DEFAULT_PORT
    }
    return "http://$host:$port"
}

/** Splits a stored base URL back into host and port, or null if it is unusable. */
fun addressFromBaseUrl(baseUrl: String?): AgentAddress? {
    val normalized = baseUrl?.let(::normalizeAddress) ?: return null
    val hostPort = normalized.removePrefix("http://")
    return parseHostPort(hostPort.substringBeforeLast(':'), hostPort.substringAfterLast(':'))
}

/**
 * What the pairing boxes start with: the last address the user paired with,
 * or, for a v0.1 install that never stored one separately, the address of
 * the pairing it already has. Never the code or the token.
 */
fun prefillAddress(
    lastHost: String?,
    lastPort: Int,
    pairedBaseUrl: String?,
): AgentAddress? =
    lastHost?.let { parseHostPort(it, lastPort.toString()) }
        ?: addressFromBaseUrl(pairedBaseUrl)

/** The pairing code is exactly the 6 digits printed on the PC. */
fun isValidPairingCode(code: String): Boolean =
    code.length == 6 && code.all { it.isDigit() }
