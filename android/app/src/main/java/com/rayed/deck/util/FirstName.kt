package com.rayed.deck.util

/**
 * Whether what the user typed can be the first name shown in the header
 * ("<name>. deck"). Only surrounding whitespace is trimmed before checking;
 * the name itself is kept exactly as typed, inner characters included.
 * Real names are not over-restricted: any script, spaces, hyphens and
 * apostrophes all pass. It only has to contain a letter, fit the header,
 * and carry no control characters.
 */
fun isValidFirstName(input: String): Boolean {
    val name = input.trim()
    if (name.isEmpty() || name.length > MAX_FIRST_NAME_LENGTH) return false
    if (name.none { it.isLetter() }) return false
    if (name.any { it.isISOControl() }) return false
    return true
}

const val MAX_FIRST_NAME_LENGTH = 30
