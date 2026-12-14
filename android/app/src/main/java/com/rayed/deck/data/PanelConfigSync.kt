package com.rayed.deck.data

/**
 * What one editor-sync check should do, decided purely from the mark
 * this phone kept, the hash of what it has now, and what the agent
 * just said. The panel (ui/App.kt) only carries the decision out, so
 * every conflict below is unit tested without a phone or a PC.
 *
 * The semantics, in order:
 *
 * A pending editor save wins. It was conflict-checked against the
 * revision the editor loaded when it was saved, and the protocol has
 * no way to refuse one, so keeping a phone edit made since would not
 * preserve it — every upload would answer 409 for as long as the
 * pending save stood, and sync would deadlock. A phone edit in the
 * window between the editor save and the next check (or made while
 * the PC was away) is therefore superseded, visibly, and the panel
 * says the PC editor's changes were applied. An invalid pending save
 * is never applied and never acknowledged; it stands until the editor
 * saves something valid over it. A pending revision this phone has
 * already reached is its own acknowledgement lost on the wire, so it
 * is acknowledged again and nothing is reapplied.
 *
 * While Settings or the layout editor is open on the phone, a pending
 * save waits. Applying it under a draft would leave the draft editing
 * a panel that no longer exists, and Save would then quietly take the
 * editor's work back; deferred, it applies whole the moment the
 * screen closes.
 *
 * With nothing pending the phone is the source of truth it started
 * as. An empty agent gets the phone's document at base zero, a local
 * change uploads against the agent's current revision, and an agent
 * rolled back behind the mark is given the phone's document again.
 * The one document that comes the other way is a valid revision newer
 * than the mark while the phone has changed nothing since it synced —
 * a save this phone acknowledged but whose mark did not survive, say
 * — because there is no local edit for it to lose. A clean phone at
 * the agent's own revision does nothing whatever the agent holds, so
 * a document the other side spells differently can never become an
 * upload every two seconds, and a document the agent refused with
 * 400 is not offered again until it changes.
 */
sealed interface PanelConfigSyncDecision {
    data object Nothing : PanelConfigSyncDecision

    /** A valid editor save, waiting for Settings or the editor to close. */
    data object Deferred : PanelConfigSyncDecision

    /** Upload the phone's document against [baseRevision]. */
    data class Upload(val baseRevision: Long) : PanelConfigSyncDecision

    /** Apply a pending editor save whole, then acknowledge [revision]. */
    data class ApplyPending(
        val config: PanelConfig,
        val revision: Long,
        val hash: String,
    ) : PanelConfigSyncDecision

    /** Apply a newer synced document; there is nothing to acknowledge. */
    data class ApplyRemote(
        val config: PanelConfig,
        val revision: Long,
        val hash: String,
    ) : PanelConfigSyncDecision

    /** Acknowledge a pending save already applied; its ack was lost. */
    data class AckPending(val revision: Long) : PanelConfigSyncDecision

    /** The agent already holds this exact document; keep its revision. */
    data class AdoptRevision(val revision: Long, val hash: String) :
        PanelConfigSyncDecision
}

/**
 * One check decided. [editingOpen] is Settings or the layout editor
 * on the phone; [rejectedHash] is a document the agent answered 400
 * to this session, which is not offered again unchanged.
 */
fun panelConfigSyncDecision(
    mark: SyncMark,
    currentHash: String,
    remote: RemotePanelConfig,
    editingOpen: Boolean,
    rejectedHash: String? = null,
): PanelConfigSyncDecision {
    val dirty = mark.hash != currentHash
    fun upload(baseRevision: Long): PanelConfigSyncDecision =
        if (currentHash == rejectedHash) {
            PanelConfigSyncDecision.Nothing
        } else {
            PanelConfigSyncDecision.Upload(baseRevision)
        }

    val pendingRevision = remote.pendingRevision
    if (pendingRevision != null || remote.pendingInvalid) {
        val pending = remote.pendingConfig
        val hash = remote.pendingHash
        return when {
            // Corrupt, future or half-arrived: never applied, never
            // acknowledged, and no upload is attempted against it.
            pendingRevision == null || remote.pendingInvalid ||
                pending == null || hash == null -> PanelConfigSyncDecision.Nothing
            pendingRevision <= mark.revision ->
                PanelConfigSyncDecision.AckPending(pendingRevision)
            editingOpen -> PanelConfigSyncDecision.Deferred
            else -> PanelConfigSyncDecision.ApplyPending(pending, pendingRevision, hash)
        }
    }

    if (remote.configInvalid) {
        // The phone's own change may replace a document it cannot
        // read; a clean phone leaves it alone rather than fighting
        // the agent over the same revision every check.
        return if (dirty) upload(remote.revision) else PanelConfigSyncDecision.Nothing
    }
    val config = remote.config ?: return upload(0L)
    val hash = remote.configHash ?: return PanelConfigSyncDecision.Nothing
    return when {
        hash == currentHash -> if (mark == SyncMark(remote.revision, currentHash)) {
            PanelConfigSyncDecision.Nothing
        } else {
            // An upload whose answer was lost, or a re-pairing with a
            // PC that still holds this panel: the revision is the
            // only thing missing.
            PanelConfigSyncDecision.AdoptRevision(remote.revision, currentHash)
        }
        dirty -> upload(remote.revision)
        remote.revision > mark.revision -> if (editingOpen) {
            PanelConfigSyncDecision.Deferred
        } else {
            PanelConfigSyncDecision.ApplyRemote(config, remote.revision, hash)
        }
        remote.revision < mark.revision -> upload(remote.revision)
        else -> PanelConfigSyncDecision.Nothing
    }
}

/**
 * Whether this answer is an agent with no editor sync at all: no such
 * route, or not that method on it. Sync then stays off for the session
 * and the panel is exactly the one that shipped before it; every other
 * failure is a PC that may answer properly in two seconds.
 */
fun isPanelConfigUnsupported(status: Int): Boolean = status == 404 || status == 405
