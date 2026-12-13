package com.rayed.deck.ui

import android.os.Build
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.OutlinedTextFieldDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentClient
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.isValidPairingCode
import com.rayed.deck.net.normalizeAddress
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
fun PairingScreen(onPaired: (Pairing) -> Unit) {
    var address by remember { mutableStateOf("") }
    var code by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    fun pair() {
        val baseUrl = normalizeAddress(address)
        when {
            baseUrl == null -> error =
                "That does not look like a PC address. Use the one printed by the agent, " +
                "like 192.168.0.10"
            !isValidPairingCode(code) -> error = "Enter the 6-digit code printed on the PC."
            else -> {
                busy = true
                error = null
                scope.launch {
                    try {
                        val (token, hostName) = withContext(Dispatchers.IO) {
                            AgentClient(baseUrl).pair(code, Build.MODEL ?: "Android")
                        }
                        onPaired(Pairing(baseUrl, token, hostName))
                    } catch (e: AgentException) {
                        error = e.message
                    } finally {
                        busy = false
                    }
                }
            }
        }
    }

    Box(Modifier.fillMaxSize().background(Color.Black).padding(24.dp)) {
        Row(Modifier.fillMaxSize(), verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f).padding(end = 28.dp)) {
                Wordmark()
                Spacer(Modifier.height(14.dp))
                Text(
                    "Pair with your PC",
                    color = Color.White,
                    fontSize = 30.sp,
                    fontWeight = FontWeight.Bold,
                )
                Spacer(Modifier.height(8.dp))
                Text(
                    "Run RayedDeckAgent.exe on the PC, keep both devices on the same " +
                        "home Wi-Fi, then enter the address and 6-digit code it prints.",
                    color = TextMuted,
                    fontSize = 14.sp,
                    lineHeight = 20.sp,
                )
                Spacer(Modifier.height(10.dp))
                Text(
                    "Home network only. v0.1 uses plain HTTP on your LAN, so never " +
                        "port-forward the agent or pair on untrusted Wi-Fi.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 17.sp,
                )
            }
            DeckCard(Modifier.width(340.dp)) {
                CardLabel("PC address")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = address,
                    onValueChange = { address = it },
                    placeholder = "192.168.0.10",
                    keyboardType = KeyboardType.Uri,
                    enabled = !busy,
                )
                Spacer(Modifier.height(14.dp))
                CardLabel("Pairing code")
                Spacer(Modifier.height(6.dp))
                DeckField(
                    value = code,
                    onValueChange = { input -> code = input.filter { it.isDigit() }.take(6) },
                    placeholder = "123456",
                    keyboardType = KeyboardType.NumberPassword,
                    enabled = !busy,
                )
                if (error != null) {
                    Spacer(Modifier.height(10.dp))
                    Text(error.orEmpty(), color = DeckPink, fontSize = 12.sp, lineHeight = 16.sp)
                }
                Spacer(Modifier.height(16.dp))
                Button(
                    onClick = ::pair,
                    enabled = !busy,
                    modifier = Modifier.fillMaxWidth().height(48.dp),
                    shape = RoundedCornerShape(14.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = DeckBlue,
                        contentColor = Color.White,
                        disabledContainerColor = Color(0xFF1C1C22),
                        disabledContentColor = TextMuted,
                    ),
                ) {
                    if (busy) {
                        CircularProgressIndicator(
                            color = Color.White,
                            strokeWidth = 2.dp,
                            modifier = Modifier.height(18.dp).width(18.dp),
                        )
                        Spacer(Modifier.width(10.dp))
                    }
                    Text(
                        if (busy) "Pairing…" else "Pair",
                        fontSize = 15.sp,
                        fontWeight = FontWeight.Bold,
                    )
                }
            }
        }
    }
}

@Composable
private fun DeckField(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    keyboardType: KeyboardType,
    enabled: Boolean,
) {
    OutlinedTextField(
        value = value,
        onValueChange = onValueChange,
        placeholder = { Text(placeholder, color = TextMuted) },
        singleLine = true,
        enabled = enabled,
        keyboardOptions = KeyboardOptions(keyboardType = keyboardType),
        shape = RoundedCornerShape(13.dp),
        modifier = Modifier.fillMaxWidth(),
        colors = OutlinedTextFieldDefaults.colors(
            focusedTextColor = Color.White,
            unfocusedTextColor = Color.White,
            disabledTextColor = TextMuted,
            focusedBorderColor = DeckBlue,
            unfocusedBorderColor = Color(0x33FFFFFF),
            disabledBorderColor = Color(0x1FFFFFFF),
            focusedContainerColor = Color(0xFF0A0A0E),
            unfocusedContainerColor = Color(0xFF0A0A0E),
            disabledContainerColor = Color(0xFF0A0A0E),
            cursorColor = DeckBlue,
        ),
    )
}

@Composable
fun CenteredMessage(
    title: String,
    body: String,
    primaryTitle: String?,
    onPrimary: () -> Unit,
    onUnpair: () -> Unit,
) {
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        DeckCard(Modifier.width(420.dp)) {
            Text(title, color = Color.White, fontSize = 22.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(8.dp))
            Text(body, color = TextMuted, fontSize = 13.sp, lineHeight = 18.sp)
            Spacer(Modifier.height(16.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                if (primaryTitle != null) {
                    Button(
                        onClick = onPrimary,
                        shape = RoundedCornerShape(12.dp),
                        colors = ButtonDefaults.buttonColors(
                            containerColor = DeckBlue,
                            contentColor = Color.White,
                        ),
                    ) { Text(primaryTitle, fontWeight = FontWeight.Bold) }
                }
                Button(
                    onClick = onUnpair,
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = Color(0xFF1C1C22),
                        contentColor = TextSoft,
                    ),
                ) { Text("Unpair", fontWeight = FontWeight.Bold) }
            }
        }
    }
}
