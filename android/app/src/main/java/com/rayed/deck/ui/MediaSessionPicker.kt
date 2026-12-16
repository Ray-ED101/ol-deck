package com.rayed.deck.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.rayed.deck.model.MediaSessionState
import com.rayed.deck.model.MediaSessionsState
import com.rayed.deck.util.MediaSessionMark
import com.rayed.deck.util.isMediaAutoChecked
import com.rayed.deck.util.mediaSessionMark
import com.rayed.deck.util.mediaSessionSubtitle

/**
 * Which media source the card shows, when the PC has more than one.
 * The panel owns this dialog, as it does the confirmations, so idle
 * dimming holds its timer while it is on screen; a dialog is its own
 * window over the landscape panel, so it neither fights the pager nor
 * changes the orientation, and the list scrolls inside it on a short
 * phone rather than growing past the screen.
 *
 * The check is the choice, never just the picture: Auto carries it
 * while the mode is Auto, with the session Auto landed on marked
 * "Showing" and unchecked, and a pinned session carries it itself
 * (util/MediaSessions.kt). Picking a row closes the dialog and hands
 * the panel an opaque id state issued, or null for Auto; nothing here
 * invents a source, and the card itself only changes when the PC's
 * next report says so.
 */
@Composable
fun MediaSessionPicker(
    mediaSessions: MediaSessionsState,
    onDismiss: () -> Unit,
    onSelect: (String?) -> Unit,
) {
    val tokens = LocalDeckTokens.current
    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = tokens.dialog,
        shape = RoundedCornerShape(12.dp),
        title = {
            Text("Media source", color = Color.White, fontWeight = FontWeight.Bold)
        },
        text = {
            Column(
                Modifier
                    .heightIn(max = 264.dp)
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(7.dp),
            ) {
                MediaSourceRow(
                    title = "Auto",
                    subtitle = "Follows what's playing, stays when paused",
                    checked = isMediaAutoChecked(mediaSessions),
                    showing = false,
                    description = "Auto. Follows what's playing, stays when paused",
                ) { onSelect(null) }
                mediaSessions.sessions.forEach { session ->
                    val mark = mediaSessionMark(mediaSessions, session)
                    MediaSourceRow(
                        title = session.appName,
                        subtitle = mediaSessionSubtitle(session),
                        checked = mark == MediaSessionMark.PINNED,
                        showing = mark == MediaSessionMark.SHOWING,
                        session = session,
                        description = listOf(
                            session.appName,
                            mediaSessionSubtitle(session),
                            if (session.isPlaying) "Playing" else "Paused",
                        ).joinToString(". ") + when (mark) {
                            MediaSessionMark.SHOWING -> ". Showing now"
                            MediaSessionMark.PINNED -> ". Pinned"
                            MediaSessionMark.NONE -> ""
                        },
                    ) { onSelect(session.id) }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text("Cancel", color = TextSoft)
            }
        },
    )
}

/**
 * One source, tall enough for a thumb: its name and what it is
 * playing, playing or paused said in words as well as colour, and
 * the check only on the choice itself.
 */
@Composable
private fun MediaSourceRow(
    title: String,
    subtitle: String,
    checked: Boolean,
    showing: Boolean,
    description: String,
    session: MediaSessionState? = null,
    onClick: () -> Unit,
) {
    val tokens = LocalDeckTokens.current
    Row(
        Modifier
            .fillMaxWidth()
            .clip(RoundedCornerShape(tokens.innerRadius))
            .background(if (checked) tokens.accentContainer else Color(0x0FFFFFFF))
            .border(
                1.dp,
                if (checked) tokens.accent else tokens.cardBorder,
                RoundedCornerShape(tokens.innerRadius),
            )
            .semantics { contentDescription = description }
            .selectable(selected = checked, role = Role.RadioButton, onClick = onClick)
            .padding(horizontal = 12.dp, vertical = 9.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    title,
                    color = Color.White,
                    fontSize = 14.sp,
                    fontWeight = FontWeight.Bold,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f, fill = false),
                )
                if (showing) {
                    Spacer(Modifier.width(8.dp))
                    Text(
                        "Showing",
                        color = tokens.accent,
                        fontSize = 10.sp,
                        fontWeight = FontWeight.Bold,
                        maxLines = 1,
                    )
                }
            }
            Text(
                subtitle,
                color = TextMuted,
                fontSize = 11.sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis,
            )
        }
        if (session != null) {
            Spacer(Modifier.width(10.dp))
            Box(
                Modifier
                    .size(7.dp)
                    .clip(CircleShape)
                    .background(if (session.isPlaying) DeckGreen else TextMuted),
            )
            Spacer(Modifier.width(6.dp))
            Text(
                if (session.isPlaying) "Playing" else "Paused",
                color = TextSoft,
                fontSize = 11.sp,
                fontWeight = FontWeight.SemiBold,
                maxLines = 1,
            )
        }
        Spacer(Modifier.width(10.dp))
        Box(
            Modifier
                .size(22.dp)
                .clip(CircleShape)
                .background(if (checked) tokens.accent else Color.Transparent)
                .border(1.dp, if (checked) tokens.accent else TextMuted, CircleShape),
            contentAlignment = Alignment.Center,
        ) {
            if (checked) {
                DeckIconImage(DeckIcon.CHECK, tokens.onAccent, Modifier.size(13.dp))
            }
        }
    }
}
