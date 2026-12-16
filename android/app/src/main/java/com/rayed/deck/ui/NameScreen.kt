package com.rayed.deck.ui

import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.util.MAX_FIRST_NAME_LENGTH
import com.rayed.deck.util.isValidFirstName

/**
 * Asked once, in portrait like pairing: on first run, and once after
 * upgrading an install that has no name stored yet (its pairing is kept).
 */
@Composable
fun NameScreen(onNamed: (String) -> Unit) {
    var name by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }

    fun save() {
        if (isValidFirstName(name)) {
            // Stored as typed, with only surrounding whitespace trimmed.
            onNamed(name.trim())
        } else {
            error = "Enter a first name of up to $MAX_FIRST_NAME_LENGTH characters."
        }
    }

    SetupColumn {
        Wordmark()
        Spacer(Modifier.height(18.dp))
        Text(
            "What is your first name?",
            color = Color.White,
            fontSize = 30.sp,
            fontWeight = FontWeight.Bold,
            lineHeight = 36.sp,
        )
        Spacer(Modifier.height(8.dp))
        Text(
            "It goes in the panel header, as \u201cyour name. deck\u201d. " +
                "It is only stored on this phone.",
            color = TextMuted,
            fontSize = 14.sp,
            lineHeight = 20.sp,
        )
        Spacer(Modifier.height(20.dp))
        DeckCard(Modifier.fillMaxWidth(), bordered = true) {
            CardLabel("First name")
            Spacer(Modifier.height(6.dp))
            DeckField(
                value = name,
                onValueChange = {
                    name = it
                    error = null
                },
                placeholder = "First name",
                keyboardType = KeyboardType.Text,
                enabled = true,
                capitalization = KeyboardCapitalization.Words,
            )
            if (error != null) {
                Spacer(Modifier.height(10.dp))
                Text(error.orEmpty(), color = DeckPink, fontSize = 12.sp, lineHeight = 16.sp)
            }
            Spacer(Modifier.height(16.dp))
            PrimaryButton(title = "Continue", busy = false, enabled = true, onClick = ::save)
        }
    }
}
