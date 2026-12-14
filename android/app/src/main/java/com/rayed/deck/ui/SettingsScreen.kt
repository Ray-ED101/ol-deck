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
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Switch
import androidx.compose.material3.SwitchDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.Actions
import com.rayed.deck.net.parseGitHubRepo
import com.rayed.deck.util.AccentColour
import com.rayed.deck.util.AlertThreshold
import com.rayed.deck.util.CONTROL_TILE_COUNT
import com.rayed.deck.util.CardCorners
import com.rayed.deck.util.DeckThemeChoice
import com.rayed.deck.util.HOME_SHORTCUT_COUNT
import com.rayed.deck.util.IDLE_DIM_CHOICES
import com.rayed.deck.util.IdleDimLevel
import com.rayed.deck.util.MAX_FIRST_NAME_LENGTH
import com.rayed.deck.util.PanelPage
import com.rayed.deck.util.PanelSettings
import com.rayed.deck.util.PanelTextSize
import com.rayed.deck.util.idleDimLabel
import com.rayed.deck.util.isCompleteControlSelection
import com.rayed.deck.util.isCompleteHomeShortcutSelection
import com.rayed.deck.util.isValidFirstName
import com.rayed.deck.util.knownTileIds
import com.rayed.deck.util.moveTileId
import com.rayed.deck.util.panelPageLabel
import com.rayed.deck.util.tileActions
import com.rayed.deck.util.toggleTileId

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
 * [availableActions] is the PC's last word on its fixed actions, or null
 * while disconnected, when the picker claims nothing about the PC. An app
 * the PC does not have — or an agent too old to report it — can still be
 * chosen; its tile just stays disabled until the PC can run it.
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsScreen(
    firstName: String,
    settings: PanelSettings,
    availableActions: Map<String, Boolean>?,
    onDismiss: () -> Unit,
    onSave: (String, PanelSettings) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    var name by remember { mutableStateOf(firstName) }
    var idleMinutes by remember { mutableIntStateOf(settings.idleDimMinutes) }
    var use24Hour by remember { mutableStateOf(settings.use24HourClock) }
    var showSeconds by remember { mutableStateOf(settings.showClockSeconds) }
    // Ordered lists, not sets: the order is the user's, and a draft
    // carries it exactly until Save.
    var controlIds by remember { mutableStateOf(settings.controlIds) }
    var homeShortcutIds by remember { mutableStateOf(settings.homeShortcutIds) }
    var githubRepo by remember { mutableStateOf(settings.githubRepo) }
    var accent by remember { mutableStateOf(settings.accent) }
    var theme by remember { mutableStateOf(settings.theme) }
    var corners by remember { mutableStateOf(settings.cardCorners) }
    var textSize by remember { mutableStateOf(settings.textSize) }
    var startPage by remember { mutableStateOf(settings.startPage) }
    var showBattery by remember { mutableStateOf(settings.showHeaderBattery) }
    var showPcName by remember { mutableStateOf(settings.showHeaderPcName) }
    var showConnection by remember { mutableStateOf(settings.showHeaderConnection) }
    var dimLevel by remember { mutableStateOf(settings.idleDimLevel) }
    var alertThreshold by remember { mutableStateOf(settings.alertThreshold) }
    var showDate by remember { mutableStateOf(settings.showClockDate) }
    var showGitHubCi by remember { mutableStateOf(settings.showGitHubCi) }
    var error by remember { mutableStateOf<String?>(null) }

    fun save() {
        val repo = githubRepo.trim()
        when {
            !isValidFirstName(name) -> error =
                "Enter a first name of up to $MAX_FIRST_NAME_LENGTH characters."
            !isCompleteControlSelection(controlIds) -> error =
                "Choose exactly $CONTROL_TILE_COUNT control tiles."
            !isCompleteHomeShortcutSelection(homeShortcutIds) -> error =
                "Choose exactly $HOME_SHORTCUT_COUNT Home shortcuts."
            repo.isNotEmpty() && parseGitHubRepo(repo) == null -> error =
                "The GitHub repository must be a plain owner/repo, or blank."
            else -> onSave(
                name.trim(),
                PanelSettings(
                    idleDimMinutes = idleMinutes,
                    use24HourClock = use24Hour,
                    showClockSeconds = showSeconds,
                    controlIds = knownTileIds(controlIds),
                    homeShortcutIds = knownTileIds(homeShortcutIds),
                    githubRepo = parseGitHubRepo(repo)?.toString().orEmpty(),
                    accent = accent,
                    theme = theme,
                    cardCorners = corners,
                    textSize = textSize,
                    startPage = startPage,
                    showHeaderBattery = showBattery,
                    showHeaderPcName = showPcName,
                    showHeaderConnection = showConnection,
                    idleDimLevel = dimLevel,
                    alertThreshold = alertThreshold,
                    showClockDate = showDate,
                    showGitHubCi = showGitHubCi,
                ),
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
                                        if (accent == choice) 3.dp else 1.dp,
                                        // A white ring on the white swatch would say nothing.
                                        when {
                                            accent != choice -> tokens.cardBorder
                                            choice == AccentColour.WHITE -> TextMuted
                                            else -> Color.White
                                        },
                                        CircleShape,
                                    )
                                    .selectable(
                                        selected = accent == choice,
                                        role = Role.RadioButton,
                                    ) { accent = choice }
                                    .semantics { contentDescription = "${choice.label} accent" },
                            )
                        }
                    }
                    Text(accent.label, color = TextSoft, fontSize = 13.sp, fontWeight = FontWeight.Bold)
                }
                Spacer(Modifier.height(6.dp))
                Text(
                    "Graphs, sliders, selected states and the page dot. Warning " +
                        "amber and red never change. Applies on Save.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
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
                ChoiceFlow(PanelPage.entries, startPage, { panelPageLabel(it) }) { startPage = it }
                Spacer(Modifier.height(6.dp))
                Text(
                    "The page the panel opens on next time; saving never moves " +
                        "the page you are on.",
                    color = TextMuted,
                    fontSize = 12.sp,
                    lineHeight = 16.sp,
                )
                ToggleRow("Phone battery in header", showBattery) { showBattery = it }
                ToggleRow("PC name in header", showPcName) { showPcName = it }
                ToggleRow("Connection status in header", showConnection) { showConnection = it }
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
                    "Said once when CPU or memory stays at that level for 30 " +
                        "seconds; Off never shows it.",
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
                TilePickerSection(
                    title = "Home shortcuts",
                    count = HOME_SHORTCUT_COUNT,
                    selectedIds = homeShortcutIds,
                    availableActions = availableActions,
                    onChange = {
                        homeShortcutIds = it
                        error = null
                    },
                    onReset = {
                        homeShortcutIds = Actions.defaultHomeShortcutIds
                        error = null
                    },
                )
                Spacer(Modifier.height(18.dp))
                TilePickerSection(
                    title = "Controls tiles",
                    count = CONTROL_TILE_COUNT,
                    selectedIds = controlIds,
                    availableActions = availableActions,
                    onChange = {
                        controlIds = it
                        error = null
                    },
                    onReset = {
                        controlIds = Actions.defaultControlIds
                        error = null
                    },
                )
                Spacer(Modifier.height(10.dp))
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

/**
 * One picker, for the Home shortcuts or the Controls tiles: the fixed
 * catalogue to choose from (a chosen tile wears its place number), then
 * the chosen tiles in order with an arrow each way. Removing a tile
 * keeps the rest in their relative order and a new pick is appended
 * (util/ControlPicker.kt), so the arrows are the only thing that ever
 * rearranges what was arranged. All of it is the screen's draft.
 */
@Composable
private fun TilePickerSection(
    title: String,
    count: Int,
    selectedIds: List<String>,
    availableActions: Map<String, Boolean>?,
    onChange: (List<String>) -> Unit,
    onReset: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Row(
        Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        CardLabel(title)
        Text(
            "Reset to default",
            color = tokens.accent,
            fontSize = 12.sp,
            fontWeight = FontWeight.SemiBold,
            modifier = Modifier
                .clip(RoundedCornerShape(8.dp))
                .clickable { onReset() }
                .padding(horizontal = 8.dp, vertical = 6.dp),
        )
    }
    Spacer(Modifier.height(4.dp))
    Text(
        "${selectedIds.size} of $count chosen. The number is where a tile " +
            "sits; use the arrows under the list to change the order. An " +
            "app not on the PC can still be chosen; its tile stays " +
            "disabled until the PC has it.",
        color = TextMuted,
        fontSize = 12.sp,
        lineHeight = 16.sp,
    )
    Spacer(Modifier.height(10.dp))
    Actions.catalogue.chunked(2).forEach { pair ->
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            pair.forEach { action ->
                val place = selectedIds.indexOf(action.id)
                ControlChoice(
                    title = action.title,
                    icon = controlIcon(action.id, muted = false),
                    selected = place >= 0,
                    place = place.takeIf { it >= 0 }?.plus(1),
                    // At the full count, the rest switch off until one
                    // comes back off.
                    enabled = place >= 0 || selectedIds.size < count,
                    notOnPc = availableActions != null &&
                        availableActions[action.id] != true,
                    modifier = Modifier.weight(1f),
                ) {
                    onChange(toggleTileId(selectedIds, action.id, count))
                }
            }
            if (pair.size == 1) Spacer(Modifier.weight(1f))
        }
        Spacer(Modifier.height(8.dp))
    }
    if (selectedIds.isNotEmpty()) {
        Spacer(Modifier.height(6.dp))
        CardLabel("$title order")
        Spacer(Modifier.height(8.dp))
        tileActions(selectedIds).forEachIndexed { index, action ->
            Row(
                Modifier
                    .fillMaxWidth()
                    .clip(RoundedCornerShape(12.dp))
                    .background(Color(0x0FFFFFFF))
                    .border(1.dp, tokens.cardBorder, RoundedCornerShape(12.dp))
                    .padding(start = 12.dp, end = 6.dp, top = 4.dp, bottom = 4.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    "${index + 1}",
                    color = TextMuted,
                    fontSize = 12.sp,
                    fontWeight = FontWeight.Bold,
                    modifier = Modifier.width(20.dp),
                )
                DeckIconImage(
                    controlIcon(action.id, muted = false),
                    tokens.accentIcon,
                    Modifier.size(20.dp),
                )
                Spacer(Modifier.width(10.dp))
                Text(
                    action.title,
                    color = Color.White,
                    fontSize = 13.sp,
                    fontWeight = FontWeight.SemiBold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                OrderArrow(
                    label = "\u2191",
                    description = "Move ${action.title} earlier",
                    enabled = index > 0,
                ) { onChange(moveTileId(selectedIds, action.id, -1)) }
                OrderArrow(
                    label = "\u2193",
                    description = "Move ${action.title} later",
                    enabled = index < selectedIds.lastIndex,
                ) { onChange(moveTileId(selectedIds, action.id, 1)) }
            }
            Spacer(Modifier.height(6.dp))
        }
    }
}

/** One order arrow; at the end it points to, it is simply off. */
@Composable
private fun OrderArrow(
    label: String,
    description: String,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    Box(
        Modifier
            .size(36.dp)
            .alpha(if (enabled) 1f else 0.3f)
            .clip(RoundedCornerShape(10.dp))
            .background(Color(0x14FFFFFF))
            .semantics { contentDescription = description }
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center,
    ) {
        Text(label, color = TextSoft, fontSize = 16.sp, fontWeight = FontWeight.Bold)
    }
    Spacer(Modifier.width(6.dp))
}

@Composable
private fun ChoiceChip(label: String, selected: Boolean, onClick: () -> Unit) {
    val tokens = LocalDeckTokens.current
    Box(
        Modifier
            .clip(CircleShape)
            .background(if (selected) tokens.accent else Color(0x14FFFFFF))
            .border(1.dp, tokens.cardBorder, CircleShape)
            .selectable(selected = selected, role = Role.RadioButton, onClick = onClick)
            .padding(horizontal = 15.dp, vertical = 8.dp),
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

@Composable
private fun ControlChoice(
    title: String,
    icon: DeckIcon,
    selected: Boolean,
    place: Int?,
    enabled: Boolean,
    notOnPc: Boolean,
    modifier: Modifier,
    onToggle: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Row(
        modifier
            .alpha(if (enabled) 1f else 0.38f)
            .clip(RoundedCornerShape(14.dp))
            .background(if (selected) tokens.accentContainer else Color(0x0FFFFFFF))
            .border(
                1.dp,
                if (selected) tokens.accent else tokens.cardBorder,
                RoundedCornerShape(14.dp),
            )
            .toggleable(
                value = selected,
                enabled = enabled,
                role = Role.Checkbox,
                onValueChange = { onToggle() },
            )
            .padding(horizontal = 10.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        DeckIconImage(icon, tokens.accentIcon, Modifier.size(22.dp))
        Spacer(Modifier.width(10.dp))
        Column(Modifier.weight(1f)) {
            Text(
                title,
                color = Color.White,
                fontSize = 13.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
            if (notOnPc) {
                Text("Not on PC", color = DeckAmber, fontSize = 10.sp, maxLines = 1)
            }
        }
        Box(
            Modifier
                .size(22.dp)
                .clip(CircleShape)
                .background(if (selected) tokens.accent else Color.Transparent)
                .border(1.dp, if (selected) tokens.accent else TextMuted, CircleShape),
            contentAlignment = Alignment.Center,
        ) {
            if (selected && place != null) {
                // Its place in the order, not just a tick.
                Text("$place", color = tokens.onAccent, fontSize = 12.sp, fontWeight = FontWeight.Bold)
            }
        }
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
        Modifier.fillMaxWidth().padding(vertical = 2.dp),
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
