using Microsoft.UI.Xaml.Media;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The phone's rendered tiles as pictures the editor can draw: one
/// snapshot from Core, its PNGs decoded once each and held by page,
/// tile and request, so a tile keeps its picture across draft changes
/// and page switches and a new render of it is the only thing that
/// replaces it. A PNG Windows will not decode is remembered as no
/// picture for that request rather than tried again on every redraw,
/// and the tile falls back to the labelled approximation.
///
/// UI thread only, like the windows that share it: the server threads
/// stop at Core's lock, and an editor timer brings a snapshot over
/// when the change counter moves.
/// </summary>
internal sealed class PhoneRenderImages
{
    private readonly Dictionary<(string Page, string TileId, string RequestId), ImageSource?>
        _images = [];

    public EditorRenderSnapshot Snapshot { get; private set; } = new(
        null, null, false, 0,
        new Dictionary<(string, string), EditorRenderedTile>());

    /// <summary>A fresh snapshot in, its new pictures decoded and the
    /// ones Core no longer holds let go, so this cache is bounded by
    /// the same current and previous page Core is.</summary>
    public void Update(EditorRenderSnapshot snapshot)
    {
        Snapshot = snapshot;
        var held = snapshot.Tiles
            .Select(pair => (pair.Key.Page, pair.Key.TileId, pair.Value.RequestId))
            .ToHashSet();
        foreach (var key in _images.Keys.Where(key => !held.Contains(key)).ToList())
        {
            _images.Remove(key);
        }

        foreach (var (key, tile) in snapshot.Tiles)
        {
            // ContainsKey first, never TryAdd with the decode as its
            // argument: C# evaluates the argument either way, so every
            // update decoded every phone PNG again and threw the
            // pictures it already held away.
            var imageKey = (key.Page, key.TileId, tile.RequestId);
            if (!_images.ContainsKey(imageKey))
            {
                _images[imageKey] = DeckUi.ImageFromBytes(tile.Png);
            }
        }
    }

    /// <summary>One tile's phone picture, or null when the phone has
    /// not rendered it or Windows would not decode what it sent.</summary>
    public ImageSource? Image(string page, string tileId) =>
        Snapshot.Tile(page, tileId) is { } tile
        && _images.TryGetValue((page, tileId, tile.RequestId), out var image)
            ? image
            : null;
}
