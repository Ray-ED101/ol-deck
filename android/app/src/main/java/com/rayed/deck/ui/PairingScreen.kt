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
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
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
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentAddress
import com.rayed.deck.net.AgentClient
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.DEFAULT_PORT
import com.rayed.deck.net.isValidPairingCode
import com.rayed.deck.net.parseHostPort
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/**
 * Portrait setup screens (first name, pairing) share this scrollable,
 * keyboard-aware column; only the panel itself is landscape.
 */
@Composable
fun SetupColumn(content: @Composable () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(Modifier.fillMaxSize().background(tokens.background)) {
        Column(
            Modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState())
                .imePadding()
                .padding(horizontal = 24.dp, vertical = 36.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
        ) {
            Column(Modifier.widthIn(max = 420.dp).fillMaxWidth()) { content() }
        }
    }
}

@Composable
fun PairingScreen(
    firstName: String,
    initial: AgentAddress?,
    notice: String? = null,
    onPaired: (Pairing) -> Unit,
) {
    // Prefilled with the last IP and port paired with, never the code.
    var host by remember { mutableStateOf(initial?.host.orEmpty()) }
    var port by remember { mutableStateOf((initial?.port ?: DEFAULT_PORT).toString()) }
    var code by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    fun pair() {
        val address = parseHostPort(host, port)
        when {
            address == null -> error =
                "That does not look like a PC address. Use the IP and port shown " +
                "by the agent, like 192.168.0.10 and 8767."
            !isValidPairingCode(code) -> error = "Enter the 6-digit code shown on the PC."
            else -> {
                busy = true
                error = null
                scope.launch {
                    try {
                        val (token, hostName) = withContext(Dispatchers.IO) {
                            AgentClient(address.baseUrl, Build.MODEL).pair(code, Build.MODEL ?: "Android")
                        }
                        onPaired(Pairing(address.baseUrl, token, hostName))
                    } catch (e: AgentException) {
                        error = e.message
                    } finally {
                        busy = false
                    }
                }
            }
        }
    }

    SetupColumn {
        Wordmark(firstName)
        Spacer(Modifier.height(18.dp))
        Text(
            "Pair with your PC",
            color = Color.White,
            fontSize = 30.sp,
            fontWeight = FontWeight.Bold,
        )
        Spacer(Modifier.height(8.dp))
        Text(
            "Run the ol. deck agent on the PC, keep both devices on the same " +
                "home Wi-Fi, then enter the IP, port and 6-digit code it shows.",
            color = TextMuted,
            fontSize = 14.sp,
            lineHeight = 20.sp,
        )
        if (notice != null) {
            // Why the panel sent the user back here, said plainly above
            // the boxes, which still hold the last IP and port.
            Spacer(Modifier.height(12.dp))
            Text(
                notice,
                color = DeckPink,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                lineHeight = 18.sp,
            )
        }
        Spacer(Modifier.height(20.dp))
        DeckCard(Modifier.fillMaxWidth(), bordered = true) {
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Column(Modifier.weight(1f)) {
                    CardLabel("PC IP address")
                    Spacer(Modifier.height(6.dp))
                    DeckField(
                        value = host,
                        onValueChange = { host = it },
                        placeholder = "192.168.0.10",
                        keyboardType = KeyboardType.Uri,
                        enabled = !busy,
                    )
                }
                Column(Modifier.width(104.dp)) {
                    CardLabel("Port")
                    Spacer(Modifier.height(6.dp))
                    DeckField(
                        value = port,
                        onValueChange = { input ->
                            port = input.filter { it.isDigit() }.take(5)
                        },
                        placeholder = DEFAULT_PORT.toString(),
                        keyboardType = KeyboardType.Number,
                        enabled = !busy,
                    )
                }
            }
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
            PrimaryButton(
                title = if (busy) "Pairing\u2026" else "Pair",
                busy = busy,
                enabled = !busy,
                onClick = ::pair,
            )
        }
        Spacer(Modifier.height(14.dp))
        Text(
            "Home network only. The agent uses plain HTTP on your LAN, so never " +
                "port-forward it or pair on untrusted Wi-Fi.",
            color = TextMuted,
            fontSize = 12.sp,
            lineHeight = 17.sp,
        )
    }
}

@Composable
fun PrimaryButton(title: String, busy: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Button(
        onClick = onClick,
        enabled = enabled,
        modifier = Modifier.fillMaxWidth().height(48.dp),
        shape = RoundedCornerShape(12.dp),
        colors = ButtonDefaults.buttonColors(
            containerColor = tokens.accent,
            contentColor = tokens.onAccent,
            disabledContainerColor = tokens.surfaceMuted,
            disabledContentColor = TextMuted,
        ),
    ) {
        if (busy) {
            CircularProgressIndicator(
                color = tokens.onAccent,
                strokeWidth = 2.dp,
                modifier = Modifier.height(18.dp).width(18.dp),
            )
            Spacer(Modifier.width(10.dp))
        }
        Text(title, fontSize = 15.sp, fontWeight = FontWeight.Bold)
    }
}

@Composable
fun DeckField(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    keyboardType: KeyboardType,
    enabled: Boolean,
    capitalization: KeyboardCapitalization = KeyboardCapitalization.None,
    // A note is the one field with real lines in it, so it alone gets
    // a return key and room to show a few of them; every other field
    // here is a name, a code or an address, and stays one line.
    multiline: Boolean = false,
) {
    val tokens = LocalDeckTokens.current
    OutlinedTextField(
        value = value,
        onValueChange = onValueChange,
        placeholder = { Text(placeholder, color = TextMuted) },
        singleLine = !multiline,
        minLines = if (multiline) 3 else 1,
        maxLines = if (multiline) 6 else 1,
        enabled = enabled,
        keyboardOptions = KeyboardOptions(
            keyboardType = keyboardType,
            capitalization = capitalization,
        ),
        shape = RoundedCornerShape(10.dp),
        modifier = Modifier.fillMaxWidth(),
        colors = OutlinedTextFieldDefaults.colors(
            focusedTextColor = Color.White,
            unfocusedTextColor = Color.White,
            disabledTextColor = TextMuted,
            focusedBorderColor = tokens.accent,
            unfocusedBorderColor = Color(0x33FFFFFF),
            disabledBorderColor = Color(0x1FFFFFFF),
            focusedContainerColor = tokens.field,
            unfocusedContainerColor = tokens.field,
            disabledContainerColor = tokens.field,
            cursorColor = tokens.accent,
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
    val tokens = LocalDeckTokens.current
    Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
        DeckCard(Modifier.width(420.dp), bordered = true) {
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
                            containerColor = tokens.accent,
                            contentColor = Color.White,
                        ),
                    ) { Text(primaryTitle, fontWeight = FontWeight.Bold) }
                }
                Button(
                    onClick = onUnpair,
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = tokens.surfaceMuted,
                        contentColor = TextSoft,
                    ),
                ) { Text("Unpair", fontWeight = FontWeight.Bold) }
            }
        }
    }
}
