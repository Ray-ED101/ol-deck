package com.rayed.deck.ui

import android.app.Activity
import android.content.pm.ActivityInfo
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
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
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
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.data.PairingStore
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.Pairing
import com.rayed.deck.net.AgentClient
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.VolumeCoalescer
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private enum class Page(val title: String) { HOME("Home"), SYSTEM("System"), CONTROLS("Controls") }

@Composable
fun DeckApp(store: PairingStore) {
    var pairing by remember { mutableStateOf(store.load()) }
    var firstName by remember { mutableStateOf(store.firstName()) }
    val current = pairing
    val name = firstName

    // Portrait while typing (first name, pairing), landscape for the panel.
    // The manifest lists orientation and screen size under configChanges, so
    // this rotates the same activity in place: no recreation, no state loss,
    // and the requested orientation only changes when the screen does.
    val activity = LocalContext.current as? Activity
    val orientation = if (name != null && current != null) {
        ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
    } else {
        ActivityInfo.SCREEN_ORIENTATION_PORTRAIT
    }
    SideEffect {
        if (activity != null && activity.requestedOrientation != orientation) {
            activity.requestedOrientation = orientation
        }
    }

    when {
        // Asked once, including after upgrading a paired v0.1 install;
        // the stored pairing is untouched either way.
        name == null -> NameScreen { entered ->
            store.saveFirstName(entered)
            firstName = entered
        }
        current == null -> PairingScreen(name, store.lastAddress()) { paired ->
            store.save(paired)
            pairing = paired
        }
        else -> Panel(current, name) {
            store.clear()
            pairing = null
        }
    }
}

@Composable
private fun Panel(pairing: Pairing, firstName: String, onUnpaired: () -> Unit) {
    val client = remember(pairing.baseUrl) { AgentClient(pairing.baseUrl) }
    val scope = rememberCoroutineScope()
    var state by remember { mutableStateOf<DeckState?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var failures by remember { mutableIntStateOf(0) }
    var retryNonce by remember { mutableIntStateOf(0) }
    val pagerState = rememberPagerState(pageCount = { Page.entries.size })
    // True from the moment a finger lands on the volume slider until it
    // lifts, so the pager never steals that drag (see Pages.kt).
    var volumeInteracting by remember { mutableStateOf(false) }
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

    // Live while dragging, without flooding the agent: one request in
    // flight at most, newer levels replace the pending one, a short pause
    // between sends caps the rate, and the level the finger ends on is
    // always sent last (see VolumeCoalescer).
    val volumeCoalescer = remember(pairing.baseUrl) { VolumeCoalescer() }

    fun setVolume(level: Int) {
        val first = volumeCoalescer.offer(level) ?: return
        scope.launch {
            var next: Int? = first
            while (next != null) {
                val sending = next
                try {
                    withContext(Dispatchers.IO) { client.setVolume(pairing.token, sending) }
                } catch (e: AgentException) {
                    feedback = e.message
                }
                delay(VOLUME_SEND_INTERVAL_MS)
                next = volumeCoalescer.complete(sending)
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
        Column(
            Modifier.fillMaxSize()
                .padding(start = 18.dp, end = 18.dp, top = 6.dp, bottom = 12.dp),
        ) {
            Row(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Wordmark(firstName, fontSize = 15.sp)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Box(
                        Modifier
                            .size(7.dp)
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
                        fontSize = 11.sp,
                        fontWeight = FontWeight.SemiBold,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                    Spacer(Modifier.width(14.dp))
                    Text(
                        "Unpair",
                        color = TextMuted,
                        fontSize = 11.sp,
                        fontWeight = FontWeight.SemiBold,
                        modifier = Modifier
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { confirmUnpair = true }
                            .padding(horizontal = 6.dp, vertical = 2.dp),
                    )
                }
            }
            Spacer(Modifier.height(6.dp))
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
                    else -> HorizontalPager(
                        state = pagerState,
                        // Disabled only while a finger is on the volume
                        // slider, so that drag is the slider's alone.
                        userScrollEnabled = !volumeInteracting,
                        pageSpacing = 10.dp,
                        beyondViewportPageCount = 1,
                        modifier = Modifier.fillMaxSize(),
                    ) { index ->
                        when (Page.entries[index]) {
                            Page.HOME -> HomePage(
                                snapshot,
                                ::runAction,
                                ::setVolume,
                                volumeInteracting,
                            ) { volumeInteracting = it }
                            Page.SYSTEM -> SystemPage(snapshot)
                            Page.CONTROLS -> ControlsPage(snapshot, ::runAction)
                        }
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
                Page.entries.forEachIndexed { index, entry ->
                    // The pager is the one source of truth, so swiping and
                    // the nav pill can never disagree.
                    val selected = pagerState.currentPage == index
                    Box(
                        Modifier
                            .clip(CircleShape)
                            .background(if (selected) Color.White else Color.Transparent)
                            .clickable {
                                scope.launch { pagerState.animateScrollToPage(index) }
                            }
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
                    "The phone forgets the pairing token, which is revoked when " +
                        "the PC can be reached. The last IP and port stay filled " +
                        "in, so you can pair again with a fresh code.",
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

/** Minimum pause between live volume sends; a drag still feels instant. */
private const val VOLUME_SEND_INTERVAL_MS = 80L
