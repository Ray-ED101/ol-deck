using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RayedDeck.Core;

/// <summary>How one phone upload for the editor preview landed.</summary>
public enum EditorRenderWriteStatus
{
    Accepted,
    UnknownRequest,
    Invalid,
    Incomplete,
}

/// <summary>One element as the phone measured it inside its own tile:
/// permille of the tile's width and height, so the PC can put a drag
/// hotspot over the picture at any window size. The place may be
/// negative or past the tile — an element moved partly out is a real
/// place, not an error — inside the bounds
/// <see cref="EditorRenderService"/> checks.</summary>
public sealed record EditorRenderElement(string Id, int X, int Y, int Width, int Height);

/// <summary>One tile the phone rendered: its PNG, the size it says the
/// picture is, the element bounds measured while drawing it, and the
/// offsets that were baked into it. The offsets matter when the draft
/// has moved on: the stale picture stays on screen while the new one
/// is made, and its hotspots can be shifted by exactly how far the
/// draft moved each element since.</summary>
public sealed record EditorRenderedTile(
    string Id,
    byte[] Png,
    int WidthPx,
    int HeightPx,
    IReadOnlyList<EditorRenderElement> Elements,
    IReadOnlyList<ElementOffset> RenderedOffsets,
    string RequestId);

/// <summary>The one render a phone is being asked for: the PC editor's
/// draft document whole and the page being edited. The id names that
/// exact draft and page, so an unchanged draft is never asked for
/// again and an upload for a draft the editor has left behind is
/// stale, not a picture of something else.</summary>
public sealed record EditorRenderRequest(
    string Id, string Page, string ConfigJson, IReadOnlyList<string> TileIds)
{
    /// <summary>The request as it goes over the wire. The config is the
    /// existing panel-config document, parsed back from the exact JSON
    /// the id was taken over, so the two can never disagree.</summary>
    public JsonObject ToJson() => new()
    {
        ["version"] = EditorRenderService.WireVersion,
        ["id"] = Id,
        ["page"] = Page,
        ["config"] = JsonNode.Parse(ConfigJson),
    };
}

/// <summary>What the editor may draw for one device, copied out under
/// the service's lock: the current request and whether the phone has
/// finished it, and the last completed pictures by page and tile id.
/// A tile keeps its picture across draft changes and page switches
/// because it is keyed by who it is, never by its place in a list.</summary>
public sealed record EditorRenderSnapshot(
    string? RequestId,
    string? Page,
    bool IsComplete,
    long Version,
    IReadOnlyDictionary<(string Page, string TileId), EditorRenderedTile> Tiles)
{
    public EditorRenderedTile? Tile(string page, string tileId) =>
        Tiles.TryGetValue((page, tileId), out var tile) ? tile : null;

    public EditorRenderedTile? Tile(PanelPage page, string tileId) =>
        Tile(EditorRenderService.WireName(page), tileId);
}

/// <summary>
/// The phone-rendered editor preview, in memory only.
///
/// The PC editor used to draw its own replica of every tile, and a
/// replica is a guess that drifts: fonts, spacing and the phone's
/// adaptive cuts are the phone's. Now the editor hands its draft to
/// this service, the paired phone polls for it beside its ordinary
/// polling, renders its own tiles offscreen in the static sample
/// values — never on its screen, never applied to its live panel —
/// and uploads one PNG a tile with the element bounds it measured.
/// Nothing here is a screen recording, a stream or a file: one
/// current request a device, the pictures of the current and the
/// previous page, and all of it gone when the agent stops or the
/// device is unpaired.
///
/// A request is the draft validated whole through the same gate a
/// save passes, so a draft halfway through being typed — a blank
/// name, half a repository — is never sent to the phone to refuse;
/// the editor says so instead and keeps the last picture. Identical
/// draft and page is the same id and is not re-requested, which is
/// what makes a debounced editor and a once-a-second phone poll
/// cheap. Pictures are published only when the phone says the page
/// is complete, every tile of it received, so the canvas never shows
/// half a new page beside half an old one; until then the previous
/// pictures stay, labelled updating by the editor, never current.
///
/// Everything the phone sends is bounded and checked here, at the
/// boundary: a tile is a real PNG header inside the contract's size
/// and pixel bounds, named by its place in the request because tile
/// ids are arbitrary text and never belong in a path, and the
/// completion is strict JSON whose tiles are the request's, in its
/// order, with measured bounds inside their permille range. The
/// server threads and the WPF thread meet only under one lock, and
/// the window polls <see cref="Version"/> rather than being called
/// back from a request thread.
/// </summary>
public sealed class EditorRenderService
{
    public const int WireVersion = 1;

    /// <summary>One tile's PNG, at most. A whole-page tile at a phone's
    /// native pixels is the largest real picture, and 2 MiB is room
    /// for it without letting a page of tiles be unbounded memory.</summary>
    public const int MaxTileBytes = 2 * 1024 * 1024;

    /// <summary>The completion body: at most 32 tiles of at most 24
    /// elements, which is a few kilobytes of numbers; 64 KiB is that
    /// room and still a hard bound.</summary>
    public const int MaxCompleteBytes = 64 * 1024;

    public const int MaxDimension = 4096;
    public const int MaxPixels = 6_000_000;
    public const int MaxElementsPerTile = 24;
    public const int MaxElementIdLength = 32;

    // The pages whose pictures are kept: the one being edited and the
    // one before it, so switching back shows the phone's tiles at
    // once and a third page costs the oldest its pictures, never more
    // memory.
    private const int RetainedPages = 2;

    private readonly object _gate = new();
    private readonly Dictionary<Guid, DeviceState> _devices = [];
    private long _version;

    /// <summary>A counter of everything an editor could see change — a
    /// new request, a completed page, a device removed. A tile upload
    /// on its own changes nothing on screen, so it does not count.
    /// Cheap enough for a UI timer to poll.</summary>
    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    /// <summary>The page's name on the wire, the panel config's own
    /// spelling.</summary>
    public static string WireName(PanelPage page) => page switch
    {
        PanelPage.System => "system",
        PanelPage.Home => "home",
        _ => "controls",
    };

    /// <summary>One draft and page as an id: SHA-256, lowercase hex, of
    /// the page's wire name and the config document's canonical JSON
    /// exactly as this agent serializes it. The phone treats it as
    /// opaque; only the agent ever computes one.</summary>
    public static string RequestId(PanelPage page, string configJson) =>
        RequestId(WireName(page), configJson);

    /// <summary>The same id by page key: a core page's wire name or an
    /// extra page's id, which is what the request's page field carries
    /// either way.</summary>
    public static string RequestId(string page, string configJson) =>
        Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(page + configJson)));

    /// <summary>
    /// The editor's draft as the device's current request, or null
    /// when the draft is not a panel the phone could show yet — in
    /// which case nothing changes here, and the editor keeps the last
    /// pictures under an honest label. The same draft and page again
    /// is the same request, finished or not, so reopening the editor
    /// on an unchanged panel asks the phone for nothing.
    /// </summary>
    public string? SetRequest(Guid deviceId, PanelPage page, PanelConfigDocument draft) =>
        SetRequest(deviceId, WireName(page), draft);

    /// <summary>The same request by page key, an extra page included.
    /// A key the draft has no page for is no request, exactly as an
    /// invalid draft is.</summary>
    public string? SetRequest(Guid deviceId, string page, PanelConfigDocument draft)
    {
        if (!PanelConfigRules.TryValidate(draft, out var safe, out _) || safe is null
            || safe.Layout.PageByKey(page) is not { } layout)
        {
            return null;
        }

        var configJson = PanelConfigCodec.ToJson(safe).ToJsonString();
        var id = RequestId(page, configJson);
        lock (_gate)
        {
            var device = Device(deviceId);
            if (device.Current?.Id == id)
            {
                return id;
            }

            // The pictures that may stay beside this request: this
            // page's own, stale while the phone works, and the most
            // recent other page. A page with no pictures yet keeps
            // only the most recent one, so what is held is always the
            // current page and one previous, never three.
            var own = device.Retained.FirstOrDefault(entry => entry.Page == page);
            var previous = device.Retained.FirstOrDefault(entry => entry.Page != page);
            device.Retained.Clear();
            if (own is not null)
            {
                device.Retained.Add(own);
            }

            if (previous is not null)
            {
                device.Retained.Add(previous);
            }

            device.Current = new RequestState(id, page, configJson, layout.Tiles);
            _version++;
            return id;
        }
    }

    /// <summary>What the phone should render now, or null when there is
    /// no request or the current one is already complete — the 204
    /// that makes its once-a-second poll cost nothing.</summary>
    public EditorRenderRequest? PendingRequest(Guid deviceId)
    {
        lock (_gate)
        {
            return _devices.TryGetValue(deviceId, out var device)
                && device.Current is { IsComplete: false } current
                    ? new EditorRenderRequest(
                        current.Id, current.Page, current.ConfigJson,
                        current.Tiles.Select(tile => tile.Id).ToList())
                    : null;
        }
    }

    /// <summary>Whether bytes may be a rendered tile: PNG signature and
    /// IHDR, inside the byte, side and pixel bounds. Checksums and
    /// pixels stay the decoder's business, exactly as for tile icons;
    /// a picture Windows will not decode is no picture in the editor,
    /// never a crash.</summary>
    public static bool IsAcceptablePng(byte[]? bytes) =>
        bytes is { Length: > 0 and <= MaxTileBytes }
        && CustomAppIconRules.TryReadPngSize(bytes, out var width, out var height)
        && width <= MaxDimension && height <= MaxDimension
        && (long)width * height <= MaxPixels;

    /// <summary>One tile's PNG, by its place in the request page's tile
    /// list. A request the editor has moved on from is unknown, not a
    /// picture to file under the new draft; the same place sent twice
    /// is the same tile again, because an answer can be lost on the
    /// LAN.</summary>
    public EditorRenderWriteStatus PutTile(Guid deviceId, string? id, int index, byte[]? png)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceId, out var device)
                || device.Current is not { } current || current.Id != id)
            {
                return EditorRenderWriteStatus.UnknownRequest;
            }

            if (index < 0 || index >= current.Tiles.Count || !IsAcceptablePng(png))
            {
                return EditorRenderWriteStatus.Invalid;
            }

            current.Uploads[index] = png!.ToArray();
            return EditorRenderWriteStatus.Accepted;
        }
    }

    /// <summary>
    /// The phone says the page is rendered: its tiles in the request's
    /// order, their sizes and measured element bounds. Strict whole —
    /// unknown or repeated fields, a fraction where a permille belongs,
    /// a tile the request never named — and every picture already
    /// received, or the page is not complete however the body reads.
    /// Only here do pictures become visible, the page whole at once.
    /// </summary>
    public EditorRenderWriteStatus Complete(Guid deviceId, string? id, JsonElement body)
    {
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceId, out var device)
                || device.Current is not { } current || current.Id != id)
            {
                return EditorRenderWriteStatus.UnknownRequest;
            }

            if (ParseComplete(body) is not { } tiles
                || tiles.Count != current.Tiles.Count
                || tiles.Where((tile, index) => tile.Id != current.Tiles[index].Id).Any())
            {
                return EditorRenderWriteStatus.Invalid;
            }

            if (current.Uploads.Any(upload => upload is null))
            {
                return EditorRenderWriteStatus.Incomplete;
            }

            var rendered = tiles.Select((tile, index) => new EditorRenderedTile(
                tile.Id,
                current.Uploads[index]!,
                tile.WidthPx,
                tile.HeightPx,
                tile.Elements,
                PanelLayoutRules.CanonicalOffsets(
                    current.Tiles[index].Kind, current.Tiles[index].Config.ElementOffsets),
                current.Id)).ToList();
            device.Retained.RemoveAll(entry => entry.Page == current.Page);
            device.Retained.Insert(0, new PageImages(
                current.Page, rendered.ToDictionary(tile => tile.Id, StringComparer.Ordinal)));
            while (device.Retained.Count > RetainedPages)
            {
                device.Retained.RemoveAt(device.Retained.Count - 1);
            }

            current.IsComplete = true;
            _version++;
            return EditorRenderWriteStatus.Accepted;
        }
    }

    /// <summary>What an editor may draw for a device, copied out so the
    /// window never holds this service's own lists.</summary>
    public EditorRenderSnapshot Snapshot(Guid deviceId)
    {
        lock (_gate)
        {
            var tiles = new Dictionary<(string, string), EditorRenderedTile>();
            if (!_devices.TryGetValue(deviceId, out var device))
            {
                return new EditorRenderSnapshot(null, null, false, _version, tiles);
            }

            foreach (var entry in device.Retained)
            {
                foreach (var tile in entry.Tiles.Values)
                {
                    tiles[(entry.Page, tile.Id)] = tile;
                }
            }

            return new EditorRenderSnapshot(
                device.Current?.Id, device.Current?.Page,
                device.Current?.IsComplete ?? false, _version, tiles);
        }
    }

    /// <summary>A device's request and pictures go with its pairing.</summary>
    public void RemoveDevice(Guid deviceId)
    {
        lock (_gate)
        {
            if (_devices.Remove(deviceId))
            {
                _version++;
            }
        }
    }

    private DeviceState Device(Guid deviceId)
    {
        if (!_devices.TryGetValue(deviceId, out var device))
        {
            device = new DeviceState();
            _devices[deviceId] = device;
        }

        return device;
    }

    private sealed class DeviceState
    {
        public RequestState? Current { get; set; }

        /// <summary>Completed pages, most recent first.</summary>
        public List<PageImages> Retained { get; } = [];
    }

    private sealed record PageImages(
        string Page, Dictionary<string, EditorRenderedTile> Tiles);

    private sealed class RequestState(
        string id, string page, string configJson, IReadOnlyList<PanelTile> tiles)
    {
        public string Id { get; } = id;

        public string Page { get; } = page;

        public string ConfigJson { get; } = configJson;

        public IReadOnlyList<PanelTile> Tiles { get; } = tiles;

        public byte[]?[] Uploads { get; } = new byte[]?[tiles.Count];

        public bool IsComplete { get; set; }
    }

    private sealed record ParsedTile(
        string Id, int WidthPx, int HeightPx, IReadOnlyList<EditorRenderElement> Elements);

    // The completion body, strictly: exactly the contract's fields at
    // every level, whole numbers inside their bounds, no element named
    // twice in one tile. Anything else is null, and the route says 400
    // without quoting the body back.
    private static IReadOnlyList<ParsedTile>? ParseComplete(JsonElement body)
    {
        if (Fields(body, "version", "tiles") is not { } root
            || !Int(root["version"], WireVersion, WireVersion, out _)
            || root["tiles"].ValueKind != JsonValueKind.Array
            || root["tiles"].GetArrayLength() > PanelLayoutRules.MaxTilesPerPage)
        {
            return null;
        }

        var tiles = new List<ParsedTile>();
        foreach (var item in root["tiles"].EnumerateArray())
        {
            if (Fields(item, "id", "widthPx", "heightPx", "elements") is not { } tile
                || tile["id"].ValueKind != JsonValueKind.String
                || !Int(tile["widthPx"], 1, MaxDimension, out var width)
                || !Int(tile["heightPx"], 1, MaxDimension, out var height)
                || tile["elements"].ValueKind != JsonValueKind.Array
                || tile["elements"].GetArrayLength() > MaxElementsPerTile)
            {
                return null;
            }

            var elements = new List<EditorRenderElement>();
            foreach (var entry in tile["elements"].EnumerateArray())
            {
                if (Fields(entry, "id", "x", "y", "width", "height") is not { } element
                    || ElementId(element["id"]) is not { } elementId
                    || elements.Any(seen => seen.Id == elementId)
                    // Scaled bounds: an absolute-cell element (v0.7.8, up to
                    // the whole page on a small tile) or one at three times its size
                    // is wider than its tile, honestly, and a moved one
                    // may start well outside it.
                    || !Int(element["x"], -3000, 4000, out var x)
                    || !Int(element["y"], -3000, 4000, out var y)
                    || !Int(element["width"], 0, 8000, out var elementWidth)
                    || !Int(element["height"], 0, 8000, out var elementHeight))
                {
                    return null;
                }

                elements.Add(new EditorRenderElement(
                    elementId, x, y, elementWidth, elementHeight));
            }

            tiles.Add(new ParsedTile(tile["id"].GetString()!, width, height, elements));
        }

        return tiles;
    }

    /// <summary>One object's fields, when they are exactly the ones
    /// named: nothing unknown, nothing missing, nothing repeated.</summary>
    private static Dictionary<string, JsonElement>? Fields(
        JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Contains(property.Name) || !fields.TryAdd(property.Name, property.Value))
            {
                return null;
            }
        }

        return fields.Count == names.Length ? fields : null;
    }

    /// <summary>A whole number inside its bounds. A fraction, a string
    /// and a number past an int are all refused rather than coerced.</summary>
    private static bool Int(JsonElement element, int min, int max, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out value)
            && value >= min && value <= max;
    }

    private static string? ElementId(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var id = element.GetString();
        return id is { Length: > 0 and <= MaxElementIdLength }
            && id.Trim() == id && !id.Any(char.IsControl)
                ? id
                : null;
    }
}

/// <summary>
/// The editor's one honest line about whose picture is on screen.
/// Pure, so every state is tested where no window can run: the phone's
/// own tiles only when the finished render is this exact draft and
/// every tile of it could be shown, updating while a new render is
/// owed, waiting with the approximation named when no picture has
/// landed yet — a first open, or a phone too old to render — and
/// offline said as offline, the last picture never passed off as
/// current.
/// </summary>
public static class EditorRenderStatus
{
    /// <param name="connected">The phone has been heard from lately.</param>
    /// <param name="draftValid">The draft is a panel the phone could
    /// show, so a render of it was actually asked for.</param>
    /// <param name="renderCurrent">The finished render is this exact
    /// draft and page, with no change still debouncing.</param>
    /// <param name="allTilesShown">Every tile on the page has a phone
    /// picture Windows could decode (an empty page has none to miss).</param>
    /// <param name="hasPhoneImage">At least one tile is the phone's
    /// picture, however stale.</param>
    public static string Text(
        bool connected, bool draftValid, bool renderCurrent,
        bool allTilesShown, bool hasPhoneImage)
    {
        if (renderCurrent)
        {
            return allTilesShown
                ? "Phone preview \u00b7 sample values"
                : "Phone preview incomplete \u00b7 approximate where a tile is missing";
        }

        if (!draftValid)
        {
            return hasPhoneImage
                ? "Draft isn't a valid panel yet \u00b7 last phone preview"
                : "Draft isn't a valid panel yet \u00b7 approximate preview";
        }

        if (!connected)
        {
            return hasPhoneImage
                ? "Phone offline \u00b7 last phone preview"
                : "Phone offline \u00b7 approximate preview";
        }

        return hasPhoneImage
            ? "Phone preview updating\u2026"
            : "Waiting for phone preview\u2026 \u00b7 approximate preview";
    }
}
