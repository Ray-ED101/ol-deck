package com.rayed.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.data.PairingStore
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentClient
import com.rayed.deck.net.AgentException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private enum class Page(val title: String) { HOME("Home"), SYSTEM("System"), CONTROLS("Controls") }

@Composable
fun DeckApp(store: PairingStore) {
    var pairing by remember { mutableStateOf(store.load()) }
    val current = pairing
    if (current == null) {
        PairingScreen { paired ->
            store.save(paired)
            pairing = paired
        }
    } else {
        Panel(current) {
            store.clear()
            pairing = null
        }
    }
}

@Composable
private fun Panel(pairing: Pairing, onUnpaired: () -> Unit) {
    val client = remember(pairing.baseUrl) { AgentClient(pairing.baseUrl) }
    val scope = rememberCoroutineScope()
    var state by remember { mutableStateOf<DeckState?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var failures by remember { mutableIntStateOf(0) }
    var retryNonce by remember { mutableIntStateOf(0) }
    var page by remember { mutableStateOf(Page.HOME) }
    var feedback by remember { mutableStateOf<String?>(null) }
    var confirmUnpair by remember { mutableStateOf(false) }

    // Poll about once a second forever; a sleeping PC or dropped Wi-Fi just
    // becomes the disconnected screen, then recovers by itself.
    LaunchedEffect(pairing, retryNonce) {
        while (true) {
            try {
                state = withContext(Dispatchers.IO) { client.state(pairing.token) }
                error = null
                failures = 0
            } catch (e: AgentException) {
                error = e.message
                failures++
            }
            delay(1_000)
        }
    }
    LaunchedEffect(feedback) {
        if (feedback != null) {
            delay(2_600)
            feedback = null
        }
    }

    fun runAction(id: String, title: String) {
        scope.launch {
            feedback = try {
                val message = withContext(Dispatchers.IO) { client.action(pairing.token, id) }
                message.ifBlank { "$title sent to the PC" }
            } catch (e: AgentException) {
                e.message
            }
        }
    }

    fun setVolume(level: Int) {
        scope.launch {
            try {
                withContext(Dispatchers.IO) { client.setVolume(pairing.token, level) }
            } catch (e: AgentException) {
                feedback = e.message
            }
        }
    }

    fun unpair() {
        scope.launch {
            // Best effort: even if the PC is unreachable, this phone forgets it.
            try {
                withContext(Dispatchers.IO) { client.unpair(pairing.token) }
            } catch (_: AgentException) {
                // The local pairing is cleared either way below.
            }
            onUnpaired()
        }
    }

    val connected = state != null && failures < 3
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        Column(Modifier.fillMaxSize().padding(horizontal = 18.dp, vertical = 12.dp)) {
            Row(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Wordmark()
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(
                        Modifier
                            .size(8.dp)
                            .clip(CircleShape)
                            .background(if (connected) DeckGreen else DeckPink),
                    )
                    Spacer(Modifier.width(7.dp))
                    Text(
                        listOf(
                            state?.hostName?.ifBlank { pairing.hostName } ?: pairing.hostName,
                            if (connected) "Connected" else "Disconnected",
                        ).filter { it.isNotBlank() }.joinToString(" · "),
                        color = TextMuted,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Spacer(Modifier.width(14.dp))
                    Text(
                        "Unpair",
                        color = TextMuted,
                        fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { confirmUnpair = true }
                            .padding(horizontal = 6.dp, vertical = 4.dp),
                    )
                }
            }
            Spacer(Modifier.height(10.dp))
            Box(Modifier.weight(1f).fillMaxWidth()) {
                val snapshot = state
                when {
                    snapshot == null && error == null -> CenteredMessage(
                        title = "Connecting…",
                        body = "Looking for the agent at ${pairing.baseUrl}",
                        primaryTitle = null,
                        onPrimary = {},
                        onUnpair = { confirmUnpair = true },
                    )
                    snapshot == null || failures >= 3 -> CenteredMessage(
                        title = "PC disconnected",
                        body = (error ?: "The agent stopped answering.") +
                            "\n\nRetrying every second. Wake the PC, check the agent " +
                            "window is still open, or pair again if its address changed.",
                        primaryTitle = "Retry now",
                        onPrimary = { retryNonce++ },
                        onUnpair = { confirmUnpair = true },
                    )
                    else -> when (page) {
                        Page.HOME -> HomePage(snapshot, ::runAction, ::setVolume)
                        Page.SYSTEM -> SystemPage(snapshot)
                        Page.CONTROLS -> ControlsPage(snapshot, ::runAction)
                    }
                }
            }
            Spacer(Modifier.height(10.dp))
            Row(
                Modifier
                    .align(Alignment.CenterHorizontally)
                    .clip(CircleShape)
                    .background(Color(0xE61C1C22))
                    .border(1.dp, CardBorder, CircleShape)
                    .padding(4.dp),
                horizontalArrangement = Arrangement.spacedBy(2.dp),
            ) {
                Page.entries.forEach { entry ->
                    val selected = page == entry
                    Box(
                        Modifier
                            .clip(CircleShape)
                            .background(if (selected) Color.White else Color.Transparent)
                            .clickable { page = entry }
                            .padding(horizontal = 20.dp, vertical = 7.dp),
                    ) {
                        Text(
                            entry.title,
                            color = if (selected) Color.Black else TextMuted,
                            fontSize = 13.sp,
                            fontWeight = FontWeight.Bold,
                        )
                    }
                }
            }
        }
        feedback?.let { message ->
            Box(
                Modifier
                    .align(Alignment.BottomCenter)
                    .padding(bottom = 62.dp)
                    .clip(CircleShape)
                    .background(Color(0xF22A2A32))
                    .border(1.dp, CardBorder, CircleShape)
                    .padding(horizontal = 16.dp, vertical = 8.dp),
            ) {
                Text(
                    message,
                    color = Color.White,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }

    if (confirmUnpair) {
        AlertDialog(
            onDismissRequest = { confirmUnpair = false },
            containerColor = Color(0xFF16161C),
            title = { Text("Unpair this PC?", color = Color.White, fontWeight = FontWeight.Bold) },
            text = {
                Text(
                    "The phone forgets the PC and its token is revoked when the PC " +
                        "can be reached. You can pair again with a fresh code.",
                    color = TextMuted,
                )
            },
            confirmButton = {
                TextButton(onClick = {
                    confirmUnpair = false
                    unpair()
                }) { Text("Unpair", color = DeckPink, fontWeight = FontWeight.Bold) }
            },
            dismissButton = {
                TextButton(onClick = { confirmUnpair = false }) {
                    Text("Cancel", color = TextSoft)
                }
            },
        )
    }
}
