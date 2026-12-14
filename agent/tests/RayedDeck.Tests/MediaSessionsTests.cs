using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Tests;

public class MediaSessionsTests
{
    // Plain ids where the selection rules are what is being tested; the
    // selector never looks inside one. The ids the agent actually issues
    // have their own tests below.
    private static MediaSessionEntry Session(
        string id, string source = "Chrome", string? title = "Track",
        string? artist = null, bool playing = false) =>
        new(id, new MediaSessionReading(source, title, artist, playing));

    [Fact]
    public void ASessionNamingNeitherTitleNorArtistIsNotUsable()
    {
        Assert.True(new MediaSessionReading("Chrome", "Video", null, true).HasUsableTrack);
        Assert.True(new MediaSessionReading("Chrome", null, "Artist", false).HasUsableTrack);
        // Blank is blank, however it is spelled: no row is shown with
        // invented text in it.
        Assert.False(new MediaSessionReading("Chrome", null, null, true).HasUsableTrack);
        Assert.False(new MediaSessionReading("Chrome", "  ", "", true).HasUsableTrack);
    }

    [Fact]
    public void AutomaticPrefersWindowsCurrentWhileItIsPlaying()
    {
        var selector = new MediaSessionSelector();
        // Both playing: Windows' current is the one most recently
        // started, so the card shows the latest, as it always did.
        var selection = selector.Select(
            [Session("a", playing: true), Session("b", source: "Spotify", playing: true)],
            currentId: "b");

        Assert.Equal(new MediaSessionSelection("auto", "b"), selection);
    }

    [Fact]
    public void AutomaticChoosesTheFirstPlayingWhenCurrentIsPausedOrUnknown()
    {
        var selector = new MediaSessionSelector();
        MediaSessionEntry[] sessions =
        [
            Session("a"),
            Session("b", source: "Spotify", playing: true),
            Session("c", source: "vlc.exe", playing: true),
        ];

        // The current session paused, two others playing: the first
        // playing in enumeration order, never a choice left to chance.
        Assert.Equal("b", selector.Select(sessions, currentId: "a").SelectedId);
        // And the same answer when the current session could not be
        // recognised at all.
        Assert.Equal("b", new MediaSessionSelector().Select(sessions, currentId: null).SelectedId);
    }

    [Fact]
    public void PausingTheLatestStaysOnItWhenNothingIsPlaying()
    {
        // The bug the user reported, as far as automatic can answer it:
        // the latest thing was on the card, it was paused, and Windows
        // handed its current session back to the first. The card stays.
        var selector = new MediaSessionSelector();
        Assert.Equal("b", selector.Select(
            [Session("a"), Session("b", source: "Spotify", playing: true)],
            currentId: "b").SelectedId);

        var paused = selector.Select(
            [Session("a"), Session("b", source: "Spotify")], currentId: "a");
        Assert.Equal(new MediaSessionSelection("auto", "b"), paused);
    }

    [Fact]
    public void AutomaticFallsBackToCurrentThenFirstWhenTheLastShownIsGone()
    {
        var selector = new MediaSessionSelector();
        Assert.Equal("b", selector.Select(
            [Session("a"), Session("b", source: "Spotify", playing: true)],
            currentId: "b").SelectedId);

        // The shown session closed and nothing plays: Windows' current,
        // even though it is not first.
        Assert.Equal("c", selector.Select(
            [Session("a"), Session("c", source: "vlc.exe")], currentId: "c").SelectedId);
        // No current recognised either: the first session there is.
        Assert.Equal("a", new MediaSessionSelector().Select(
            [Session("a"), Session("c", source: "vlc.exe")], currentId: null).SelectedId);
    }

    [Fact]
    public void NoSessionsIsAutomaticWithNoSelectionAndNoResurrection()
    {
        var selector = new MediaSessionSelector();
        Assert.Equal("b", selector.Select(
            [Session("a"), Session("b", source: "Spotify", playing: true)],
            currentId: "b").SelectedId);

        Assert.Equal(new MediaSessionSelection("auto", null),
            selector.Select([], currentId: null));
        // The same app reopened later under the same id is a new session
        // chosen on its merits: with nothing playing and Windows calling
        // the other one current, the other one is shown.
        Assert.Equal("a", selector.Select(
            [Session("a"), Session("b", source: "Spotify")], currentId: "a").SelectedId);
    }

    [Fact]
    public void APinnedSessionStaysPlayingOrPausedWhateverElseStarts()
    {
        var selector = new MediaSessionSelector();
        MediaSessionEntry[] sessions = [Session("a"), Session("b", source: "Spotify")];
        Assert.True(selector.TryPin("b", sessions));

        // The other one starts playing and becomes Windows' current;
        // the pin is the phone having said which one it meant.
        Assert.Equal(new MediaSessionSelection("pinned", "b"), selector.Select(
            [Session("a", playing: true), Session("b", source: "Spotify")], currentId: "a"));
        // The pinned one playing, then paused again: still the card.
        Assert.Equal("b", selector.Select(
            [Session("a", playing: true), Session("b", source: "Spotify", playing: true)],
            currentId: "a").SelectedId);
        Assert.Equal(new MediaSessionSelection("pinned", "b"),
            selector.Select(sessions, currentId: "a"));
    }

    [Fact]
    public void APinnedSessionClosingReturnsToAutomaticFromTheSameReading()
    {
        var selector = new MediaSessionSelector();
        Assert.True(selector.TryPin("b", [Session("a"), Session("b", source: "Spotify")]));

        // Gone, with the other one playing: automatic, at once, showing
        // the playing session rather than a card pinned to nothing.
        Assert.Equal(new MediaSessionSelection("auto", "a"), selector.Select(
            [Session("a", playing: true)], currentId: "a"));
        // And it stays automatic if the app comes back.
        Assert.Equal("auto", selector.Select(
            [Session("a", playing: true), Session("b", source: "Spotify")],
            currentId: "a").Mode);
    }

    [Fact]
    public void APinnedSessionClosingWithNothingLeftIsAutomaticAndEmpty()
    {
        var selector = new MediaSessionSelector();
        Assert.True(selector.TryPin("b", [Session("b", source: "Spotify")]));

        // The protocol's empty case is automatic even out of a pin.
        Assert.Equal(new MediaSessionSelection("auto", null),
            selector.Select([], currentId: null));
    }

    [Fact]
    public void PinningAnUnknownIdIsRefusedAndChangesNothing()
    {
        var selector = new MediaSessionSelector();
        MediaSessionEntry[] sessions = [Session("a"), Session("b", source: "Spotify")];
        Assert.True(selector.TryPin("b", sessions));

        // A stale id from a session that has closed, or one never
        // issued: refused, and the pin that was there still is.
        Assert.False(selector.TryPin("closed", sessions));
        Assert.Equal(new MediaSessionSelection("pinned", "b"),
            selector.Select(sessions, currentId: "a"));
        Assert.False(new MediaSessionSelector().TryPin("a", []));
    }

    [Fact]
    public void AutomaticAfterAPinStartsFromTheCardAsItStands()
    {
        var selector = new MediaSessionSelector();
        MediaSessionEntry[] sessions = [Session("a"), Session("b", source: "Spotify")];
        Assert.True(selector.TryPin("b", sessions));
        selector.UseAuto();

        // Nothing playing: asking for automatic does not itself jump
        // the card to Windows' current.
        Assert.Equal(new MediaSessionSelection("auto", "b"),
            selector.Select(sessions, currentId: "a"));
        // Something playing is automatic's business again.
        Assert.Equal("a", selector.Select(
            [Session("a", playing: true), Session("b", source: "Spotify")],
            currentId: "a").SelectedId);
    }

    [Fact]
    public void SessionIdsTellSameAppSessionsApartAndSurviveATrackChange()
    {
        var ids = new MediaSessionIds("a fixed test salt"u8.ToArray());
        var assigned = ids.Assign(["Chrome", "Spotify.exe", "Chrome"]);

        // Two Chrome tabs and Spotify: three sessions, three ids, none
        // of them the app id the phone must never be handed.
        Assert.Equal(3, assigned.Distinct().Count());
        Assert.All(assigned, id => Assert.True(MediaSessionIds.IsValidId(id)));
        // The track is no part of an id — the app ids are the whole
        // input — so the next song, or the next video in the same tab,
        // is assigned exactly the id a pin already holds.
        Assert.Equal(assigned, ids.Assign(["Chrome", "Spotify.exe", "Chrome"]));
        // The ordinal is among the app's own sessions, not the whole
        // list: the second Chrome session keeps its id whether or not
        // Spotify sits between the tabs.
        Assert.Equal(assigned[2], ids.Assign(["Chrome", "Chrome"])[1]);
        Assert.Equal(assigned[0], ids.Assign(["Chrome"])[0]);
    }

    [Fact]
    public void SessionIdsAreSaltedPerProcessAndStrictlyShaped()
    {
        var one = new MediaSessionIds("one process salt"u8.ToArray()).Assign(["Chrome"])[0];
        var other = new MediaSessionIds("another process"u8.ToArray()).Assign(["Chrome"])[0];
        Assert.NotEqual(one, other);
        Assert.Equal(32, one.Length);

        Assert.True(MediaSessionIds.IsValidId(one));
        Assert.False(MediaSessionIds.IsValidId(one.ToUpperInvariant()));
        Assert.False(MediaSessionIds.IsValidId(one[..31]));
        Assert.False(MediaSessionIds.IsValidId(one + "0"));
        Assert.False(MediaSessionIds.IsValidId(new string('g', 32)));
        Assert.False(MediaSessionIds.IsValidId("Chrome"));
        Assert.False(MediaSessionIds.IsValidId(null));
        Assert.False(MediaSessionIds.IsValidId(""));
    }

    [Fact]
    public void WindowsCurrentIsRecognisedByAppAndTrack()
    {
        MediaSessionEntry[] sessions =
        [
            Session("a", title: "Video"),
            Session("b", source: "Spotify.exe", title: "Song", artist: "Artist", playing: true),
        ];

        Assert.Equal("b", MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Spotify.exe", "Song", "Artist", true)));
        // A pause landing between the enumeration and the current
        // reading does not lose a session nothing else could be.
        Assert.Equal("b", MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Spotify.exe", "Song", "Artist", false)));
        // The track changed mid-read, the current session is a blank one
        // left out of the list, or there is no current: unknown, not a
        // guess at the app's only listed session.
        Assert.Null(MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Spotify.exe", "Next song", "Artist", true)));
        Assert.Null(MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Chrome", null, null, true)));
        Assert.Null(MediaSessionMatcher.MatchCurrent(sessions, null));
    }

    [Fact]
    public void IdenticalSessionsAreToldApartByPlaybackOrNotAtAll()
    {
        // Two tabs on the same video, one of them playing.
        MediaSessionEntry[] sessions =
        [
            Session("a", title: "Video"),
            Session("b", title: "Video", playing: true),
        ];
        Assert.Equal("b", MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Chrome", "Video", null, true)));
        Assert.Equal("a", MediaSessionMatcher.MatchCurrent(sessions,
            new MediaSessionReading("Chrome", "Video", null, false)));

        // Both paused on the same video: nothing in the API tells them
        // apart, so the current session is unknown for this poll.
        Assert.Null(MediaSessionMatcher.MatchCurrent(
            [Session("a", title: "Video"), Session("b", title: "Video")],
            new MediaSessionReading("Chrome", "Video", null, false)));
    }

    [Theory]
    [InlineData("Chrome", "Chrome")]
    [InlineData("chrome.exe", "Chrome")]
    [InlineData("Brave", "Brave")]
    [InlineData("brave.exe", "Brave")]
    [InlineData("MSEdge", "Edge")]
    [InlineData("msedge.exe", "Edge")]
    [InlineData("Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe", "Edge")]
    [InlineData("firefox.exe", "Firefox")]
    [InlineData("Mozilla.Firefox_n80bbvh6b1yt2", "Firefox")]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "Spotify")]
    [InlineData("vlc.exe", "VLC")]
    [InlineData("org.videolan.vlc", "VLC")]
    [InlineData("wmplayer.exe", "Windows Media Player")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe", "Windows Media Player")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Windows Media Player")]
    [InlineData("iTunes.exe", "iTunes")]
    [InlineData("AppleInc.AppleMusicWin_nzyj5cx40ttqa", "Apple Music")]
    [InlineData(@"C:\Program Files\VideoLAN\VLC\vlc.exe", "VLC")]
    public void CommonPlayersAreNamedFromTheIdsTheyRegister(string id, string expected) =>
        Assert.Equal(expected, MediaAppName.Display(id));

    [Fact]
    public void AnUnknownAppIsNamedPlainlyFromItsOwnId()
    {
        Assert.Equal("Night Player", MediaAppName.Display("com.example.NightPlayer"));
        Assert.Equal("night player", MediaAppName.Display("night-player.exe"));
        Assert.Equal("VLC Player", MediaAppName.Display("com.example.VLCPlayer"));
        // Exact recognition only: an app with a player's name inside its
        // own is itself, not the player.
        Assert.Equal("Chrome Cast Helper", MediaAppName.Display("ChromeCastHelper.exe"));
        // An underscore that is not a publisher hash is part of the name.
        Assert.Equal("my player", MediaAppName.Display("my_player.exe"));
    }

    [Fact]
    public void AnAppNameIsCleanedCappedAndNeverEmpty()
    {
        // The playing app supplied this string: control characters and a
        // bidi override do not reach the panel.
        Assert.Equal("Night Player", MediaAppName.Display("com.example.Night\u0001Player\u202e"));
        Assert.Equal(40, MediaAppName.Display(new string('a', 200) + ".exe").Length);
        // Nothing readable is the one label that claims nothing beyond
        // what is true, so a switcher row is never blank.
        foreach (var nothing in new[] { null, "", "   ", "\u0001\u202e", "...", "---.exe", "!App" })
        {
            Assert.Equal("Media app", MediaAppName.Display(nothing));
        }
    }

    [Theory]
    [InlineData("{\"id\":\"0123456789abcdef0123456789abcdef\"}", true, "0123456789abcdef0123456789abcdef")]
    [InlineData("{\"id\":null}", true, null)]
    [InlineData("{}", false, null)]
    [InlineData("{\"id\":null,\"extra\":1}", false, null)]
    [InlineData("{\"id\":null,\"id\":null}", false, null)]
    [InlineData("{\"Id\":null}", false, null)]
    [InlineData("{\"id\":42}", false, null)]
    [InlineData("{\"id\":true}", false, null)]
    [InlineData("{\"id\":[\"0123456789abcdef0123456789abcdef\"]}", false, null)]
    [InlineData("{\"id\":\"Chrome\"}", false, null)]
    [InlineData("{\"id\":\"C:\\\\Windows\\\\System32\\\\cmd.exe\"}", false, null)]
    [InlineData("{\"id\":\"0123456789ABCDEF0123456789ABCDEF\"}", false, null)]
    [InlineData("{\"id\":\"0123456789abcdef\"}", false, null)]
    [InlineData("{\"id\":\"\"}", false, null)]
    [InlineData("[null]", false, null)]
    [InlineData("null", false, null)]
    [InlineData("\"0123456789abcdef0123456789abcdef\"", false, null)]
    public void SelectBodyMustBeOneOpaqueIdOrNull(string json, bool valid, string? expected)
    {
        using var body = JsonDocument.Parse(json);
        Assert.Equal(valid, Validation.TryParseMediaSelect(body.RootElement, out var id));
        if (valid)
        {
            Assert.Equal(expected, id);
        }
    }

    [Fact]
    public void SessionsSerializeAsTheContract()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(
            new MediaSessionsState("pinned", "0123456789abcdef0123456789abcdef",
            [
                new MediaSessionState(
                    "0123456789abcdef0123456789abcdef", "Spotify", "Song", "Artist", false),
                new MediaSessionState(
                    "fedcba9876543210fedcba9876543210", "Chrome", "Video", null, true),
            ]), options));
        var root = doc.RootElement;

        Assert.Equal(["mode", "selectedId", "sessions"],
            root.EnumerateObject().Select(p => p.Name));
        Assert.Equal("pinned", root.GetProperty("mode").GetString());
        Assert.Equal("0123456789abcdef0123456789abcdef",
            root.GetProperty("selectedId").GetString());
        var row = root.GetProperty("sessions")[0];
        Assert.Equal(["id", "appName", "title", "artist", "isPlaying"],
            row.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Spotify", row.GetProperty("appName").GetString());
        Assert.False(row.GetProperty("isPlaying").GetBoolean());
        // A video with no artist is an explicit null, not a missing field.
        Assert.Equal(JsonValueKind.Null,
            root.GetProperty("sessions")[1].GetProperty("artist").ValueKind);
        Assert.True(root.GetProperty("sessions")[1].GetProperty("isPlaying").GetBoolean());
    }
}
