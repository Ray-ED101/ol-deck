using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The HTTP half of ol-DeckAgent: protocol v1 on the home LAN, exactly as
/// the phone already speaks it. It reports machine stats and runs a fixed
/// set of shortcuts for a paired phone. HTTP on the home network only:
/// never port-forward this. The window (see <see cref="MainForm"/>) owns
/// the lifetime; closing it hides to the tray and keeps serving, and only
/// Quit stops this server.
/// </summary>
internal sealed class AgentServer
{
    public const int Port = 8767;

    private readonly WebApplication _app;
    private readonly SystemSampler _sampler = new();
    private readonly PingMonitor _ping = new();

    public AgentServer(string[] args)
    {
        Pairing = new PairingService();
        // The folder keeps its v0.1 name on purpose: the paired-device store
        // must survive the rename to ol-DeckAgent, or every phone would have
        // to pair again.
        Tokens = new TokenStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RayedDeck", "paired-devices.json"));
        _app = Build(args);
    }

    /// <summary>Assembly version, so the window, the health endpoint and the
    /// file metadata can never disagree. Set once in Directory.Build.props.</summary>
    public static string Version { get; } =
        typeof(AgentServer).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public string HostName { get; } = Environment.MachineName;

    public PairingService Pairing { get; }

    public TokenStore Tokens { get; }

    public async Task StartAsync()
    {
        await _app.StartAsync();
        var stopping = _app.Lifetime.ApplicationStopping;
        _ = Task.Run(() => _sampler.RunAsync(stopping), CancellationToken.None);
        // Its own loop, so a ping that takes its full timeout can never
        // hold up a sample or a poll.
        _ = Task.Run(() => _ping.RunAsync(stopping), CancellationToken.None);
    }

    public async Task StopAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        // No request can arrive now, so the coalesced last-seen times the
        // window was showing are the ones that reach the disk.
        Tokens.Flush();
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
        bool IsAuthorized(HttpRequest request) =>
            Tokens.Authenticate(
                BearerToken(request),
                request.Headers["X-Deck-Device-Name"].FirstOrDefault()) is not null;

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

            return Pairing.TryPair(body.Code!) switch
            {
                PairAttempt.Success => Results.Json(new PairResponse(
                    Tokens.Issue(Validation.NormalizeDeviceName(body.DeviceName)), HostName)),
                // The fifth wrong code, or a lockout another attempt
                // started first: either way the same honest refusal.
                PairAttempt.LockedOut => Locked(),
                _ => Error(401, "That pairing code is not correct."),
            };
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

        app.MapPost("/api/v1/unpair", (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            Tokens.Revoke(BearerToken(request));
            return Results.Json(new OkResponse(true));
        });

        return app;
    }
}
