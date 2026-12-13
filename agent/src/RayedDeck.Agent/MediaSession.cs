using RayedDeck.Core;
using Windows.Media.Control;

namespace RayedDeck.Agent;

/// <summary>
/// Now playing from the Windows system media session (the same source as the
/// volume flyout). Brief caching keeps phone polling cheap. If the API is
/// unavailable the state says so; titles are never invented.
/// </summary>
internal sealed class MediaSession
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(1.5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MediaState? _cached;
    private DateTimeOffset _cachedAt;

    public async Task<MediaState> GetAsync()
    {
        if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < CacheFor)
        {
            return _cached;
        }

        await _gate.WaitAsync();
        try
        {
            if (_cached is not null && DateTimeOffset.UtcNow - _cachedAt < CacheFor)
            {
                return _cached;
            }

            _cached = await ReadAsync();
            _cachedAt = DateTimeOffset.UtcNow;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<MediaState> ReadAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = manager.GetCurrentSession();
            if (session is null)
            {
                return new MediaState(true, null, null, false);
            }

            var properties = await session.TryGetMediaPropertiesAsync();
            var isPlaying = session.GetPlaybackInfo().PlaybackStatus ==
                            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            return new MediaState(
                true,
                NullIfBlank(properties?.Title),
                NullIfBlank(properties?.Artist),
                isPlaying);
        }
        catch (Exception)
        {
            // WinRT media session unavailable (old build, service off, ...).
            // Media keys still work; only the title display is missing.
            return new MediaState(false, null, null, false);
        }
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
