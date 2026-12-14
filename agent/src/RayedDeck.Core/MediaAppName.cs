using System.Text;

namespace RayedDeck.Core;

/// <summary>
/// The name a media session's app is shown by, from the one thing
/// Windows says about it: its <c>SourceAppUserModelId</c>.
///
/// That id is a different shape per kind of app — a bare name a browser
/// registered ("Chrome"), an executable ("Spotify.exe"), a package
/// family with its publisher hash ("Microsoft.ZuneMusic_8wekyb3d8bbwe"),
/// occasionally a path — and it is the playing app's own string, so it
/// is cleaned like any other name another program supplied before
/// anything is made of it. The common players are then recognised by
/// their exact id, in the spellings they actually register, never by a
/// substring that could claim an unrelated app. Anything else is named
/// from its own id as plainly as possible: the last dotted segment, with
/// separators and camel-case opened into spaces. A session whose id
/// yields nothing readable at all is "Media app" — the switcher needs a
/// label for every row, and that one claims nothing beyond what is true.
/// </summary>
public static class MediaAppName
{
    /// <summary>The label for a session whose app id names nothing
    /// readable. Never empty, so a switcher row never is either.</summary>
    public const string Fallback = "Media app";

    // Long enough for any real player, short enough for a switcher row.
    private const int MaxLength = 40;

    // An id is read whole before it is taken apart, so a long path keeps
    // the executable at its end; only the finished name is capped above.
    private const int MaxIdLength = 512;

    // A package publisher hash, as in Microsoft.ZuneMusic_8wekyb3d8bbwe:
    // thirteen letters and digits after the last underscore.
    private const int PublisherHashLength = 13;

    /// <summary>
    /// The players recognised exactly, keyed by the id as
    /// <see cref="Display"/> has taken it apart — no folder, no
    /// <c>!App</c>, no <c>.exe</c>, no publisher hash — and matched
    /// case-insensitively, since the same app does not always spell its
    /// own id with the same capitals. Desktop and Store spellings sit
    /// side by side where an app has both.
    /// </summary>
    private static readonly Dictionary<string, string> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["chrome"] = "Chrome",
            ["com.google.chrome"] = "Chrome",
            ["brave"] = "Brave",
            ["bravesoftware.bravebrowser"] = "Brave",
            ["msedge"] = "Edge",
            ["microsoftedge"] = "Edge",
            ["microsoft.microsoftedge"] = "Edge",
            ["microsoft.microsoftedge.stable"] = "Edge",
            ["firefox"] = "Firefox",
            ["mozilla.firefox"] = "Firefox",
            ["org.mozilla.firefox"] = "Firefox",
            ["spotify"] = "Spotify",
            ["spotifyab.spotifymusic"] = "Spotify",
            ["com.spotify.client"] = "Spotify",
            ["vlc"] = "VLC",
            ["videolan.vlc"] = "VLC",
            ["org.videolan.vlc"] = "VLC",
            ["wmplayer"] = "Windows Media Player",
            ["microsoft.zunemusic"] = "Windows Media Player",
            ["microsoft.windowsmediaplayer"] = "Windows Media Player",
            ["itunes"] = "iTunes",
            ["appleinc.itunes"] = "iTunes",
            ["applemusic"] = "Apple Music",
            ["appleinc.applemusicwin"] = "Apple Music",
            ["opera"] = "Opera",
            ["mpv"] = "mpv",
            ["foobar2000"] = "foobar2000",
        };

    /// <summary>The display name for a session's app id, cleaned, capped
    /// and never empty.</summary>
    public static string Display(string? sourceAppUserModelId)
    {
        if (Validation.CleanDisplayName(sourceAppUserModelId, MaxIdLength) is not { } cleaned)
        {
            return Fallback;
        }

        // A path keeps only its last segment, a package app id loses the
        // "!App" that names the entry point inside the package, and an
        // executable its suffix: what is left is the id proper.
        var id = cleaned[(cleaned.LastIndexOfAny(['\\', '/']) + 1)..];
        id = id.Split('!')[0];
        if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            id = id[..^4];
        }

        id = WithoutPublisherHash(id);
        if (Known.TryGetValue(id, out var known))
        {
            return known;
        }

        // An unknown app is named from its own id: the last dotted
        // segment is the app in a reverse-domain or package spelling
        // (com.example.NightPlayer is NightPlayer), and its separators
        // and camel-case open into the words they were joining.
        var segment = id.Split('.', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var derived = Validation.CleanDisplayName(
            Opened(segment.Replace('-', ' ').Replace('_', ' ')), MaxLength);
        // Punctuation or an emoji alone is not a name.
        return derived is not null && derived.Any(char.IsLetterOrDigit) ? derived : Fallback;
    }

    /// <summary>The id without a package publisher hash. Only that exact
    /// shape goes: an underscore inside an ordinary name, or a shorter
    /// suffix, is part of the name.</summary>
    private static string WithoutPublisherHash(string id)
    {
        var underscore = id.LastIndexOf('_');
        return underscore > 0
            && id.Length - underscore - 1 == PublisherHashLength
            && id[(underscore + 1)..].All(char.IsAsciiLetterOrDigit)
                ? id[..underscore]
                : id;
    }

    /// <summary>Camel-case opened into words: a capital after a small
    /// letter or a digit starts one (NightPlayer), and so does the last
    /// capital of a run when a small letter follows it (VLCPlayer is VLC
    /// Player, not V L C Player).</summary>
    private static string Opened(string name)
    {
        var opened = new StringBuilder(name.Length);
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])
                && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1])
                    || (char.IsUpper(name[i - 1])
                        && i + 1 < name.Length && char.IsLower(name[i + 1]))))
            {
                opened.Append(' ');
            }

            opened.Append(name[i]);
        }

        return opened.ToString();
    }
}
