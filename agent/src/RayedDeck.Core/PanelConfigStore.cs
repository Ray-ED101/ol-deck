using System.Text.Json;
using System.Text.Json.Nodes;

namespace RayedDeck.Core;

/// <summary>
/// One paired device's panel config as the agent holds it: the document
/// both sides agree on and its revision, plus at most one pending document
/// the PC editor saved and the phone has not applied yet. Revision 0 with
/// no document is a phone that has never synced. A pending document only
/// ever exists beside a current one, at the next revision, because the
/// editor edits what the phone last synced — there is nothing honest to
/// edit before that.
/// </summary>
public sealed record PanelConfigState(
    long Revision,
    long? PendingRevision,
    PanelConfigDocument? Config,
    PanelConfigDocument? PendingConfig)
{
    public static PanelConfigState Empty { get; } = new(0, null, null, null);
}

public enum PanelConfigWriteStatus
{
    Accepted,
    Conflict,
    Invalid,
    Unavailable,
}

/// <summary>Why a config write did or did not land, with the revisions the
/// caller needs to say the true thing: the new revision on success, the
/// current and pending ones on a conflict.</summary>
public sealed record PanelConfigWriteResult(
    PanelConfigWriteStatus Status, long Revision, long? PendingRevision, string? Error = null);

/// <summary>
/// Every paired device's panel config, in its own file beside the pairing
/// and PC app stores, keyed by the device's stable non-secret id — the one
/// the authenticated token names, never an id a phone supplies.
///
/// The protocol in one place. The phone reads the whole state, writes its
/// document only on top of the revision it based it on and only while no
/// PC edit is pending, and acknowledges a pending PC edit once it has
/// applied it. The editor saves pending, never current, so a PC edit is
/// not "on the phone" until the phone says it is; a second save replaces
/// the pending document at the same next revision, because only the latest
/// PC edit was ever going to be applied. Anything based on a revision that
/// is no longer current is a conflict said out loud, never a silent
/// overwrite in either direction.
///
/// Saves are write-then-move like the other stores, and a mutation only
/// lands in memory once its file is written. A corrupt file is kept beside
/// the store rather than wiped, the agent starts with no configs (each
/// phone simply syncs again), and <see cref="LoadWarning"/> lets the window
/// say what happened. A file that cannot be read or set aside makes configs
/// unavailable for the run rather than risking an overwrite.
/// </summary>
public sealed class PanelConfigStore
{
    private readonly object _gate = new();
    private readonly string _filePath;
    private Dictionary<Guid, PanelConfigState> _devices;
    private readonly bool _unavailable;

    public PanelConfigStore(string filePath)
    {
        _filePath = filePath;
        (_devices, LoadWarning, _unavailable) = Load(filePath);
    }

    /// <summary>What the window should tell the user about the store it
    /// loaded, or null when the file was fine. Names no path and no
    /// device.</summary>
    public string? LoadWarning { get; }

    public PanelConfigState Get(Guid deviceId)
    {
        lock (_gate)
        {
            return _devices.TryGetValue(deviceId, out var state) ? state : PanelConfigState.Empty;
        }
    }

    /// <summary>Whether a device has a synced document to edit.</summary>
    public bool HasConfig(Guid deviceId) => Get(deviceId).Config is not null;

    /// <summary>
    /// The phone's document, on top of <paramref name="baseRevision"/>.
    /// The first sync is base 0 and becomes revision 1. After that the base
    /// must be the current revision and no PC edit may be pending: a phone
    /// that edited while a PC edit waited gets a conflict and decides with
    /// both documents in hand, instead of one side quietly winning.
    /// </summary>
    public PanelConfigWriteResult PutFromPhone(
        Guid deviceId, long baseRevision, PanelConfigDocument document)
    {
        lock (_gate)
        {
            var state = StateLocked(deviceId);
            if (_unavailable)
            {
                return Unavailable(state);
            }

            if (!PanelConfigRules.TryValidate(document, out var safe, out var error))
            {
                return new(PanelConfigWriteStatus.Invalid, state.Revision,
                    state.PendingRevision, error);
            }

            if (baseRevision != state.Revision
                || state.PendingConfig is not null
                || state.Revision == long.MaxValue)
            {
                return Conflict(state);
            }

            var next = new PanelConfigState(state.Revision + 1, null, safe, null);
            SaveLocked(deviceId, next);
            return new(PanelConfigWriteStatus.Accepted, next.Revision, null);
        }
    }

    /// <summary>
    /// The PC editor's save: pending at the next revision, replacing any
    /// pending edit already waiting. Refused for a device that has never
    /// synced, because the editor only edits a real panel. Whether the
    /// document was based on the current revision is the editor's question
    /// to ask before this — it is the one holding the loaded copy, and the
    /// person at the PC is the one who answers it.
    /// </summary>
    public PanelConfigWriteResult SavePending(Guid deviceId, PanelConfigDocument document)
    {
        lock (_gate)
        {
            var state = StateLocked(deviceId);
            if (_unavailable)
            {
                return Unavailable(state);
            }

            if (!PanelConfigRules.TryValidate(document, out var safe, out var error))
            {
                return new(PanelConfigWriteStatus.Invalid, state.Revision,
                    state.PendingRevision, error);
            }

            if (state.Config is null || state.Revision == long.MaxValue)
            {
                return Conflict(state);
            }

            var next = state with { PendingRevision = state.Revision + 1, PendingConfig = safe };
            SaveLocked(deviceId, next);
            return new(PanelConfigWriteStatus.Accepted, next.Revision, next.PendingRevision);
        }
    }

    /// <summary>
    /// The phone applied a pending edit. That revision becomes current and
    /// the pending place empties. Acknowledging the revision already
    /// current is the same success again — a phone whose first answer was
    /// lost on the LAN must be able to ask twice — and anything else is a
    /// conflict, because it names a document this store is not holding.
    /// </summary>
    public PanelConfigWriteResult Acknowledge(Guid deviceId, long revision)
    {
        lock (_gate)
        {
            var state = StateLocked(deviceId);
            if (_unavailable)
            {
                return Unavailable(state);
            }

            if (state.PendingConfig is not null && state.PendingRevision == revision)
            {
                var next = new PanelConfigState(revision, null, state.PendingConfig, null);
                SaveLocked(deviceId, next);
                return new(PanelConfigWriteStatus.Accepted, next.Revision, null);
            }

            return state.Config is not null && state.Revision == revision
                ? new(PanelConfigWriteStatus.Accepted, state.Revision, state.PendingRevision)
                : Conflict(state);
        }
    }

    /// <summary>Drops a removed device's config with its pairing. False
    /// when there was none, or the store is unavailable this run.</summary>
    public bool Remove(Guid deviceId)
    {
        lock (_gate)
        {
            if (_unavailable || !_devices.ContainsKey(deviceId))
            {
                return false;
            }

            var updated = new Dictionary<Guid, PanelConfigState>(_devices);
            updated.Remove(deviceId);
            SaveLocked(updated);
            _devices = updated;
            return true;
        }
    }

    /// <summary>The state as the phone reads it, nulls and all.</summary>
    public static JsonObject StateJson(PanelConfigState state) => new()
    {
        ["revision"] = state.Revision,
        ["pendingRevision"] = state.PendingRevision,
        ["config"] = state.Config is null ? null : PanelConfigCodec.ToJson(state.Config),
        ["pendingConfig"] = state.PendingConfig is null
            ? null
            : PanelConfigCodec.ToJson(state.PendingConfig),
    };

    private static PanelConfigWriteResult Conflict(PanelConfigState state) =>
        new(PanelConfigWriteStatus.Conflict, state.Revision, state.PendingRevision);

    private static PanelConfigWriteResult Unavailable(PanelConfigState state) =>
        new(PanelConfigWriteStatus.Unavailable, state.Revision, state.PendingRevision,
            "The panel config file could not be read, so configs are unavailable this run.");

    private PanelConfigState StateLocked(Guid deviceId) =>
        _devices.TryGetValue(deviceId, out var state) ? state : PanelConfigState.Empty;

    private void SaveLocked(Guid deviceId, PanelConfigState state)
    {
        var updated = new Dictionary<Guid, PanelConfigState>(_devices) { [deviceId] = state };
        SaveLocked(updated);
        _devices = updated;
    }

    private void SaveLocked(Dictionary<Guid, PanelConfigState> devices)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var entries = new JsonObject();
        foreach (var (id, state) in devices.OrderBy(pair => pair.Key))
        {
            entries[id.ToString("D")] = StateJson(state);
        }

        var root = new JsonObject { ["version"] = 1, ["devices"] = entries };
        // Write-then-move so a crash mid-write cannot truncate the store.
        var temp = _filePath + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
        }));
        File.Move(temp, _filePath, overwrite: true);
    }

    private static (Dictionary<Guid, PanelConfigState> Devices, string? Warning, bool Unavailable)
        Load(string filePath)
    {
        JsonDocument stored;
        try
        {
            if (!File.Exists(filePath))
            {
                return ([], null, false);
            }

            stored = JsonDocument.Parse(File.ReadAllText(filePath));
        }
        catch (JsonException)
        {
            return PreserveCorrupt(filePath)
                ? ([], "The panel config file could not be read, so no phone layouts are " +
                       "listed. The original file was kept beside it, and each phone will " +
                       "sync again when it connects.", false)
                : ([], "The panel config file could not be read or set aside, so panel " +
                       "configs are unavailable this run rather than risk overwriting it.", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ([], "The panel config file could not be read, so panel configs are " +
                        "unavailable this run rather than risk overwriting it.", true);
        }

        using (stored)
        {
            var root = stored.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("version", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var number) || number != 1
                || !root.TryGetProperty("devices", out var devices)
                || devices.ValueKind != JsonValueKind.Object)
            {
                return PreserveCorrupt(filePath)
                    ? ([], "The panel config file was not one this agent wrote, so no phone " +
                           "layouts are listed. The original file was kept beside it, and " +
                           "each phone will sync again when it connects.", false)
                    : ([], "The panel config file could not be read or set aside, so panel " +
                           "configs are unavailable this run rather than risk overwriting it.", true);
            }

            // A hand-edited file might hold a device this agent never paired,
            // a revision that makes no sense or a document the boundary would
            // refuse. Those entries are left out rather than served; the file
            // itself is only rewritten by the next real change, so what was
            // there stays inspectable until then. An entry for a device no
            // longer paired is harmless here and unreachable: only an
            // authenticated token ever names one.
            var loaded = new Dictionary<Guid, PanelConfigState>();
            var seen = 0;
            foreach (var entry in devices.EnumerateObject())
            {
                seen++;
                if (Guid.TryParseExact(entry.Name, "D", out var id)
                    && id != Guid.Empty
                    && ParseState(entry.Value) is { } state)
                {
                    loaded[id] = state;
                }
            }

            return (loaded, loaded.Count == seen
                ? null
                : "Some entries in the panel config file were not usable layouts and were left out.",
                false);
        }
    }

    /// <summary>One stored state, held to the invariants the writes keep: a
    /// current document at a real revision, and a pending one only beside
    /// it, at the next revision, both passing the same validation as the
    /// wire.</summary>
    private static PanelConfigState? ParseState(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty("revision", out var revisionElement)
            || revisionElement.ValueKind != JsonValueKind.Number
            || !revisionElement.TryGetInt64(out var revision) || revision < 1
            || !element.TryGetProperty("config", out var configElement)
            || !PanelConfigCodec.TryParse(configElement, out var config, out _)
            || config is null)
        {
            return null;
        }

        var hasPending = element.TryGetProperty("pendingConfig", out var pendingElement)
            && pendingElement.ValueKind != JsonValueKind.Null;
        if (!hasPending)
        {
            return new PanelConfigState(revision, null, config, null);
        }

        return element.TryGetProperty("pendingRevision", out var pendingRevisionElement)
            && pendingRevisionElement.ValueKind == JsonValueKind.Number
            && pendingRevisionElement.TryGetInt64(out var pendingRevision)
            && revision != long.MaxValue && pendingRevision == revision + 1
            && PanelConfigCodec.TryParse(pendingElement, out var pending, out _)
            && pending is not null
                ? new PanelConfigState(revision, pendingRevision, config, pending)
                : null;
    }

    /// <summary>Moves an unreadable store aside under a name nothing else
    /// is using, so preserving it never destroys an earlier original.</summary>
    private static bool PreserveCorrupt(string filePath)
    {
        try
        {
            var aside = filePath + ".corrupt";
            for (var copy = 2; File.Exists(aside); copy++)
            {
                aside = $"{filePath}.corrupt-{copy}";
            }

            File.Move(filePath, aside);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
