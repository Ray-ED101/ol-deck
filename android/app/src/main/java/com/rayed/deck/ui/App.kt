package com.rayed.deck.ui

import android.app.Activity
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ActivityInfo
import android.os.BatteryManager
import android.os.Build
import android.os.SystemClock
import android.view.MotionEvent
import android.view.WindowManager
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
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import com.rayed.deck.MainActivity
import com.rayed.deck.data.PairingStore
import com.rayed.deck.data.PanelConfig
import com.rayed.deck.data.PanelConfigSyncDecision
import com.rayed.deck.data.SyncMark
import com.rayed.deck.data.canonicalPanelConfig
import com.rayed.deck.data.isPanelConfigUnsupported
import com.rayed.deck.data.panelConfigHash
import com.rayed.deck.data.panelConfigSyncDecision
import com.rayed.deck.data.TileLogoStore
import com.rayed.deck.data.decodeLogoPng
import com.rayed.deck.model.Actions
import com.rayed.deck.model.DeckState
import com.rayed.deck.model.Pairing
import com.rayed.deck.model.PcApp
import com.rayed.deck.net.ACTION_FOLLOW_UP_MS
import com.rayed.deck.net.AgentClient
import com.rayed.deck.net.AgentException
import com.rayed.deck.net.ArtworkFetchTracker
import com.rayed.deck.net.CiRun
import com.rayed.deck.net.GITHUB_CI_INTERVAL_MS
import com.rayed.deck.net.PcAppIconTracker
import com.rayed.deck.net.StateRefreshGate
import com.rayed.deck.net.VolumeCoalescer
import com.rayed.deck.net.fetchLatestCiRun
import com.rayed.deck.net.isRevokedPairing
import com.rayed.deck.net.parseGitHubRepo
import com.rayed.deck.net.pollDelayMs
import com.rayed.deck.util.DeckOrientation
import com.rayed.deck.util.IdleDimmer
import com.rayed.deck.util.IdleTouch
import com.rayed.deck.util.OPTIMISTIC_TOGGLE_TIMEOUT_MS
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PendingToggle
import com.rayed.deck.util.PhoneBattery
import com.rayed.deck.util.ProcessSort
import com.rayed.deck.util.SustainedAlert
import com.rayed.deck.util.SustainedAlertTracker
import com.rayed.deck.util.deckOrientation
import com.rayed.deck.util.defaultPanelLayouts
import com.rayed.deck.util.interpolatedPositionMs
import com.rayed.deck.util.mediaIdentity
import com.rayed.deck.util.mediaSwitchCount
import com.rayed.deck.util.mediaTimeline
import com.rayed.deck.util.pageDots
import com.rayed.deck.util.panelPageIndex
import com.rayed.deck.util.pendingToggleAfterFailure
import com.rayed.deck.util.pendingToggleAfterTap
import com.rayed.deck.util.phoneBattery
import com.rayed.deck.util.reconciledPendingToggle
import com.rayed.deck.util.sustainedAlertText
import com.rayed.deck.util.tileLogoIds
import com.rayed.deck.util.usedPercent
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
fun DeckApp(store: PairingStore) {
    var pairing by remember { mutableStateOf(store.load()) }
    var firstName by remember { mutableStateOf(store.firstName()) }
    // Why the panel came back to pairing, when the PC removed this phone.
    var pairingNotice by remember { mutableStateOf<String?>(null) }
    // Owned here, not by the panel, so appearance covers the setup
    // screens too and a re-pairing keeps what settings last saved.
    var settings by remember { mutableStateOf(store.panelSettings()) }
    val initialProcessSort = remember { store.processSort() }
    // Here, because opening settings is what turns the phone portrait.
    var settingsOpen by remember { mutableStateOf(false) }
    // The layout, apart from settings in storage and here too: the
    // editor saves it whole, Settings Save never touches it.
    var layouts by remember { mutableStateOf(store.panelLayouts(settings)) }
    var editorOpen by remember { mutableStateOf(false) }
    val current = pairing
    val name = firstName
    // The editor-sync mark for this PC alone; another address, or a
    // fresh pairing, starts with none (data/PairingStore.kt).
    val initialSyncMark = remember(current?.baseUrl) {
        current?.let { store.syncMark(it.baseUrl) } ?: SyncMark()
    }

    // Portrait while typing and in settings, landscape for the panel alone.
    // The manifest lists orientation and screen size under configChanges, so
    // this rotates the same activity in place: no recreation, no state loss,
    // and the requested orientation only changes when the screen does.
    val activity = LocalContext.current as? Activity
    val orientation = when (
        deckOrientation(name != null, current != null, settingsOpen, editorOpen)
    ) {
        DeckOrientation.LANDSCAPE -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
        DeckOrientation.PORTRAIT -> ActivityInfo.SCREEN_ORIENTATION_PORTRAIT
    }
    SideEffect {
        if (activity != null && activity.requestedOrientation != orientation) {
            activity.requestedOrientation = orientation
        }
    }

    DeckAppearance(settings) {
        when {
            // Asked once, including after upgrading a paired v0.1 install;
            // the stored pairing is untouched either way.
            name == null -> NameScreen { entered ->
                store.saveFirstName(entered)
                firstName = entered
            }
            current == null -> PairingScreen(name, store.lastAddress(), pairingNotice) { paired ->
                store.save(paired)
                pairingNotice = null
                pairing = paired
            }
            else -> Panel(
                current,
                name,
                settings,
                initialProcessSort,
                settingsOpen,
                layouts,
                editorOpen,
                initialSyncMark,
                onSettingsOpenChange = { settingsOpen = it },
                onEditorOpenChange = { editorOpen = it },
                onLayoutsSaved = {
                    store.savePanelLayouts(it)
                    layouts = it
                },
                onProcessSortSaved = { store.saveProcessSort(it) },
                onSyncMarkSaved = { store.saveSyncMark(current.baseUrl, it) },
                onSyncedConfigApplied = { config, mark ->
                    // Stored whole first, then shown whole: name,
                    // layout, settings and the mark move together.
                    store.saveSyncedConfig(current.baseUrl, config, mark)
                    settings = config.settings
                    layouts = config.layout
                    firstName = config.name
                },
                onSettingsSaved = { editedName, edited ->
                    store.saveFirstName(editedName)
                    store.savePanelSettings(edited)
                    settings = edited
                    firstName = editedName
                },
                onUnpaired = {
                    store.clear()
                    pairing = null
                },
                onRevoked = {
                    // The token is gone for good; the first name and the last
                    // IP and port stay, so pairing again is one fresh code.
                    store.clear()
                    pairingNotice =
                        "This phone was removed on the PC. Pair again with a new code."
                    pairing = null
                },
            )
        }
    }
}

@Composable
private fun Panel(
    pairing: Pairing,
    firstName: String,
    settings: PanelSettings,
    initialProcessSort: ProcessSort,
    settingsOpen: Boolean,
    layouts: PanelLayouts,
    editorOpen: Boolean,
    initialSyncMark: SyncMark,
    onSettingsOpenChange: (Boolean) -> Unit,
    onEditorOpenChange: (Boolean) -> Unit,
    onLayoutsSaved: (PanelLayouts) -> Unit,
    onProcessSortSaved: (ProcessSort) -> Unit,
    onSyncMarkSaved: (SyncMark) -> Unit,
    onSyncedConfigApplied: (PanelConfig, SyncMark) -> Unit,
    onSettingsSaved: (String, PanelSettings) -> Unit,
    onUnpaired: () -> Unit,
    onRevoked: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    val client = remember(pairing.baseUrl) { AgentClient(pairing.baseUrl, Build.MODEL) }
    val scope = rememberCoroutineScope()
    var state by remember { mutableStateOf<DeckState?>(null) }
    var error by remember { mutableStateOf<String?>(null) }
    var failures by remember { mutableIntStateOf(0) }
    var retryNonce by remember { mutableIntStateOf(0) }
    // System, Home, Controls; swiping is the only way between them
    // (util/PanelLogic.kt). The start page is read once, here, so
    // changing it in settings never yanks the panel mid-session: it
    // applies the next time the panel opens.
    val pagerState = rememberPagerState(
        initialPage = panelPageIndex(settings.startPage),
        pageCount = { PanelPage.entries.size },
    )
    // How many fingers are on a volume slider right now, so the pager
    // never steals a drag (see Pages.kt). Counted, not one boolean:
    // Volume may sit on a page more than once, and a card going away
    // must not clear a drag another card is still holding. Each card
    // reports its own finger on the change only.
    var volumeDrags by remember { mutableIntStateOf(0) }
    // The same, for fingers on a media seek bar.
    var seekDrags by remember { mutableIntStateOf(0) }
    var feedback by remember { mutableStateOf<String?>(null) }
    var confirmUnpair by remember { mutableStateOf(false) }
    // The panel owns the confirmations and settings too, so idle dimming
    // knows whenever a dialog is on screen.
    var confirmControl by remember { mutableStateOf<String?>(null) }
    // The media-source picker too, for the same reason. It only ever
    // opens over two or more reported sessions, and a choice on its
    // way to the PC holds the switch shut so two picks cannot race.
    var mediaPickerOpen by remember { mutableStateOf(false) }
    var mediaSwitchPending by remember { mutableStateOf(false) }
    // Moved on a switch, so the seek bar forgets the old session's
    // drag and grace in the same frame (ui/MediaProgress.kt).
    var mediaGraceEpoch by remember { mutableIntStateOf(0) }
    // When the last good poll arrived, so the media bar interpolates
    // from a real report and every new poll corrects it.
    var receivedAtMs by remember { mutableLongStateOf(SystemClock.uptimeMillis()) }
    val alertTracker = remember { SustainedAlertTracker(settings.alertThreshold.percent) }
    var visibleAlerts by remember { mutableStateOf<List<SustainedAlert>>(emptyList()) }
    // When the next showing alert dismisses itself; stable across
    // polls of the same episodes (util/SustainedAlert.kt).
    var alertAutoDismissAtMs by remember { mutableStateOf<Long?>(null) }
    val revoked = remember(pairing.baseUrl) { mutableStateOf(false) }
    // The one cached cover, with the id it belongs to; a track whose
    // artwork failed or has not arrived yet keeps the gradient.
    val artwork = remember(pairing.baseUrl) {
        mutableStateOf<Pair<String, ImageBitmap>?>(null)
    }
    val artworkTracker = remember(pairing.baseUrl) { ArtworkFetchTracker() }
    // Tapped in its card and stored at once, apart from the settings
    // settings draft until Save.
    var processSort by remember { mutableStateOf(initialProcessSort) }
    // What a tap asked for and the PC has not reported yet, so the icon
    // changes with the finger and a stale poll cannot snap it back
    // (util/OptimisticState.kt). The panel owns both, because mute can
    // be tapped from three places and they must never disagree.
    var pendingPlaying by remember { mutableStateOf<PendingToggle?>(null) }
    var pendingMuted by remember { mutableStateOf<PendingToggle?>(null) }
    var toggleSequence by remember { mutableLongStateOf(0L) }
    // Actions on their way to the PC, counted so a repeated tap stays
    // lit until its own answer; the pages light the tapped control.
    var pendingActionCounts by remember { mutableStateOf<Map<String, Int>>(emptyMap()) }
    val refreshGate = remember(pairing.baseUrl) { StateRefreshGate() }
    var pcApps by remember(pairing.baseUrl) { mutableStateOf<PcAppsState>(PcAppsState.Loading) }
    var pendingPcApps by remember { mutableStateOf<Set<String>>(emptySet()) }
    var commands by remember(pairing.baseUrl) {
        mutableStateOf<CommandsState>(CommandsState.Loading)
    }
    var pendingCommands by remember { mutableStateOf<Set<String>>(emptySet()) }
    // Real logos, two kinds: the PC's extracted icons in memory by
    // opaque app id, asked once per app rather than on a poll
    // (net/PcAppIcons.kt), and images picked on the phone in private
    // storage by the id a layout stores (data/TileLogoStore.kt).
    val appContext = LocalContext.current.applicationContext
    val logoStore = remember { TileLogoStore(appContext) }
    val alertSound = remember { AlertSound(appContext) }
    var customLogos by remember { mutableStateOf<Map<String, ImageBitmap>>(emptyMap()) }
    var pcAppIcons by remember(pairing.baseUrl) {
        mutableStateOf<Map<String, ImageBitmap>>(emptyMap())
    }
    val pcAppIconTracker = remember(pairing.baseUrl) { PcAppIconTracker() }
    // The report the editor was opened over, frozen: polling carries
    // on underneath, but nothing churns under a dragging finger.
    var editorContext by remember { mutableStateOf<TileContext?>(null) }
    var followUpSequence by remember { mutableLongStateOf(0L) }

    /** A 401 ends the pairing once, however many calls were in flight. */
    fun handleRevoked() {
        if (!revoked.value) {
            revoked.value = true
            onRevoked()
        }
    }

    /** One state fetch, with every consequence of what it says. */
    suspend fun fetchStateOnce() {
        try {
            val fresh = withContext(Dispatchers.IO) { client.state(pairing.token) }
            val nowMs = SystemClock.uptimeMillis()
            // A report that caught up with a tap, or a new track, ends
            // that tap's grace; a stale one inside it changes nothing.
            pendingPlaying = reconciledPendingToggle(
                pendingPlaying,
                fresh.media.isPlaying,
                nowMs,
                mediaIdentity(fresh.media.title, fresh.media.artist),
            )
            pendingMuted = reconciledPendingToggle(
                pendingMuted,
                fresh.volume.muted,
                nowMs,
                null,
            )
            state = fresh
            receivedAtMs = nowMs
            visibleAlerts = alertTracker.update(
                receivedAtMs,
                fresh.cpuPercent,
                usedPercent(fresh.memory.usedBytes, fresh.memory.totalBytes),
            )
            // Once per new episode, one sound even when both metrics
            // raise in this poll; the same episode never sounds again.
            if (alertTracker.drainNewlyRaised().isNotEmpty()) alertSound.play()
            alertAutoDismissAtMs = alertTracker.nextAutoDismissAtMs()
            error = null
            failures = 0
        } catch (e: AgentException) {
            if (e.isRevokedPairing) {
                handleRevoked()
                return
            }
            error = e.message
            failures++
            if (failures >= 3) {
                // A PC that stopped answering was not observed hot
                // for thirty continuous seconds.
                alertTracker.reset()
                visibleAlerts = emptyList()
                alertAutoDismissAtMs = null
            }
        }
    }

    /**
     * State, through the one gate: the poll tick, a tap's immediate
     * refresh and its follow-up can wish at once, and at most one
     * fetch runs with one more queued behind it (net/StateRefresh.kt).
     */
    suspend fun refreshState() {
        if (!refreshGate.request()) return
        try {
            do {
                fetchStateOnce()
            } while (refreshGate.complete())
        } finally {
            refreshGate.abandon()
        }
    }

    /**
     * After a successful tap: state at once, and one short follow-up
     * for a PC that needs a moment to report a media change. A newer
     * tap replaces the follow-up still waiting, so taps never stack
     * up refreshes, and nothing polls hard beyond it.
     */
    fun refreshAfterAction(followUp: Boolean = true) {
        scope.launch { refreshState() }
        if (!followUp) return
        followUpSequence++
        val sequence = followUpSequence
        scope.launch {
            delay(ACTION_FOLLOW_UP_MS)
            if (sequence == followUpSequence) refreshState()
        }
    }

    // A tap the PC never confirms stops outvoting it when the grace
    // ends, even if no poll has landed since.
    LaunchedEffect(pendingPlaying) {
        val pending = pendingPlaying ?: return@LaunchedEffect
        delay(OPTIMISTIC_TOGGLE_TIMEOUT_MS)
        if (pendingPlaying?.sequence == pending.sequence) pendingPlaying = null
    }
    // Ten seconds from its own raising, a banner dismisses itself,
    // on this timer rather than whenever the next poll lands. The key
    // is the deadline itself, which polls of the same episodes never
    // move, so recomposition and one-second updates cannot restart it;
    // a metric joining later keeps its own later deadline behind this
    // one. Polling carries on dimmed and under settings or the editor,
    // so the sound can play in all three, with the banner dimmed or
    // behind the open screen and gone in ten seconds either way.
    LaunchedEffect(alertAutoDismissAtMs) {
        val deadline = alertAutoDismissAtMs ?: return@LaunchedEffect
        delay((deadline - SystemClock.uptimeMillis()).coerceAtLeast(0L))
        visibleAlerts = alertTracker.expire(SystemClock.uptimeMillis())
        alertAutoDismissAtMs = alertTracker.nextAutoDismissAtMs()
    }
    LaunchedEffect(pendingMuted) {
        val pending = pendingMuted ?: return@LaunchedEffect
        delay(OPTIMISTIC_TOGGLE_TIMEOUT_MS)
        if (pendingMuted?.sequence == pending.sequence) pendingMuted = null
    }

    // Idle dimming, panel only: after the chosen untouched minutes (five
    // unless settings changed it) the window goes very dim but not black,
    // polling carries on and the screen
    // stays on, and the first touch only wakes it. The rules are pure
    // (util/IdleDimmer.kt); here the activity hands over every touch
    // before Compose sees it, which is what guarantees the waking
    // gesture cannot reach a control, the slider or the pager.
    val activity = LocalContext.current as? MainActivity
    val idleDimmer = remember { IdleDimmer(SystemClock.uptimeMillis(), settings.idleTimeoutMs) }
    val dimmed = remember { mutableStateOf(false) }
    val dialogOpen = confirmUnpair || confirmControl != null || settingsOpen ||
        mediaPickerOpen || editorOpen
    DisposableEffect(activity) {
        activity?.panelTouchInterceptor = { event ->
            val touch = idleTouch(event.actionMasked)
            if (touch == null) {
                false
            } else {
                val consumed = idleDimmer.onTouch(touch, event.eventTime)
                dimmed.value = idleDimmer.isDimmed
                consumed
            }
        }
        onDispose {
            activity?.panelTouchInterceptor = null
            setWindowBrightness(activity, WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE)
        }
    }
    LaunchedEffect(dialogOpen) {
        while (true) {
            // An open dialog holds the timer at zero, so the panel never
            // dims under settings or a confirmation.
            dimmed.value = idleDimmer.update(SystemClock.uptimeMillis(), dialogOpen)
            delay(IDLE_TICK_MS)
        }
    }
    LaunchedEffect(dimmed.value, activity, settings.idleDimLevel) {
        setWindowBrightness(
            activity,
            if (dimmed.value) {
                settings.idleDimLevel.brightness
            } else {
                WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
            },
        )
    }

    // A source ending while the picker is open can leave no choice
    // worth making; the dialog closes rather than offering one row
    // and Auto, and the card carries on with the PC's report.
    LaunchedEffect(state?.mediaSessions, mediaPickerOpen) {
        if (mediaPickerOpen && mediaSwitchCount(state?.mediaSessions) == null) {
            mediaPickerOpen = false
        }
    }

    // This phone's own battery for the header: the sticky broadcast
    // Android already keeps, no permission, and nothing shown when it
    // reports no battery.
    val context = LocalContext.current
    var battery by remember { mutableStateOf<PhoneBattery?>(null) }
    DisposableEffect(context) {
        val filter = IntentFilter(Intent.ACTION_BATTERY_CHANGED)
        battery = context.registerReceiver(null, filter)?.let(::batteryFromIntent)
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(received: Context?, intent: Intent?) {
                if (intent != null) battery = batteryFromIntent(intent)
            }
        }
        ContextCompat.registerReceiver(
            context,
            receiver,
            filter,
            ContextCompat.RECEIVER_NOT_EXPORTED,
        )
        onDispose { context.unregisterReceiver(receiver) }
    }

    // The optional GitHub CI line: only for a repository the user typed,
    // asked at most every five minutes, and every failure keeps the last
    // answer (or none). It runs beside the PC polling, never in its way.
    val ciRepo = remember(settings.githubRepo, settings.showGitHubCi) {
        // Hidden means not fetched either; the saved repository stays.
        if (settings.showGitHubCi) parseGitHubRepo(settings.githubRepo) else null
    }
    var ciRun by remember { mutableStateOf<CiRun?>(null) }
    LaunchedEffect(ciRepo) {
        ciRun = null
        val repo = ciRepo ?: return@LaunchedEffect
        while (true) {
            withContext(Dispatchers.IO) { fetchLatestCiRun(repo) }?.let { ciRun = it }
            delay(GITHUB_CI_INTERVAL_MS)
        }
    }

    // Poll on a steady one-second period forever, dimmed or not:
    // ticks start a period apart, not a request plus a period apart,
    // and the gate keeps a slow fetch to one request at a time. A
    // sleeping PC or dropped Wi-Fi just becomes the disconnected
    // screen, then recovers by itself. A 401 is different: the PC
    // answered and refused the token, so this phone was removed there
    // and retrying is pointless.
    LaunchedEffect(pairing, retryNonce) {
        while (true) {
            val tickStartedAtMs = SystemClock.uptimeMillis()
            refreshState()
            delay(pollDelayMs(tickStartedAtMs, SystemClock.uptimeMillis()))
        }
    }

    // PC editor sync, beside the poll and never in its way: one check
    // on arrival and then about every two seconds, which is prompt
    // for a Save on either side and nothing like a second poll. The
    // phone uploads only when its document's hash has moved, a pending
    // editor save applies whole and is acknowledged, and every
    // conflict is the pure decision in data/PanelConfigSync.kt. An
    // older agent answers 404 or 405 once and sync stays off for the
    // session; any other failure is silent, because the state poll is
    // already saying honestly whether the PC is there.
    var syncMark by remember(pairing.baseUrl) { mutableStateOf(initialSyncMark) }
    var syncUnsupported by remember(pairing.baseUrl) { mutableStateOf(false) }
    var rejectedSyncHash by remember(pairing.baseUrl) { mutableStateOf<String?>(null) }
    val latestPanelConfig by rememberUpdatedState(
        PanelConfig(firstName, layouts, settings),
    )
    val latestEditingOpen by rememberUpdatedState(settingsOpen || editorOpen)

    /** A revoked pairing or an agent without sync; the rest is silence. */
    fun handleSyncFailure(failure: AgentException) {
        when {
            failure.isRevokedPairing -> handleRevoked()
            isPanelConfigUnsupported(failure.status) -> syncUnsupported = true
        }
    }

    /**
     * One validated editor document on the panel, with everything a
     * Settings Save does: a new alert level starts its own thirty
     * seconds and clears a showing banner, the new dim time runs in
     * full from now and the panel wakes to show what arrived.
     * Appearance, header and cards follow the settings and layout
     * themselves; the start page was read when the panel opened, so
     * it applies next launch and never yanks a swipe.
     */
    fun applySyncedConfig(config: PanelConfig, mark: SyncMark) {
        alertTracker.setThreshold(config.settings.alertThreshold.percent)
        visibleAlerts = emptyList()
        alertAutoDismissAtMs = null
        idleDimmer.setTimeout(config.settings.idleTimeoutMs, SystemClock.uptimeMillis())
        dimmed.value = false
        syncMark = mark
        onSyncedConfigApplied(config, mark)
        feedback = "PC editor changes applied"
    }

    suspend fun carryOutSync(
        decision: PanelConfigSyncDecision,
        config: PanelConfig,
        hash: String,
        mayRetryConflict: Boolean,
    ) {
        when (decision) {
            PanelConfigSyncDecision.Nothing, PanelConfigSyncDecision.Deferred -> Unit
            is PanelConfigSyncDecision.AdoptRevision -> {
                syncMark = SyncMark(decision.revision, decision.hash)
                onSyncMarkSaved(syncMark)
            }
            is PanelConfigSyncDecision.ApplyRemote -> applySyncedConfig(
                decision.config,
                SyncMark(decision.revision, decision.hash),
            )
            is PanelConfigSyncDecision.ApplyPending -> {
                // Applied and stored before the acknowledgement, so a
                // lost ack is only an ack to send again next check.
                applySyncedConfig(
                    decision.config,
                    SyncMark(decision.revision, decision.hash),
                )
                try {
                    withContext(Dispatchers.IO) {
                        client.ackPanelConfig(pairing.token, decision.revision)
                    }
                } catch (e: AgentException) {
                    handleSyncFailure(e)
                }
            }
            is PanelConfigSyncDecision.AckPending -> try {
                withContext(Dispatchers.IO) {
                    client.ackPanelConfig(pairing.token, decision.revision)
                }
            } catch (e: AgentException) {
                handleSyncFailure(e)
            }
            is PanelConfigSyncDecision.Upload -> try {
                val revision = withContext(Dispatchers.IO) {
                    client.uploadPanelConfig(pairing.token, decision.baseRevision, config)
                }
                syncMark = SyncMark(revision, hash)
                onSyncMarkSaved(syncMark)
                rejectedSyncHash = null
            } catch (e: AgentException) {
                when {
                    e.status == 400 -> rejectedSyncHash = hash
                    e.status == 409 && mayRetryConflict -> {
                        // Something moved between the check and the
                        // upload: look once more and carry out what is
                        // true now — a pending save applied, or the
                        // agent's revision adopted as the base of one
                        // more upload. Never a loop.
                        try {
                            val remote = withContext(Dispatchers.IO) {
                                client.panelConfig(pairing.token)
                            }
                            carryOutSync(
                                panelConfigSyncDecision(
                                    syncMark,
                                    hash,
                                    remote,
                                    latestEditingOpen,
                                    rejectedSyncHash,
                                ),
                                config,
                                hash,
                                mayRetryConflict = false,
                            )
                        } catch (again: AgentException) {
                            handleSyncFailure(again)
                        }
                    }
                    else -> handleSyncFailure(e)
                }
            }
        }
    }

    LaunchedEffect(pairing) {
        while (true) {
            if (!syncUnsupported) {
                try {
                    val remote = withContext(Dispatchers.IO) {
                        client.panelConfig(pairing.token)
                    }
                    // What the phone has now, in the form both sides
                    // store, so an unchanged panel hashes unchanged.
                    val config = canonicalPanelConfig(latestPanelConfig)
                    val hash = panelConfigHash(config)
                    carryOutSync(
                        panelConfigSyncDecision(
                            syncMark,
                            hash,
                            remote,
                            latestEditingOpen,
                            rejectedSyncHash,
                        ),
                        config,
                        hash,
                        mayRetryConflict = true,
                    )
                } catch (e: AgentException) {
                    handleSyncFailure(e)
                }
            }
            delay(PANEL_CONFIG_SYNC_INTERVAL_MS)
        }
    }

    // Artwork follows the id in state, off the polling path: fetched
    // only when the id changes to one not cached and not already failed
    // (net/Artwork.kt), decoded downsampled, and any 404, network
    // failure or corrupt image simply leaves the gradient fallback.
    val artworkId = state?.media?.artworkId
    LaunchedEffect(pairing, artworkId) {
        val toFetch = artworkTracker.request(artworkId) ?: return@LaunchedEffect
        try {
            val bytes = withContext(Dispatchers.IO) {
                client.artwork(pairing.token, toFetch)
            }
            val bitmap = withContext(Dispatchers.Default) { decodeArtwork(bytes) }
            if (bitmap == null) {
                artworkTracker.failed(toFetch)
            } else {
                artwork.value = toFetch to bitmap
                artworkTracker.succeeded(toFetch)
            }
        } catch (e: AgentException) {
            if (e.isRevokedPairing) {
                handleRevoked()
            } else {
                artworkTracker.failed(toFetch)
            }
        } catch (e: CancellationException) {
            // The track moved on mid-fetch; the newer id owns the tracker.
            artworkTracker.cancelled(toFetch)
            throw e
        }
    }
    LaunchedEffect(feedback) {
        if (feedback != null) {
            delay(2_600)
            feedback = null
        }
    }

    fun runAction(id: String, title: String) {
        // The icon changes with the finger, before anything is sent:
        // play/pause and mute record what the tap asked for, from
        // whatever was showing, so repeated taps toggle what the user
        // sees. A refusal reverts that tap only.
        val nowMs = SystemClock.uptimeMillis()
        val playingTap = if (id == Actions.MEDIA_PLAY_PAUSE) {
            toggleSequence++
            pendingToggleAfterTap(
                displayed = pendingPlaying?.value ?: state?.media?.isPlaying ?: false,
                nowMs = nowMs,
                identity = mediaIdentity(state?.media?.title, state?.media?.artist),
                sequence = toggleSequence,
            ).also { pendingPlaying = it }
        } else {
            null
        }
        val mutedTap = if (id == Actions.MUTE_VOLUME) {
            toggleSequence++
            pendingToggleAfterTap(
                displayed = pendingMuted?.value ?: state?.volume?.muted ?: false,
                nowMs = nowMs,
                identity = null,
                sequence = toggleSequence,
            ).also { pendingMuted = it }
        } else {
            null
        }
        // And the tapped control lights at once, until the PC answers.
        pendingActionCounts = pendingActionCounts +
            (id to (pendingActionCounts[id] ?: 0) + 1)
        scope.launch {
            try {
                val message = withContext(Dispatchers.IO) { client.action(pairing.token, id) }
                feedback = message.ifBlank { "$title sent to the PC" }
                // Not at the next tick: state now, one follow-up after.
                // Next and previous invent no track meanwhile; the
                // refresh is what brings the real one.
                refreshAfterAction()
            } catch (e: AgentException) {
                playingTap?.let {
                    pendingPlaying = pendingToggleAfterFailure(pendingPlaying, it.sequence)
                }
                mutedTap?.let {
                    pendingMuted = pendingToggleAfterFailure(pendingMuted, it.sequence)
                }
                if (e.isRevokedPairing) handleRevoked() else feedback = e.message
            } finally {
                val remaining = (pendingActionCounts[id] ?: 1) - 1
                pendingActionCounts = if (remaining > 0) {
                    pendingActionCounts + (id to remaining)
                } else {
                    pendingActionCounts - id
                }
            }
        }
    }

    // Live while dragging, without flooding the agent: one request in
    // flight at most, newer levels replace the pending one, a short pause
    // between sends caps the rate, and the level the finger ends on is
    // always sent last (see VolumeCoalescer).
    val volumeCoalescer = remember(pairing.baseUrl) { VolumeCoalescer() }
    var volumeRefreshWanted by remember { mutableStateOf(false) }

    fun setVolume(level: Int, final: Boolean) {
        // Only the level the finger ends on earns a refresh, once its
        // send lands; the drag itself sends levels and asks nothing.
        if (final) volumeRefreshWanted = true
        val first = volumeCoalescer.offer(level) ?: return
        scope.launch {
            var next: Int? = first
            var lastSucceeded = true
            while (next != null) {
                val sending = next
                try {
                    withContext(Dispatchers.IO) { client.setVolume(pairing.token, sending) }
                    lastSucceeded = true
                } catch (e: AgentException) {
                    if (e.isRevokedPairing) {
                        handleRevoked()
                        return@launch
                    }
                    feedback = e.message
                    lastSucceeded = false
                }
                delay(VOLUME_SEND_INTERVAL_MS)
                next = volumeCoalescer.complete(sending)
            }
            if (volumeRefreshWanted) {
                volumeRefreshWanted = false
                // The PC reports volume uncached, so one fetch is the
                // whole answer; no follow-up needed.
                if (lastSucceeded) refreshAfterAction(followUp = false)
            }
        }
    }

    /**
     * One seek on finger-lift; only a refusal is worth a message, and
     * a refusal also puts the bar back where the PC says it is.
     */
    fun seek(positionMs: Long, onFailure: () -> Unit) {
        scope.launch {
            try {
                withContext(Dispatchers.IO) { client.seek(pairing.token, positionMs) }
                refreshAfterAction()
            } catch (e: AgentException) {
                onFailure()
                if (e.isRevokedPairing) handleRevoked() else feedback = e.message
            }
        }
    }

    /**
     * One media-source choice: an opaque id state issued, or null for
     * Auto. Nothing is shown optimistically — the new session's track,
     * timeline and artwork are the PC's to report, and inventing any
     * of them from the picker's one line would be a guess — so a
     * success clears the old session's play/pause and seek graces
     * first, then asks for state at once with the usual follow-up. A
     * refusal (that session has just ended, say) says what the PC
     * said and refreshes too, so the card and the switch settle on
     * the sources that really remain. The artwork follows the new
     * report's id by the rule it always has.
     */
    fun selectMedia(sessionId: String?) {
        if (mediaSwitchPending) return
        mediaPickerOpen = false
        mediaSwitchPending = true
        scope.launch {
            try {
                val message = withContext(Dispatchers.IO) {
                    client.selectMedia(pairing.token, sessionId)
                }
                pendingPlaying = null
                mediaGraceEpoch++
                feedback = message.ifBlank { "Media source updated" }
                refreshAfterAction()
            } catch (e: AgentException) {
                if (e.isRevokedPairing) {
                    handleRevoked()
                } else {
                    feedback = e.message
                    refreshAfterAction()
                }
            } finally {
                mediaSwitchPending = false
            }
        }
    }

    /**
     * One report as the pages should show it: a tap still inside its
     * grace outvotes the stale field it tapped, and nothing else is
     * touched. A pending play/pause also moves the timeline's starting
     * point to the tap, so pausing freezes the bar where the finger
     * found it rather than where the last poll left it, and resuming
     * advances from the tap rather than from that poll.
     */
    fun shownState(snapshot: DeckState): Pair<DeckState, Long> {
        val playing = pendingPlaying
        val muted = pendingMuted
        if (playing == null && muted == null) return snapshot to receivedAtMs
        var media = snapshot.media
        var shownReceivedAtMs = receivedAtMs
        if (playing != null) {
            val timeline = mediaTimeline(media.positionMs, media.durationMs)
            media = media.copy(
                isPlaying = playing.value,
                positionMs = timeline?.let {
                    interpolatedPositionMs(
                        it,
                        snapshot.media.isPlaying,
                        playing.tappedAtMs - receivedAtMs,
                    )
                } ?: media.positionMs,
            )
            shownReceivedAtMs = playing.tappedAtMs
        }
        val volume = if (muted != null) {
            snapshot.volume.copy(muted = muted.value)
        } else {
            snapshot.volume
        }
        return snapshot.copy(media = media, volume = volume) to shownReceivedAtMs
    }

    /**
     * The programs chosen and the commands set up at the PC, asked on
     * arrival, when the editor opens, and then quietly every ten
     * seconds so one removed at the PC stops offering itself. An older
     * agent has no such route and says 404: unsupported, not empty, and
     * the local tiles carry on.
     */
    suspend fun refreshPcApps() {
        try {
            pcApps = PcAppsState.Ready(
                withContext(Dispatchers.IO) { client.pcApps(pairing.token) },
            )
        } catch (e: AgentException) {
            when {
                e.isRevokedPairing -> handleRevoked()
                e.status == 404 -> pcApps = PcAppsState.Unsupported
                pcApps !is PcAppsState.Ready -> pcApps = PcAppsState.Unavailable
            }
        }
    }
    suspend fun refreshCommands() {
        try {
            commands = CommandsState.Ready(
                withContext(Dispatchers.IO) { client.commands(pairing.token) },
            )
        } catch (e: AgentException) {
            when {
                e.isRevokedPairing -> handleRevoked()
                e.status == 404 -> commands = CommandsState.Unsupported
                commands !is CommandsState.Ready -> commands = CommandsState.Unavailable
            }
        }
    }
    LaunchedEffect(pairing, editorOpen) {
        while (true) {
            refreshPcApps()
            refreshCommands()
            delay(PC_APPS_INTERVAL_MS)
        }
    }

    // Picked logos follow the saved layout: the ones it names are
    // read from private storage, a missing or corrupt file simply
    // leaves the drawn or PC icon, and files no saved tile names —
    // replaced, removed or cancelled in the editor — are taken here,
    // where Undo no longer needs them.
    LaunchedEffect(layouts) {
        val keep = layouts.tileLogoIds()
        val loaded = withContext(Dispatchers.IO) {
            logoStore.cleanup(keep)
            keep.filter { it !in customLogos }
                .mapNotNull { id -> logoStore.load(id)?.let { id to it.asImageBitmap() } }
                .toMap()
        }
        customLogos = (customLogos + loaded).filterKeys { it in keep }
    }

    // The programs' real icons, off every polling path: each app the
    // PC reports is asked once, a 404 from an older agent or an app
    // with no icon is remembered for minutes rather than seconds,
    // and a tile added in the editor already has its logo waiting.
    val readyPcAppIds = (pcApps as? PcAppsState.Ready)?.apps?.map { it.id }.orEmpty()
    LaunchedEffect(pairing, readyPcAppIds) {
        if (readyPcAppIds.isEmpty()) return@LaunchedEffect
        pcAppIcons = pcAppIcons.filterKeys { it in readyPcAppIds }
        while (true) {
            val toFetch = pcAppIconTracker.request(
                readyPcAppIds,
                SystemClock.uptimeMillis(),
            )
            try {
                for (appId in toFetch) {
                    try {
                        val bytes = withContext(Dispatchers.IO) {
                            client.pcAppIcon(pairing.token, appId)
                        }
                        val bitmap = withContext(Dispatchers.Default) {
                            decodeLogoPng(bytes)
                        }
                        if (bitmap == null) {
                            pcAppIconTracker.failed(appId, SystemClock.uptimeMillis())
                        } else {
                            pcAppIcons = pcAppIcons + (appId to bitmap.asImageBitmap())
                            pcAppIconTracker.succeeded(appId)
                        }
                    } catch (e: AgentException) {
                        if (e.isRevokedPairing) {
                            toFetch.forEach(pcAppIconTracker::cancelled)
                            handleRevoked()
                            return@LaunchedEffect
                        }
                        pcAppIconTracker.failed(appId, SystemClock.uptimeMillis())
                    }
                }
            } catch (e: CancellationException) {
                // The app list moved on mid-fetch; nothing stays in flight.
                toFetch.forEach(pcAppIconTracker::cancelled)
                throw e
            }
            delay(PC_APP_ICON_CHECK_MS)
        }
    }

    fun launchPcApp(app: PcApp) {
        if (app.id in pendingPcApps) return
        pendingPcApps = pendingPcApps + app.id
        scope.launch {
            try {
                val message = withContext(Dispatchers.IO) {
                    client.launchPcApp(pairing.token, app.id)
                }
                feedback = message.ifBlank { "${app.label} opened on the PC" }
            } catch (e: AgentException) {
                if (e.isRevokedPairing) {
                    handleRevoked()
                } else {
                    // The agent's own words: removed, gone, needs
                    // administrator rights, or would not start.
                    feedback = e.message
                    if (e.status == 404) refreshPcApps()
                }
            } finally {
                pendingPcApps = pendingPcApps - app.id
            }
        }
    }

    fun runCommand(commandId: String, title: String) {
        if (commandId in pendingCommands) return
        pendingCommands = pendingCommands + commandId
        scope.launch {
            try {
                val message = withContext(Dispatchers.IO) {
                    client.runCommand(pairing.token, commandId)
                }
                feedback = message.ifBlank { "$title sent to the PC" }
            } catch (e: AgentException) {
                if (e.isRevokedPairing) {
                    handleRevoked()
                } else {
                    // The agent's own words: removed since the list was
                    // read, or a shortcut that would not run. Never a
                    // success nobody reported.
                    feedback = e.message
                    if (e.status == 404) refreshCommands()
                }
            } finally {
                pendingCommands = pendingCommands - commandId
            }
        }
    }

    /** One report and every callback a tile may need, handed down whole. */
    fun tileContext(shown: DeckState, shownReceivedAtMs: Long): TileContext = TileContext(
        state = shown,
        artwork = artwork.value?.takeIf { it.first == shown.media.artworkId }?.second,
        settings = settings,
        ciRepo = ciRepo,
        ciRun = ciRun,
        receivedAtMs = shownReceivedAtMs,
        battery = battery,
        pcApps = pcApps,
        commands = commands,
        pcAppIcons = pcAppIcons,
        customLogos = customLogos,
        processSort = processSort,
        onProcessSortChange = {
            processSort = it
            onProcessSortSaved(it)
        },
        runAction = ::runAction,
        launchPcApp = ::launchPcApp,
        runCommand = ::runCommand,
        showFeedback = { feedback = it },
        setVolume = ::setVolume,
        onSeek = ::seek,
        onVolumeInteracting = {
            volumeDrags = (volumeDrags + if (it) 1 else -1).coerceAtLeast(0)
        },
        onSeekInteracting = {
            seekDrags = (seekDrags + if (it) 1 else -1).coerceAtLeast(0)
        },
        pendingActions = pendingActionCounts.keys,
        pendingPcApps = pendingPcApps,
        pendingCommands = pendingCommands,
        onConfirmRequest = { confirmControl = it },
        mediaGraceEpoch = mediaGraceEpoch,
        mediaSwitchPending = mediaSwitchPending,
        onMediaSwitchRequest = { mediaPickerOpen = true },
    )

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
    // No picker over the disconnected screen, and none reappearing
    // by itself when the PC comes back.
    LaunchedEffect(connected) {
        if (!connected) mediaPickerOpen = false
    }
    Box(Modifier.fillMaxSize().background(tokens.background)) {
        Column(
            Modifier.fillMaxSize()
                .padding(start = 18.dp, end = 18.dp, top = 4.dp, bottom = 8.dp),
        ) {
            Row(
                Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Wordmark(firstName, fontSize = 15.sp)
                Row(verticalAlignment = Alignment.CenterVertically) {
                    // Battery, PC name and connection can each be
                    // hidden; the gear and Unpair always stay, and a
                    // disconnected PC still gets its full screen below
                    // whatever the header shows.
                    if (settings.showHeaderConnection) {
                        Box(
                            Modifier
                                .size(7.dp)
                                .clip(CircleShape)
                                .background(if (connected) DeckGreen else DeckPink),
                        )
                        Spacer(Modifier.width(7.dp))
                    }
                    val headerText = listOfNotNull(
                        (state?.hostName?.ifBlank { pairing.hostName }
                            ?: pairing.hostName).takeIf { settings.showHeaderPcName },
                        (if (connected) "Connected" else "Disconnected")
                            .takeIf { settings.showHeaderConnection },
                    ).filter { it.isNotBlank() }.joinToString(" \u00b7 ")
                    if (headerText.isNotEmpty()) {
                        Text(
                            headerText,
                            color = TextMuted,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.SemiBold,
                            maxLines = 1,
                            overflow = TextOverflow.Ellipsis,
                            modifier = Modifier.widthIn(max = 240.dp),
                        )
                    }
                    if (settings.showHeaderBattery) {
                        battery?.let {
                            Spacer(Modifier.width(14.dp))
                            PhoneBatteryIndicator(it)
                        }
                    }
                    Spacer(Modifier.width(6.dp))
                    Box(
                        Modifier
                            .size(36.dp)
                            .clip(CircleShape)
                            .semantics { contentDescription = "Panel settings" }
                            .clickable { onSettingsOpenChange(true) },
                        contentAlignment = Alignment.Center,
                    ) {
                        DeckIconImage(DeckIcon.GEAR, TextMuted, Modifier.size(18.dp))
                    }
                    // A proper target for the header's height; a full 48dp
                    // would take its room straight out of the approved grid.
                    Box(
                        Modifier
                            .height(36.dp)
                            .clip(RoundedCornerShape(8.dp))
                            .clickable { confirmUnpair = true }
                            .padding(horizontal = 10.dp),
                        contentAlignment = Alignment.Center,
                    ) {
                        Text(
                            "Unpair",
                            color = TextMuted,
                            fontSize = 11.sp,
                            fontWeight = FontWeight.SemiBold,
                        )
                    }
                }
            }
            Spacer(Modifier.height(4.dp))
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
                            "is still running (its window can be hidden in the tray), " +
                            "or pair again if its address changed.",
                        primaryTitle = "Retry now",
                        onPrimary = { retryNonce++ },
                        onUnpair = { confirmUnpair = true },
                    )
                    else -> {
                        val (shown, shownReceivedAtMs) = shownState(snapshot)
                        HorizontalPager(
                            state = pagerState,
                            // Disabled only while a finger is on the volume
                            // slider or the seek bar, so that drag is theirs alone.
                            userScrollEnabled = volumeDrags == 0 && seekDrags == 0,
                            pageSpacing = 10.dp,
                            beyondViewportPageCount = 1,
                            modifier = Modifier.fillMaxSize(),
                        ) { index ->
                            PanelGrid(
                                layouts.page(PanelPage.entries[index]),
                                tileContext(shown, shownReceivedAtMs),
                                Modifier.fillMaxSize(),
                            )
                        }
                    }
                }
            }
            // No navigation buttons: swiping is the only way between
            // pages, and these dots only say where the swipe landed.
            // The height the pill took is the grid's now.
            Spacer(Modifier.height(6.dp))
            Row(
                Modifier
                    .align(Alignment.CenterHorizontally)
                    .semantics {
                        contentDescription = "Page ${pagerState.currentPage + 1} " +
                            "of ${PanelPage.entries.size}"
                    },
                horizontalArrangement = Arrangement.spacedBy(7.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                pageDots(pagerState.currentPage).forEach { selected ->
                    Box(
                        Modifier
                            .size(7.dp)
                            .clip(CircleShape)
                            .background(
                                if (selected) tokens.accent else Color(0x40FFFFFF),
                            ),
                    )
                }
            }
        }
        if (visibleAlerts.isNotEmpty() && connected) {
            // A compact pill over the grid's top edge: thirty hot seconds
            // said once, sounded once, gone in ten seconds or on Dismiss,
            // and silent until the level clears.
            Row(
                Modifier
                    .align(Alignment.TopCenter)
                    .padding(top = 46.dp)
                    .clip(CircleShape)
                    // Neutral, so a chosen critical colour is never framed in red.
                    .background(Color(0xF21C1C22))
                    .border(1.dp, tokens.critical.copy(alpha = 0.65f), CircleShape)
                    .padding(start = 14.dp, end = 6.dp, top = 4.dp, bottom = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(7.dp).clip(CircleShape).background(tokens.critical))
                Spacer(Modifier.width(8.dp))
                Text(
                    sustainedAlertText(visibleAlerts, settings.alertThreshold.percent ?: 90.0),
                    color = Color.White,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                )
                Spacer(Modifier.width(6.dp))
                Text(
                    "Dismiss",
                    color = TextSoft,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier
                        .clip(CircleShape)
                        .clickable {
                            alertTracker.dismiss(visibleAlerts)
                            visibleAlerts = alertTracker.visible()
                            alertAutoDismissAtMs = alertTracker.nextAutoDismissAtMs()
                        }
                        .padding(horizontal = 10.dp, vertical = 6.dp),
                )
            }
        }
        feedback?.let { message ->
            Box(
                Modifier
                    .align(Alignment.BottomCenter)
                    .padding(bottom = 30.dp)
                    .clip(CircleShape)
                    .background(Color(0xF22A2A32))
                    .border(1.dp, tokens.cardBorder, CircleShape)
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

    confirmControl?.let { actionId ->
        ConfirmControlDialog(
            actionId,
            onDismiss = { confirmControl = null },
            onConfirm = {
                confirmControl = null
                runAction(
                    actionId,
                    Actions.catalogue.firstOrNull { it.id == actionId }?.title ?: "Control",
                )
            },
        )
    }

    if (mediaPickerOpen) {
        // The latest report, not the one the switch was tapped over,
        // and only while it still holds a real choice.
        state?.mediaSessions
            ?.takeIf { mediaSwitchCount(it) != null }
            ?.let { mediaSessions ->
                MediaSessionPicker(
                    mediaSessions,
                    onDismiss = { mediaPickerOpen = false },
                    onSelect = ::selectMedia,
                )
            }
    }

    if (settingsOpen) {
        SettingsScreen(
            firstName,
            settings,
            onEditLayout = {
                // Freeze the report the editor opens over; a PC that
                // is away gets honest shells, not its last numbers.
                editorContext = state?.takeIf { connected }?.let { snapshot ->
                    val (shown, shownReceivedAtMs) = shownState(snapshot)
                    tileContext(shown, shownReceivedAtMs)
                }
                onEditorOpenChange(true)
            },
            onDismiss = { onSettingsOpenChange(false) },
            onSave = { editedName, edited ->
                // A new alert level starts its own thirty seconds;
                // Off clears a banner already showing.
                alertTracker.setThreshold(edited.alertThreshold.percent)
                visibleAlerts = emptyList()
                alertAutoDismissAtMs = null
                // The new dim time runs in full from now, off included.
                idleDimmer.setTimeout(edited.idleTimeoutMs, SystemClock.uptimeMillis())
                dimmed.value = false
                onSettingsOpenChange(false)
                onSettingsSaved(editedName, edited)
            },
        )
    }

    if (editorOpen) {
        LayoutEditor(
            initial = layouts,
            defaults = defaultPanelLayouts(settings.controlIds, settings.homeShortcutIds),
            context = editorContext,
            pcApps = pcApps,
            commands = commands,
            pcAppIcons = pcAppIcons,
            customLogos = customLogos,
            logoStore = logoStore,
            onCustomLogo = { id, image -> customLogos = customLogos + (id to image) },
            onDismiss = { onEditorOpenChange(false) },
            onSave = {
                onLayoutsSaved(it)
                onEditorOpenChange(false)
            },
        )
    }

    if (confirmUnpair) {
        AlertDialog(
            onDismissRequest = { confirmUnpair = false },
            containerColor = tokens.dialog,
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

private const val IDLE_TICK_MS = 1_000L

/** Editor saves change at human speed; two seconds still feels prompt. */
private const val PANEL_CONFIG_SYNC_INTERVAL_MS = 2_000L

/** PC apps and commands change at human speed; ten seconds is plenty. */
private const val PC_APPS_INTERVAL_MS = 10_000L

/** Missing icons are retried in minutes; this only checks the clock. */
private const val PC_APP_ICON_CHECK_MS = 60_000L

private fun setWindowBrightness(activity: Activity?, brightness: Float) {
    val window = activity?.window ?: return
    window.attributes = window.attributes.apply { screenBrightness = brightness }
}

/** MotionEvent actions in the idle timer's terms; hovers are not touches. */
private fun idleTouch(actionMasked: Int): IdleTouch? = when (actionMasked) {
    MotionEvent.ACTION_DOWN -> IdleTouch.DOWN
    MotionEvent.ACTION_POINTER_DOWN -> IdleTouch.POINTER_DOWN
    MotionEvent.ACTION_MOVE -> IdleTouch.MOVE
    MotionEvent.ACTION_POINTER_UP -> IdleTouch.POINTER_UP
    MotionEvent.ACTION_UP -> IdleTouch.UP
    MotionEvent.ACTION_CANCEL -> IdleTouch.CANCEL
    else -> null
}

/** A battery broadcast in the header's terms; unknown stays unknown. */
private fun batteryFromIntent(intent: Intent): PhoneBattery? = phoneBattery(
    level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1),
    scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1),
    charging = intent.getIntExtra(BatteryManager.EXTRA_STATUS, -1) ==
        BatteryManager.BATTERY_STATUS_CHARGING,
)
