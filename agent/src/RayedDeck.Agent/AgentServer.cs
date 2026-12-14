using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Features;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The HTTP half of ol-DeckAgent: protocol v1 on the home LAN, exactly as
/// the phone already speaks it. It reports machine stats and runs a fixed
/// set of shortcuts for a paired phone. HTTP on the home network only:
/// never port-forward this. The window (see <see cref="MainWindow"/>) owns
/// the lifetime; closing it hides to the tray and keeps serving, and only
/// Quit stops this server.
/// </summary>
internal sealed class AgentServer
{
    public const int Port = 8767;

    private readonly WebApplication _app;
    private readonly SystemSampler _sampler = new();
    private readonly PingMonitor _ping = new();
    // PC app logos, cached in memory against each executable's stamp;
    // Core owns when to extract again, the extractor is the Windows half.
    private readonly CustomAppIconService _customAppIcons =
        new(CustomAppIconExtractor.Stamp, CustomAppIconExtractor.Extract);

    public AgentServer(string[] args)
    {
        Pairing = new PairingService();
        // The folder keeps its v0.1 name on purpose: the paired-device store
        // must survive the rename to ol-DeckAgent, or every phone would have
        // to pair again. The custom apps and the log live beside it, each in
        // its own file, so no store's trouble can take another down, and an
        // upgrade that only replaces the executable touches none of them.
        var data = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RayedDeck");
        Log = new AgentLog(Path.Combine(data, "logs"));
        Tokens = new TokenStore(Path.Combine(data, "paired-devices.json"));
        CustomApps = new CustomAppStore(Path.Combine(data, "custom-apps.json"));
        if (CustomApps.LoadWarning is not null)
        {
            Log.Write(AgentLogLevel.Warning, "custom-apps-store",
                $"count={CustomApps.Apps.Count}");
        }

        Commands = new CommandStore(Path.Combine(data, "commands.json"));
        if (Commands.LoadWarning is not null)
        {
            Log.Write(AgentLogLevel.Warning, "commands-store",
                $"count={Commands.Custom.Count}");
        }

        PanelConfigs = new PanelConfigStore(Path.Combine(data, "panel-configs.json"));
        if (PanelConfigs.LoadWarning is not null)
        {
            Log.Write(AgentLogLevel.Warning, "panel-config-store");
        }

        _app = Build(args);
    }

    /// <summary>Assembly version, so the window, the health endpoint and the
    /// file metadata can never disagree. Set once in Directory.Build.props.</summary>
    public static string Version { get; } =
        typeof(AgentServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public string HostName { get; } = Environment.MachineName;

    public PairingService Pairing { get; }

    public TokenStore Tokens { get; }

    /// <summary>The programs chosen at the PC for the phone. Paths stay
    /// in here and its file; the protocol sees ids and labels only.</summary>
    public CustomAppStore CustomApps { get; }

    /// <summary>Each paired device's synced panel and any PC edit waiting
    /// for it, keyed by the id an authenticated token names.</summary>
    public PanelConfigStore PanelConfigs { get; }

    /// <summary>The built-in Windows shortcuts and the hotkeys made at
    /// the PC. The chords stay in here; the protocol sees ids, labels
    /// and the shortcut's words only.</summary>
    public CommandStore Commands { get; }

    /// <summary>One chosen program's own logo as PNG bytes, through the
    /// same cache the phone's icon endpoint uses, so the editor preview
    /// and the tile carry the same picture. Null is no logo, honestly.</summary>
    public byte[]? CustomAppIconPng(string id) =>
        _customAppIcons.Get(id, CustomApps.Lookup(id)).Png;

    /// <summary>The bounded rotating log. Fixed events with counts and
    /// outcomes only; see Core for what is never written.</summary>
    public AgentLog Log { get; }

    /// <summary>When this agent started, for the diagnostics.</summary>
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;

    public async Task StartAsync()
    {
        await _app.StartAsync();
        var stopping = _app.Lifetime.ApplicationStopping;
        _ = Task.Run(() => _sampler.RunAsync(stopping), CancellationToken.None);
        // Its own loop, so a ping that takes its full timeout can never
        // hold up a sample or a poll.
        _ = Task.Run(() => _ping.RunAsync(stopping), CancellationToken.None);
        Log.Write(AgentLogLevel.Info, "agent-started", $"version={Version} port={Port}");
    }

    public async Task StopAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        // No request can arrive now, so the coalesced last-seen times the
        // window was showing are the ones that reach the disk.
        Tokens.Flush();
        Log.Write(AgentLogLevel.Info, "agent-stopped");
    }

    private WebApplication Build(string[] args)
    {
        var media = new MediaSession();
        var shortcuts = new ShortcutLauncher();
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var builder = WebApplication.CreateBuilder(args);
        // A windowed app has no console to log to; startup failures are
        // shown in a message box by Program instead.
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://0.0.0.0:{Port}");
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 16 * 1024;
        });
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

        var app = builder.Build();

        static IResult Error(int status, string message) =>
            Results.Json(new ErrorResponse(message), statusCode: status);

        static string? BearerToken(HttpRequest request)
        {
            var header = request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? header["Bearer ".Length..].Trim()
                : null;
        }

        // Verifying also records the contact, so the window's device list
        // shows which phone is actually connected. The name header is the
        // phone's model; the store cleans it and never lets a blank or
        // generic one overwrite a known name.
        Guid? AuthenticatedDevice(HttpRequest request) =>
            Tokens.Authenticate(
                BearerToken(request),
                request.Headers["X-Deck-Device-Name"].FirstOrDefault());

        bool IsAuthorized(HttpRequest request) => AuthenticatedDevice(request) is not null;

        async Task<T?> ReadJson<T>(HttpRequest request) where T : class
        {
            try
            {
                return await request.ReadFromJsonAsync<T>(jsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException or InvalidOperationException)
            {
                return null;
            }
        }

        // The raw document, for the bodies Core checks strictly itself:
        // a typed read would already have coerced the very shapes those
        // checks exist to refuse.
        async Task<JsonDocument?> ReadJsonDocument(HttpRequest request)
        {
            try
            {
                return await JsonDocument.ParseAsync(request.Body);
            }
            catch (Exception ex) when (ex is JsonException or BadHttpRequestException
                                           or InvalidOperationException)
            {
                return null;
            }
        }

        // A panel config body, capped at the config's own 256 KiB rather
        // than the 16 KiB every other request keeps: the feature is raised
        // for this request alone, before a byte is read, and the read
        // itself counts, so a body with no length or a lying one stops at
        // the same place. Too large is its own answer, not bad JSON.
        async Task<(JsonDocument? Body, bool TooLarge)> ReadConfigJson(HttpRequest request)
        {
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()
                is { IsReadOnly: false } feature)
            {
                feature.MaxRequestBodySize = PanelConfigRules.MaxPayloadBytes;
            }

            if (request.ContentLength > PanelConfigRules.MaxPayloadBytes)
            {
                return (null, true);
            }

            try
            {
                using var stream = new MemoryStream();
                var buffer = new byte[8192];
                int read;
                while ((read = await request.Body.ReadAsync(buffer)) > 0)
                {
                    if (stream.Length + read > PanelConfigRules.MaxPayloadBytes)
                    {
                        return (null, true);
                    }

                    stream.Write(buffer, 0, read);
                }

                stream.Position = 0;
                return (await JsonDocument.ParseAsync(stream), false);
            }
            catch (BadHttpRequestException)
            {
                return (null, true);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return (null, false);
            }
        }

        // A conflict carries the revisions and nothing else: the phone
        // reads the documents themselves from the GET, with both in hand.
        static IResult ConfigConflict(PanelConfigWriteResult result) =>
            Results.Json(new JsonObject
            {
                ["revision"] = result.Revision,
                ["pendingRevision"] = result.PendingRevision,
            }, statusCode: 409);

        // A lockout refusal says roughly how long is left and nothing
        // else: never the code, never how close a guess was.
        IResult Locked()
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(Pairing.LockoutRemaining.TotalSeconds));
            return Error(429,
                "Pairing is temporarily locked after too many wrong codes. " +
                $"Try again in about {seconds} {(seconds == 1 ? "second" : "seconds")}.");
        }

        // The name stays "rayed-deck-agent": it is protocol v1's identifier,
        // not the product name, and the phone may check it. Pairing is
        // available only while a code is in force and no lockout runs.
        app.MapGet("/api/v1/health", () =>
            Results.Json(new HealthResponse(
                "rayed-deck-agent", Version, HostName, Pairing.IsPairingAvailable)));

        app.MapPost("/api/v1/pair", async (HttpRequest request) =>
        {
            // Locked is locked whatever the body says, so it is answered
            // before the body is even read.
            if (Pairing.IsLockedOut)
            {
                return Locked();
            }

            var body = await ReadJson<PairRequest>(request);
            if (body is null || !Validation.IsValidPairingCode(body.Code))
            {
                return Error(400, "Enter the 6-digit pairing code shown on the PC.");
            }

            // Outcomes only in the log: never the code that was tried,
            // the token that was issued, or the phone's name.
            switch (Pairing.TryPair(body.Code!))
            {
                case PairAttempt.Success:
                    var token = Tokens.Issue(Validation.NormalizeDeviceName(body.DeviceName));
                    Log.Write(AgentLogLevel.Info, "pairing-succeeded",
                        $"devices={Tokens.Devices.Count}");
                    return Results.Json(new PairResponse(token, HostName));
                case PairAttempt.LockedOut:
                    // The fifth wrong code, or a lockout another attempt
                    // started first: either way the same honest refusal.
                    Log.Write(AgentLogLevel.Warning, "pairing-locked");
                    return Locked();
                default:
                    return Error(401, "That pairing code is not correct.");
            }
        });

        app.MapGet("/api/v1/state", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var sample = _sampler.Snapshot();
            // The selected session and the list it was selected from, from
            // one reading, so the card and the switcher can never name
            // different sessions.
            var mediaReading = await media.GetAsync();
            return Results.Json(new StateResponse(
                HostName,
                Environment.TickCount64 / 1000,
                sample.CpuPercent,
                sample.CpuHistory,
                WindowsSystem.Memory(),
                new NetworkState(sample.DownBytesPerSecond, sample.UpBytesPerSecond,
                    sample.HistoryDownBytesPerSecond, _ping.CurrentMs),
                WindowsSystem.Disks(),
                sample.Processes,
                // Volume is read from Core Audio on every poll, never
                // cached, so a mute or a slider move is in the very next
                // state; the media cache is the short one in Core.
                AudioVolume.State(),
                mediaReading.Media,
                shortcuts.States(),
                sample.ProcessRankings,
                mediaReading.Sessions));
        });

        // The picture the state's artworkId named, and only that picture:
        // the id must be a real artwork id and still be the current one,
        // so this can never be talked into serving a file. A track change
        // between the state and this fetch is an honest 404, and the next
        // state names the new id.
        app.MapGet("/api/v1/media/artwork/{id}", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var artwork = media.CurrentArtwork;
            return MediaArtwork.IsValidId(id) && artwork is not null && artwork.Id == id
                ? Results.Bytes(artwork.Bytes, artwork.ContentType)
                : Error(404, "That artwork is not available.");
        });

        app.MapPost("/api/v1/actions/{id}", async (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            if (!DeckActions.IsKnown(id))
            {
                return Error(404, "Unknown action.");
            }

            if (!shortcuts.IsAvailable(id))
            {
                return Error(409, id == DeckActions.SleepPc
                    ? "Sleep is not available on this PC."
                    : "That app is not installed on this PC.");
            }

            // The media controls are the media session's, not the shortcut
            // launcher's: they have to reach the selected session, and
            // only a PC with no session at all gets a global media key.
            // A refusal there is the action response itself, as a refused
            // seek is.
            if (DeckActions.IsMediaKey(id))
            {
                var controlled = await media.ControlAsync(id);
                return Results.Json(controlled, statusCode: controlled.Ok ? 200 : 409);
            }

            try
            {
                return Results.Json(new ActionResponse(true, shortcuts.Run(id)));
            }
            catch (InvalidOperationException ex)
            {
                return Error(409, ex.Message);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
            {
                return Error(500, "That action could not be run on this PC.");
            }
        });

        // The one position a paired phone may ask for. The body is read
        // as raw JSON and checked strictly in Core, so a string or a
        // fraction is a 400 rather than a coerced seek; the media session
        // clamps what is left into the track and owns every refusal.
        app.MapPost("/api/v1/media/seek", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            using var body = await ReadJsonDocument(request);
            if (body is null
                || !Validation.TryParseSeekPositionMs(body.RootElement, out var positionMs))
            {
                return Error(400, "Seek position must be a whole number of milliseconds, 0 or more.");
            }

            var result = await media.SeekAsync(positionMs);
            return Results.Json(result, statusCode: result.Ok ? 200 : 409);
        });

        // Which media session the card shows: an opaque id the state just
        // offered, to pin it, or null for automatic. The body is checked
        // strictly in Core, so an app id, a path or a number is a 400
        // rather than something interpreted; a well-shaped id whose
        // session has closed is the media session's honest 409.
        app.MapPost("/api/v1/media/select", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            using var body = await ReadJsonDocument(request);
            if (body is null || !Validation.TryParseMediaSelect(body.RootElement, out var id))
            {
                return Error(400,
                    "Media selection must be a session id from the state, or null for automatic.");
            }

            var result = await media.SelectAsync(id);
            return Results.Json(result, statusCode: result.Ok ? 200 : 409);
        });

        app.MapPost("/api/v1/volume", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var body = await ReadJson<VolumeRequest>(request);
            if (body is null || !Validation.IsValidVolumeLevel(body.Level))
            {
                return Error(400, "Volume level must be a whole number from 0 to 100.");
            }

            return AudioVolume.TrySetLevel(body.Level!.Value)
                ? Results.Json(new VolumeResponse(true, body.Level.Value))
                : Error(409, "No audio output device is available.");
        });

        // The programs chosen at the PC, as ids and labels only. An
        // older phone never asks; an older agent 404s the route itself,
        // which is how a newer phone knows there are no PC app tiles to
        // offer. The state response is unchanged by any of this.
        app.MapGet("/api/v1/custom-apps", (HttpRequest request) =>
            IsAuthorized(request)
                ? Results.Json(new CustomAppsResponse(CustomApps.States()))
                : Error(401, "This phone is not paired with the PC."));

        // One of those programs' own icon, so its tile carries the real
        // logo rather than a picture chosen for it. The id is the whole
        // request, exactly as a launch: malformed is a 400 before any
        // lookup, and an unknown id, a program that is gone and a
        // program with no icon of its own are each an honest 404 the
        // phone falls back from — never Windows' generic program
        // picture passed off as a logo, and never a path in the answer.
        // The PNG is bounded in Core, and no-cache because the program
        // behind an id can be updated in place: the agent's own cache
        // makes asking again cheap, and a phone holding a stale logo
        // would be showing the wrong one. An older agent 404s the route
        // itself, which a newer phone reads the same way.
        app.MapGet("/api/v1/custom-apps/{id}/icon", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var icon = _customAppIcons.Get(id, CustomApps.Lookup(id));
            if (icon.Png is not { } png)
            {
                return Error(icon.HttpStatusCode, icon.Status switch
                {
                    CustomAppIconStatus.MalformedId =>
                        "That is not a PC app id this agent issued.",
                    CustomAppIconStatus.Unknown =>
                        "That PC app is not on this PC any more.",
                    _ => "That PC app has no icon to show.",
                });
            }

            request.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            return Results.Bytes(png, "image/png");
        });

        // Open one of those programs. The id is the whole request: no
        // body is read, so there is nowhere for a path, an argument or a
        // command to arrive. A malformed id is refused before any
        // lookup, an id nobody registered (or that was removed at the
        // PC) is a 404, and a program that is gone, needs administrator
        // rights or will not start is the launcher's honest 409.
        app.MapPost("/api/v1/custom-apps/{id}/launch", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var lookup = CustomApps.Lookup(id);
            if (lookup.Status == CustomAppLookupStatus.MalformedId)
            {
                return Error(400, "That is not a PC app id this agent issued.");
            }

            if (lookup.App is not { } customApp)
            {
                return Error(404, "That PC app is not on this PC any more.");
            }

            var launch = CustomAppLauncher.Launch(customApp);
            Log.Write(
                launch.Ok ? AgentLogLevel.Info : AgentLogLevel.Warning,
                launch.Ok ? "custom-app-opened" : "custom-app-launch-failed",
                $"outcome={launch.Outcome}");
            return launch.Ok
                ? Results.Json(new ActionResponse(true, launch.Message))
                : Error(409, launch.Message);
        });

        // The commands a tile may name: fixed Windows shortcuts and
        // the hotkeys made in the PC editor, as ids, labels, kinds, the
        // shortcut's words and icon names. An older agent 404s the route
        // itself, which is how a newer phone knows there are no command
        // tiles to offer.
        app.MapGet("/api/v1/commands", (HttpRequest request) =>
            IsAuthorized(request)
                ? Results.Json(new CommandsResponse(Commands.States()))
                : Error(401, "This phone is not paired with the PC."));

        // Press one of those chords. The id is the whole request: no
        // body is read, so there is nowhere for a key, a path, an
        // argument or a shell to arrive, and no command definition is
        // ever accepted from the phone. Malformed is a 400 before any
        // lookup, a removed hotkey is a 404, and Windows refusing the
        // input — an administrator program in front, usually — is an
        // honest 409. Success says the shortcut was sent, never that a
        // recording started or a screenshot exists: Game Bar may be off
        // and the program in front may not care, and this agent cannot
        // see either.
        app.MapPost("/api/v1/commands/{id}/run", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var lookup = Commands.Lookup(id);
            if (lookup.Status == CommandLookupStatus.MalformedId)
            {
                return Error(400, "That is not a command id this agent issued.");
            }

            if (lookup.Command is not { } command)
            {
                return Error(404, "That command is not on this PC any more.");
            }

            var sent = Native.TrySendChord(command.Modifiers, command.KeyId);
            Log.Write(
                sent ? AgentLogLevel.Info : AgentLogLevel.Warning,
                sent ? "command-sent" : "command-refused",
                $"kind={command.Kind}");
            return sent
                ? Results.Json(new ActionResponse(true,
                    $"{command.Detail} shortcut sent."))
                : Error(409,
                    "Windows would not take that shortcut. An administrator "
                    + "program in front, or the lock screen, is the usual reason.");
        });

        // The phone's whole panel, revisioned. Identity is the token's
        // device and never anything in a body, so one paired phone cannot
        // read or write another's panel even by asking. The document is
        // checked strictly in Core — unknown fields, mistyped values, a
        // path where an action belongs — and the store owns the revision
        // rules; this is only the wire. Revisions are logged, never the
        // document, its name or its labels.
        app.MapGet("/api/v1/panel-config", (HttpRequest request) =>
            AuthenticatedDevice(request) is { } deviceId
                ? Results.Json(PanelConfigStore.StateJson(PanelConfigs.Get(deviceId)))
                : Error(401, "This phone is not paired with the PC."));

        app.MapPut("/api/v1/panel-config", async (HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var (body, tooLarge) = await ReadConfigJson(request);
            using var document = body;
            if (tooLarge)
            {
                return Error(413, "That panel config is larger than this agent accepts.");
            }

            string? error = null;
            if (document is null
                || !PanelConfigCodec.TryParsePut(
                    document.RootElement, out var baseRevision, out var config, out error)
                || config is null)
            {
                return Error(400, error ?? "That panel config could not be read.");
            }

            try
            {
                var result = PanelConfigs.PutFromPhone(deviceId, baseRevision, config);
                if (result.Status == PanelConfigWriteStatus.Accepted)
                {
                    Log.Write(AgentLogLevel.Info, "panel-config-synced",
                        $"revision={result.Revision}");
                    return Results.Json(new JsonObject { ["revision"] = result.Revision });
                }

                return result.Status == PanelConfigWriteStatus.Conflict
                    ? ConfigConflict(result)
                    : Error(result.Status == PanelConfigWriteStatus.Invalid ? 400 : 503,
                        result.Error ?? "That panel config could not be stored.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write(AgentLogLevel.Warning, "panel-config-save-failed");
                return Error(500, "That panel config could not be saved on this PC.");
            }
        });

        // The phone applied the pending PC edit. The same revision asked
        // for twice is the same success, because an answer can be lost on
        // the LAN; a revision this store is not holding is a conflict.
        app.MapPost("/api/v1/panel-config/ack", async (HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var (body, tooLarge) = await ReadConfigJson(request);
            using var document = body;
            if (tooLarge)
            {
                return Error(413, "That request is larger than this agent accepts.");
            }

            string? error = null;
            if (document is null
                || !PanelConfigCodec.TryParseAck(document.RootElement, out var revision, out error))
            {
                return Error(400, error ?? "That acknowledgement could not be read.");
            }

            try
            {
                var result = PanelConfigs.Acknowledge(deviceId, revision);
                if (result.Status == PanelConfigWriteStatus.Accepted)
                {
                    Log.Write(AgentLogLevel.Info, "panel-config-applied",
                        $"revision={result.Revision}");
                    return Results.Json(new JsonObject { ["revision"] = result.Revision });
                }

                return result.Status == PanelConfigWriteStatus.Conflict
                    ? ConfigConflict(result)
                    : Error(503, result.Error ?? "Panel configs are unavailable this run.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write(AgentLogLevel.Warning, "panel-config-save-failed");
                return Error(500, "That panel config could not be saved on this PC.");
            }
        });

        app.MapPost("/api/v1/unpair", (HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            Tokens.Revoke(BearerToken(request));
            try
            {
                // The panel goes with the pairing; a config file that will
                // not be written leaves an entry no token can ever name.
                PanelConfigs.Remove(deviceId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write(AgentLogLevel.Warning, "panel-config-save-failed");
            }

            return Results.Json(new OkResponse(true));
        });

        return app;
    }
}
