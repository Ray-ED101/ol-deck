package com.rayed.deck.ui

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Slider
import androidx.compose.material3.SliderDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.net.parseGitHubRepo
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DEFAULT_CRITICAL_ARGB
import com.rayed.deck.util.DEFAULT_WARNING_ARGB
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.IDLE_DIM_CHOICES
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.MAX_FIRST_NAME_LENGTH
import com.rayed.deck.util.NetworkRateUnit
import com.rayed.deck.util.PanelLayouts
import com.rayed.deck.util.key
import com.rayed.deck.util.startPageIndex
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.colourChannel
import com.rayed.deck.util.formatHexColour
import com.rayed.deck.util.idleDimLabel
import com.rayed.deck.util.isValidFirstName
import com.rayed.deck.util.parseHexColour
import com.rayed.deck.util.withColourChannel

/**
 * Panel settings as a full-screen portrait screen, like pairing:
 * opening it turns the phone upright (util/PanelLogic.kt), and Save,
 * Cancel or Back returns to the landscape panel. The panel stays
 * composed underneath the whole time, so its page, connection and
 * polling are untouched, and the manifest keeps the activity across
 * the rotation, so this draft survives turning either way. Idle
 * dimming is held while this is open, and the keyboard pushes the
 * scrollable middle up with Save always in reach.
 *
 * Everything is a draft until Save, appearance included, so a
 * half-chosen grid, a mistyped name or a colour thought better of can
 * simply be cancelled (the top-processes sort is tapped in its own
 * card instead, and stored at once, so it is never part of this draft).
 *
 * Tiles are not here any more. The layout editor is the one place to
 * add, remove, move and resize them, so a picker and order arrows in
 * Settings would only be a second, worse editor; the old selections
 * were migrated into the first saved layout.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsScreen(
    firstName: String,
    settings: PanelSettings,
    layouts: PanelLayouts,
    networkRateUnit: NetworkRateUnit,
    onEditLayout: () -> Unit,
    onDismiss: () -> Unit,
    onSave: (String, PanelSettings, NetworkRateUnit) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var name by remember { mutableStateOf(firstName) }
    var idleMinutes by remember { mutableIntStateOf(settings.idleDimMinutes) }
    var use24Hour by remember { mutableStateOf(settings.use24HourClock) }
    var showSeconds by remember { mutableStateOf(settings.showClockSeconds) }
    var githubRepo by remember { mutableStateOf(settings.githubRepo) }
    var accent by remember { mutableStateOf(settings.accent) }
    // The PC editor's custom accent, carried in the draft whole: an
    // unrelated Save keeps it, and only tapping a preset clears it.
    var customAccent by remember { mutableStateOf(settings.customAccent) }
    var theme by remember { mutableStateOf(settings.theme) }
    var corners by remember { mutableStateOf(settings.cardCorners) }
    var textSize by remember { mutableStateOf(settings.textSize) }
    // The effective start page: a deleted choice shows the page the
    // panel really opens on, never a chip that is no longer there.
    val effectiveStartKey = layouts.pageKeys()[
        startPageIndex(layouts, settings.startPage, settings.startPageId)
    ]
    var startPage by remember {
        mutableStateOf(
            PanelPage.entries.firstOrNull { it.key() == effectiveStartKey }
                ?: settings.startPage,
        )
    }
    var startPageId by remember {
        mutableStateOf(effectiveStartKey.takeIf { layouts.extraPages.any { page -> page.id == it } })
    }
    var pageCycle by remember { mutableStateOf(settings.pageCycleEnabled) }
    // This phone's own choice, saved beside the draft but never in
    // the synced settings it carries.
    var rateUnit by remember { mutableStateOf(networkRateUnit) }
    var showBattery by remember { mutableStateOf(settings.showHeaderBattery) }
    var showPcName by remember { mutableStateOf(settings.showHeaderPcName) }
    var showConnection by remember { mutableStateOf(settings.showHeaderConnection) }
    var dimLevel by remember { mutableStateOf(settings.idleDimLevel) }
    var alertThreshold by remember { mutableStateOf(settings.alertThreshold) }
    var showDate by remember { mutableStateOf(settings.showClockDate) }
    var showGitHubCi by remember { mutableStateOf(settings.showGitHubCi) }
    var warningColour by remember { mutableStateOf(settings.warningColour) }
    var criticalColour by remember { mutableStateOf(settings.criticalColour) }
    // Which stress colour's picker is open, one at a time.
    var editingStress by remember { mutableStateOf<String?>(null) }
    var error by remember { mutableStateOf<String?>(null) }

    fun save() {
        val repo = githubRepo.trim()
        when {
            !isValidFirstName(name) -> error =
                "Enter a first name of up to $MAX_FIRST_NAME_LENGTH characters."
            repo.isNotEmpty() && parseGitHubRepo(repo) == null -> error =
                "The GitHub repository must be a plain owner/repo, or blank."
            else -> onSave(
                name.trim(),
                PanelSettings(
                    idleDimMinutes = idleMinutes,
                    use24HourClock = use24Hour,
                    showClockSeconds = showSeconds,
                    // Kept as the layout migration's source; the
                    // editor owns tiles now.
                    controlIds = settings.controlIds,
                    homeShortcutIds = settings.homeShortcutIds,
                    githubRepo = parseGitHubRepo(repo)?.toString().orEmpty(),
                    accent = accent,
                    customAccent = customAccent,
                    theme = theme,
                    cardCorners = corners,
                    textSize = textSize,
                    startPage = startPage,
                    startPageId = startPageId,
                    showHeaderBattery = showBattery,
                    showHeaderPcName = showPcName,
                    showHeaderConnection = showConnection,
                    idleDimLevel = dimLevel,
                    alertThreshold = alertThreshold,
                    showClockDate = showDate,
                    showGitHubCi = showGitHubCi,
                    warningColour = warningColour,
                    criticalColour = criticalColour,
                    pageCycleEnabled = pageCycle,
                ),
                rateUnit,
            )
        }
    }

    // Back is Cancel: the draft is dropped, the panel underneath
    // is exactly where it was left.
    BackHandler(onBack = onDismiss)
    Box(
        Modifier
            .fillMaxSize()
            .background(tokens.background)
            // The panel is still composed underneath; no tap in an
            // empty corner here may reach a control behind it.
            .clickable(
                interactionSource = remember { MutableInteractionSource() },
                indication = null,
            ) {}
            .imePadding(),
        contentAlignment = Alignment.TopCenter,
    ) {
        Column(
            Modifier
                .widthIn(max = 520.dp)
                .fillMaxWidth()
                .fillMaxHeight()
                .padding(horizontal = 20.dp, vertical = 20.dp),
        ) {
            Text(
                "Panel settings",
                color = Color.White,
                fontSize = 19.sp,
                fontWeight = FontWeight.Bold,
            )
            Spacer(Modifier.height(10.dp))
            Column(
                Modifier.weight(1f).verticalScroll(rememberScrollState()),
            ) {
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
                Spacer(Modifier.height(22.dp))
                CardLabel("Appearance")
                Spacer(Modifier.height(10.dp))
                Text("Accent colour", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    FlowRow(
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                        modifier = Modifier.weight(1f),
                    ) {
                        AccentColour.entries.forEach { choice ->
                            Box(
                                Modifier
                                    .size(36.dp)
                                    .clip(CircleShape)
                                    .background(Color(choice.argb))
                                    .border(
                                        if (customAccent == null && accent == choice) {
                                            3.dp
                                        } else {
                                            1.dp
                                        },
                                        // A white ring on the white swatch would say nothing.
                                        when {
                                            customAccent != null || accent != choice ->
                                                tokens.cardBorder
                                            choice == AccentColour.WHITE -> TextMuted
                                            else -> Color.White
                                        },
                                        CircleShape,
                                    )
                                    .selectable(
                                        selected = customAccent == null && accent == choice,
                                        role = Role.RadioButton,
                                    ) {
                                        accent = choice
                                        customAccent = null
                                    }
                                    .semantics { contentDescription = "${choice.label} accent" },
                            )
                        }
                        // The editor's colour itself, while it is the
                        // accent: shown and selected, never silently
                        // dropped by opening this screen.
                        customAccent?.let { custom ->
                            Box(
                                Modifier
                                    .size(36.dp)
                                    .clip(CircleShape)
                                    .background(Color(custom))
                                    .border(3.dp, TextMuted, CircleShape)
                                    .selectable(
                                        selected = true,
                                        role = Role.RadioButton,
                                    ) {}
                                    .semantics {
                                        contentDescription =
                                            "Custom accent ${formatHexColour(custom)}"
                                    },
                            )
                        }
                    }
                    Text(
                        customAccent?.let { "Custom ${formatHexColour(it)}" }
                            ?: accent.label,
                        color = TextSoft,
                        fontSize = 13.sp,
                        fontWeight = FontWeight.Bold,
                    )
                }
                Spacer(Modifier.height(6.dp))
                Text(
                    "Graphs, sliders, selected states and the page dot. " +
                        "Applies on Save.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                Spacer(Modifier.height(14.dp))
                Text("Stress colours", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(6.dp))
                Text(
                    "The parts of the CPU graph that were stressed, memory " +
                        "and storage at those levels, and the sustained-load " +
                        "banner. Any colour; applies on Save.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                StressColourRow(
                    label = "Warning",
                    detail = "75% to 89%",
                    argb = warningColour,
                    defaultArgb = DEFAULT_WARNING_ARGB,
                    expanded = editingStress == "warning",
                    onToggle = {
                        editingStress = if (editingStress == "warning") null else "warning"
                    },
                    onChange = { warningColour = it },
                )
                StressColourRow(
                    label = "Critical",
                    detail = "90% and over",
                    argb = criticalColour,
                    defaultArgb = DEFAULT_CRITICAL_ARGB,
                    expanded = editingStress == "critical",
                    onToggle = {
                        editingStress = if (editingStress == "critical") null else "critical"
                    },
                    onChange = { criticalColour = it },
                )
                Spacer(Modifier.height(14.dp))
                Text("Theme", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(DeckThemeChoice.entries, theme, { it.label }) { theme = it }
                Spacer(Modifier.height(14.dp))
                Text("Card corners", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(CardCorners.entries, corners, { it.label }) { corners = it }
                Spacer(Modifier.height(14.dp))
                Text("Text size", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(PanelTextSize.entries, textSize, { it.label }) { textSize = it }
                Spacer(Modifier.height(22.dp))
                CardLabel("Panel")
                Spacer(Modifier.height(10.dp))
                Text("Start page", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    PanelPage.entries
                        .filter { it.key() in layouts.pageKeys() }
                        .forEach { choice ->
                            ChoiceChip(
                                layouts.pageName(choice.key()),
                                startPageId == null && startPage == choice,
                            ) {
                                startPage = choice
                                startPageId = null
                            }
                        }
                    layouts.extraPages.forEach { page ->
                        ChoiceChip(page.name, startPageId == page.id) { startPageId = page.id }
                    }
                }
                Spacer(Modifier.height(6.dp))
                Text(
                    "The page the panel opens on next time; saving never moves " +
                        "the page you are on.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                ToggleRow("Cycle pages", pageCycle) { pageCycle = it }
                Text(
                    "On, swiping past the last page wraps to the first. " +
                        "Off, the first and last pages are hard ends.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                ToggleRow("Phone battery in header", showBattery) { showBattery = it }
                ToggleRow("PC name in header", showPcName) { showPcName = it }
                ToggleRow("Connection status in header", showConnection) { showConnection = it }
                Spacer(Modifier.height(14.dp))
                Text("Network speed", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(NetworkRateUnit.entries, rateUnit, { it.label }) { rateUnit = it }
                Spacer(Modifier.height(6.dp))
                Text(
                    "Mb/s is the unit connections are sold in; MB/s is a " +
                        "download's own figure, eight times smaller. " +
                        "Every network rate on this phone follows it.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                Spacer(Modifier.height(18.dp))
                CardLabel("Dim when untouched")
                Spacer(Modifier.height(8.dp))
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    IDLE_DIM_CHOICES.forEach { minutes ->
                        ChoiceChip(idleDimLabel(minutes), idleMinutes == minutes) {
                            idleMinutes = minutes
                        }
                    }
                }
                Spacer(Modifier.height(14.dp))
                Text("Dim level", color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(IdleDimLevel.entries, dimLevel, { it.label }) { dimLevel = it }
                Spacer(Modifier.height(18.dp))
                CardLabel("Sustained load alert")
                Spacer(Modifier.height(8.dp))
                ChoiceFlow(AlertThreshold.entries, alertThreshold, { it.label }) { alertThreshold = it }
                Spacer(Modifier.height(6.dp))
                Text(
                    "Sounded and said once when CPU or memory stays at that " +
                        "level for 30 seconds, gone in 10 seconds; silent " +
                        "mode stays silent, and Off never shows it.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                Spacer(Modifier.height(18.dp))
                CardLabel("Clock")
                Spacer(Modifier.height(8.dp))
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                ) {
                    ChoiceChip("12-hour", !use24Hour) { use24Hour = false }
                    ChoiceChip("24-hour", use24Hour) { use24Hour = true }
                }
                ToggleRow("Seconds", showSeconds) { showSeconds = it }
                ToggleRow("Date", showDate) { showDate = it }
                Spacer(Modifier.height(18.dp))
                CardLabel("Layout")
                Spacer(Modifier.height(8.dp))
                Button(
                    onClick = onEditLayout,
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = tokens.accent,
                        contentColor = tokens.onAccent,
                    ),
                ) { Text("Edit layout", fontWeight = FontWeight.Bold) }
                Spacer(Modifier.height(6.dp))
                Text(
                    "Drag, resize, remove and add tiles on every page, " +
                        "including your own action, stat, note and PC app " +
                        "tiles. The phone turns landscape for it; unsaved " +
                        "settings here stay as they are.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                Spacer(Modifier.height(18.dp))
                CardLabel("GitHub CI (optional)")
                ToggleRow("Show on Clock card", showGitHubCi) { showGitHubCi = it }
                DeckField(
                    value = githubRepo,
                    onValueChange = {
                        githubRepo = it
                        error = null
                    },
                    placeholder = "owner/repo",
                    keyboardType = KeyboardType.Uri,
                    enabled = true,
                )
                Spacer(Modifier.height(6.dp))
                Text(
                    "One public repository. The phone asks GitHub for its latest " +
                        "Actions run at most every 5 minutes, with no sign-in or " +
                        "token, and shows it on the Clock card. Blank turns it off; " +
                    "hiding it keeps the repository and stops the fetching.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
            }
            Spacer(Modifier.height(10.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    error.orEmpty(),
                    color = DeckPink,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                    modifier = Modifier.weight(1f),
                )
                TextButton(onClick = onDismiss) {
                    Text("Cancel", color = TextSoft, fontWeight = FontWeight.SemiBold)
                }
                Spacer(Modifier.width(8.dp))
                Button(
                    onClick = ::save,
                    shape = RoundedCornerShape(12.dp),
                    colors = ButtonDefaults.buttonColors(
                        containerColor = tokens.accent,
                        contentColor = tokens.onAccent,
                    ),
                ) { Text("Save", fontWeight = FontWeight.Bold) }
            }
        }
    }
}

@Composable
private fun ChoiceChip(label: String, selected: Boolean, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .clip(RoundedCornerShape(10.dp))
            .background(if (selected) tokens.accent else Color(0x14FFFFFF))
            .border(1.dp, tokens.cardBorder, RoundedCornerShape(10.dp))
            .selectable(selected = selected, role = Role.RadioButton, onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 11.dp),
    ) {
        Text(
            label,
            color = if (selected) tokens.onAccent else TextSoft,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold,
            maxLines = 1,
        )
    }
}

/** One choice from a fixed list, chips wrapping to the portrait width. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun <T> ChoiceFlow(
    entries: List<T>,
    selected: T,
    label: (T) -> String,
    onSelect: (T) -> Unit,
) {
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        entries.forEach { entry ->
            ChoiceChip(label(entry), selected == entry) { onSelect(entry) }
        }
    }
}

/** A labelled switch, the whole row tall enough for one thumb. */
@Composable
private fun ToggleRow(label: String, checked: Boolean, onChange: (Boolean) -> Unit) {
    val tokens = LocalDeckTokens.current
    Row(
        // The whole row is the target, not the switch alone.
        Modifier.fillMaxWidth().clickable { onChange(!checked) }
            .padding(vertical = 4.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            label,
            color = TextSoft,
            fontSize = 13.sp,
            modifier = Modifier.weight(1f),
        )
        Switch(
            checked = checked,
            onCheckedChange = onChange,
            colors = SwitchDefaults.colors(
                checkedThumbColor = tokens.onAccent,
                checkedTrackColor = tokens.accent,
                uncheckedThumbColor = TextSoft,
                uncheckedTrackColor = tokens.surfaceMuted,
                uncheckedBorderColor = Color.Transparent,
            ),
        )
    }
}

/** Starting points only; the sliders and hex field reach every colour. */
private val STRESS_PRESETS = listOf(
    0xFFFF9F0AL, 0xFFFF453AL, 0xFFFFD60AL, 0xFFFF6482L,
    0xFFBF5AF2L, 0xFF2997FFL, 0xFF30D158L, 0xFFFFFFFFL,
)

/**
 * One stress colour: its swatch and hex, and while open a picker of
 * presets, red/green/blue sliders and a hex field, all editing the
 * same draft colour. Hex that is not #RRGGBB is said so and never
 * applied, so the draft always holds a real colour; no valid colour
 * is refused, however dark.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun StressColourRow(
    label: String,
    detail: String,
    argb: Long,
    defaultArgb: Long,
    expanded: Boolean,
    onToggle: () -> Unit,
    onChange: (Long) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var hex by remember(label) { mutableStateOf(formatHexColour(argb)) }
    fun apply(colour: Long) {
        hex = formatHexColour(colour)
        onChange(colour)
    }
    Row(
        Modifier.fillMaxWidth().clickable(onClick = onToggle).padding(vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Box(
            Modifier
                .size(36.dp)
                .clip(CircleShape)
                .background(Color(argb))
                .border(1.dp, tokens.cardBorder, CircleShape)
                .semantics { contentDescription = "$label stress colour" },
        )
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(label, color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.SemiBold)
            Text(
                "$detail · ${formatHexColour(argb)}",
                color = TextMuted,
                fontSize = 12.sp,
            )
        }
        Text(
            if (expanded) "Done" else "Change",
            color = tokens.accent,
            fontSize = 13.sp,
            fontWeight = FontWeight.Bold,
        )
    }
    if (!expanded) return
    FlowRow(
        horizontalArrangement = Arrangement.spacedBy(10.dp),
        verticalArrangement = Arrangement.spacedBy(10.dp),
    ) {
        STRESS_PRESETS.forEach { preset ->
            Box(
                Modifier
                    .size(32.dp)
                    .clip(CircleShape)
                    .background(Color(preset))
                    .border(
                        if (argb == preset) 3.dp else 1.dp,
                        if (argb == preset) Color.White else tokens.cardBorder,
                        CircleShape,
                    )
                    .clickable { apply(preset) }
                    .semantics {
                        contentDescription = "$label ${formatHexColour(preset)}"
                    },
            )
        }
    }
    listOf("Red" to 16, "Green" to 8, "Blue" to 0).forEach { (name, shift) ->
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(name, color = TextMuted, fontSize = 12.sp, modifier = Modifier.width(44.dp))
            Slider(
                value = colourChannel(argb, shift).toFloat(),
                onValueChange = { apply(withColourChannel(argb, shift, it.toInt())) },
                valueRange = 0f..255f,
                colors = SliderDefaults.colors(
                    thumbColor = Color.White,
                    activeTrackColor = tokens.accent,
                    inactiveTrackColor = tokens.surfaceMuted,
                ),
                modifier = Modifier.weight(1f),
            )
            Text(
                colourChannel(argb, shift).toString(),
                color = TextMuted,
                fontSize = 12.sp,
                modifier = Modifier.width(32.dp),
            )
        }
    }
    DeckField(
        value = hex,
        onValueChange = { typed ->
            hex = typed
            parseHexColour(typed)?.let(onChange)
        },
        placeholder = "#FF9F0A",
        keyboardType = KeyboardType.Text,
        enabled = true,
    )
    val note = when {
        parseHexColour(hex) == null -> "Use #RRGGBB; the colour above is unchanged."
        listOf(16, 8, 0).all { colourChannel(argb, it) < 70 } ->
            "Very dark on these themes, but yours to choose."
        else -> null
    }
    note?.let {
        Spacer(Modifier.height(6.dp))
        Text(it, color = TextMuted, fontSize = 12.sp, lineHeight = 16.sp)
    }
    if (argb != defaultArgb) {
        TextButton(onClick = { apply(defaultArgb) }) {
            Text(
                "Reset to ${formatHexColour(defaultArgb)}",
                color = TextSoft,
                fontWeight = FontWeight.SemiBold,
            )
        }
    }
    Spacer(Modifier.height(8.dp))
}
