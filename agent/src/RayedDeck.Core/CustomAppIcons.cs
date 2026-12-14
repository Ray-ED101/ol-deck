using System.Buffers.Binary;

namespace RayedDeck.Core;

/// <summary>What asking for a PC app's icon turned out to mean. The three
/// 404s are kept apart here because they are different facts — nobody
/// registered that id, the program is gone, the program carries no icon
/// of its own — even though the phone only needs "no picture" from each.</summary>
public enum CustomAppIconStatus
{
    MalformedId,
    Unknown,
    Missing,
    NoIcon,
    Found,
}

/// <summary>One icon answer: the status, and the PNG itself only when
/// there is one. The HTTP mapping lives here, with the statuses, so the
/// server cannot drift from the protocol the phone was built against.</summary>
public sealed record CustomAppIconResult(CustomAppIconStatus Status, byte[]? Png)
{
    /// <summary>400 a malformed id, 200 a real icon, 404 everything that
    /// is honestly "no picture". An unpaired phone is the server's 401
    /// before any of this is asked, exactly as a launch is.</summary>
    public int HttpStatusCode => Status switch
    {
        CustomAppIconStatus.MalformedId => 400,
        CustomAppIconStatus.Found => 200,
        _ => 404,
    };
}

/// <summary>What a cached icon was extracted from: the executable's size
/// and last-write time. A program updated in place changes at least one
/// of these in practice, so its new icon is picked up without a restart;
/// a replacement that preserved both exactly would keep the old picture
/// until the agent restarts, which is the honest limit of a stamp that
/// does not hash a whole program file on every tile.</summary>
public readonly record struct CustomAppIconStamp(long Length, long LastWriteUtcTicks);

/// <summary>
/// The bounds a PC app icon is served inside, kept platform-free so they
/// can be tested anywhere. Windows does the extracting (see the agent);
/// this decides what may go over the protocol, whatever Windows handed
/// back.
/// </summary>
public static class CustomAppIconRules
{
    /// <summary>256 KiB. A 256-pixel icon PNG is usually far smaller;
    /// this only stops a photographic icon becoming a large download on
    /// every panel open, and the encoder steps down in size rather than
    /// giving up when it meets it.</summary>
    public const int MaxBytes = 262_144;

    /// <summary>The largest size an icon resource ordinarily carries,
    /// and already more than a phone tile can show. It is what Windows
    /// is asked for, so a program with a 256-pixel icon gives that
    /// picture exactly; a program whose best is 48 pixels is resampled
    /// up by Windows itself, which adds no detail — that logo is soft
    /// on a big tile because the program ships nothing sharper.</summary>
    public const int MaxDimension = 256;

    /// <summary>The sizes an icon's longer side may be encoded at,
    /// largest first: its own size capped at <see cref="MaxDimension"/>, then
    /// the steps below that for the rare icon whose PNG is over
    /// <see cref="MaxBytes"/> at full size. Empty for no icon at all.
    /// The last step is small enough that its PNG cannot be over the
    /// cap, so a real icon is never lost to size alone.</summary>
    public static IReadOnlyList<int> EncodingSizes(int dimension)
    {
        if (dimension <= 0)
        {
            return [];
        }

        var first = Math.Min(dimension, MaxDimension);
        return [first, .. new[] { 192, 128, 96, 64, 32 }.Where(size => size < first)];
    }

    /// <summary>Whether a tightly packed BGRA bitmap draws anything at
    /// all. An icon resource that is transparent in every pixel is no
    /// logo, and the phone's own fallback is more use than a blank tile
    /// that looks like a bug; even a trace of alpha counts as drawn.
    /// The icon is otherwise served as Windows gave it, margins and
    /// all, because those margins are part of how the program's logo
    /// is meant to sit.</summary>
    public static bool HasVisiblePixel(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < (long)width * height * 4)
        {
            return false;
        }

        for (var pixel = 0; pixel < width * height; pixel++)
        {
            if (bgra[pixel * 4 + 3] != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The size a PNG claims in its header, when the bytes
    /// really start as a PNG: the magic, then a 13-byte IHDR first, as
    /// the format requires. This is a boundary check on our own
    /// encoder's output, not a decoder — checksums and pixels are the
    /// phone decoder's business.</summary>
    public static bool TryReadPngSize(byte[]? bytes, out int width, out int height)
    {
        (width, height) = (0, 0);
        // Magic, then the whole IHDR chunk: length, type, 13 bytes, CRC.
        if (bytes is null || bytes.Length < 33
            || !bytes.AsSpan(..8).SequenceEqual(
                (ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            || BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8)) != 13
            || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        var claimedWidth = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16));
        var claimedHeight = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20));
        if (claimedWidth == 0 || claimedHeight == 0
            || claimedWidth > int.MaxValue || claimedHeight > int.MaxValue)
        {
            return false;
        }

        (width, height) = ((int)claimedWidth, (int)claimedHeight);
        return true;
    }

    /// <summary>Whether encoded bytes may be served: a real PNG header,
    /// inside the dimension cap, inside the byte cap. Anything else is
    /// "no icon" rather than something the phone is asked to decode.</summary>
    public static bool IsAcceptablePng(byte[]? bytes) =>
        bytes is { Length: > 0 and <= MaxBytes }
        && TryReadPngSize(bytes, out var width, out var height)
        && width <= MaxDimension && height <= MaxDimension;
}

/// <summary>
/// PC app icons, cached in memory: one entry per opaque id, keyed to the
/// executable stamp it was extracted from, at most as many entries as
/// there can be apps.
///
/// The Windows half supplies the two things only it can do — stamping a
/// registered executable (null when it is gone) and extracting its icon
/// as a PNG (null when it has none or Windows will not give one up) —
/// and everything about when to ask again lives here. A rename keeps the
/// id and the stamp, so the picture is kept; a program updated in place
/// changes the stamp and is re-extracted; a removed or missing program
/// loses its entry at once, so no stale logo outlives it. "No icon" is
/// cached against its stamp too, because a program without one would
/// otherwise be re-extracted on every panel open to learn the same
/// thing. Nothing here names a path: the delegates see the registered
/// app, and what comes back is a stamp, a picture, or null.
/// </summary>
public sealed class CustomAppIconService
{
    private readonly Func<CustomApp, CustomAppIconStamp?> _stamp;
    private readonly Func<CustomApp, byte[]?> _extract;
    private readonly object _gate = new();
    private readonly Dictionary<string, (CustomAppIconStamp Stamp, byte[]? Png)> _cache = [];
    private readonly List<string> _order = [];

    public CustomAppIconService(
        Func<CustomApp, CustomAppIconStamp?> stamp,
        Func<CustomApp, byte[]?> extract)
    {
        _stamp = stamp;
        _extract = extract;
    }

    /// <summary>
    /// The icon for an id the phone named, from the store's own lookup
    /// of it, so the shape and registry rules are the launch endpoint's
    /// exactly: a malformed id is refused before anything is looked at,
    /// and only a registered program is ever stamped or extracted.
    ///
    /// Extraction happens under the lock. It is occasional — once per
    /// program per change — and serialising icon requests for its few
    /// milliseconds is simpler and kinder than several tiles extracting
    /// the same icon at once; the state poll never waits on this.
    /// </summary>
    public CustomAppIconResult Get(string? id, CustomAppLookup lookup)
    {
        if (lookup.Status == CustomAppLookupStatus.MalformedId)
        {
            return new CustomAppIconResult(CustomAppIconStatus.MalformedId, null);
        }

        lock (_gate)
        {
            if (lookup.App is not { } app)
            {
                // Removed at the PC, or never registered: either way no
                // picture of it stays behind.
                if (id is not null)
                {
                    ForgetLocked(id);
                }

                return new CustomAppIconResult(CustomAppIconStatus.Unknown, null);
            }

            if (_stamp(app) is not { } stamp)
            {
                ForgetLocked(app.Id);
                return new CustomAppIconResult(CustomAppIconStatus.Missing, null);
            }

            if (!_cache.TryGetValue(app.Id, out var entry) || entry.Stamp != stamp)
            {
                var extracted = _extract(app);
                entry = (stamp, CustomAppIconRules.IsAcceptablePng(extracted) ? extracted : null);
                RememberLocked(app.Id, entry);
            }

            return entry.Png is null
                ? new CustomAppIconResult(CustomAppIconStatus.NoIcon, null)
                : new CustomAppIconResult(CustomAppIconStatus.Found, entry.Png);
        }
    }

    private void RememberLocked(string id, (CustomAppIconStamp Stamp, byte[]? Png) entry)
    {
        if (!_cache.ContainsKey(id))
        {
            // There can only be so many apps, so the cache only ever
            // holds so many pictures: churn over a long run evicts the
            // oldest rather than growing without bound.
            while (_order.Count >= CustomAppRules.MaxApps)
            {
                ForgetLocked(_order[0]);
            }

            _order.Add(id);
        }

        _cache[id] = entry;
    }

    private void ForgetLocked(string id)
    {
        _cache.Remove(id);
        _order.Remove(id);
    }
}
