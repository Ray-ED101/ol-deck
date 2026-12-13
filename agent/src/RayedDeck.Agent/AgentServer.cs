using System.Text.Json;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// The HTTP half of ol-DeckAgent: protocol v1 on the home LAN, exactly as
/// the phone already speaks it. It reports machine stats and runs a fixed
/// set of shortcuts for a paired phone. HTTP on the home network only:
/// never port-forward this. The window (see <see cref="MainForm"/>) owns
/// the lifetime; closing it stops this server.
/// </summary>
internal sealed class AgentServer
{
    public const int Port = 8767;

    private readonly WebApplication _app;
    private readonly SystemSampler _sampler = new();
    private long _lastContactTicks;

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

    /// <summary>When a paired phone last made an authenticated request, for
    /// the window's status line. Null until one does; tracked internally, so
    /// the protocol itself is unchanged.</summary>
    public DateTimeOffset? LastContact
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastContactTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    public async Task StartAsync()
    {
        await _app.StartAsync();
        var stopping = _app.Lifetime.ApplicationStopping;
        _ = Task.Run(() => _sampler.RunAsync(stopping), CancellationToken.None);
    }

    public async Task StopAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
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

        bool IsAuthorized(HttpRequest request)
        {
            if (!Tokens.IsValid(BearerToken(request)))
            {
                return false;
            }

            Interlocked.Exchange(ref _lastContactTicks, DateTimeOffset.UtcNow.UtcTicks);
            return true;
        }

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

        // The name stays "rayed-deck-agent": it is protocol v1's identifier,
        // not the product name, and the phone may check it.
        app.MapGet("/api/v1/health", () =>
            Results.Json(new HealthResponse("rayed-deck-agent", Version, HostName, true)));

        app.MapPost("/api/v1/pair", async (HttpRequest request) =>
        {
            var body = await ReadJson<PairRequest>(request);
            if (body is null || !Validation.IsValidPairingCode(body.Code))
            {
                return Error(400, "Enter the 6-digit pairing code shown on the PC.");
            }

            return Pairing.TryPair(body.Code!) switch
            {
                PairAttempt.Success => Results.Json(new PairResponse(
                    Tokens.Issue(Validation.NormalizeDeviceName(body.DeviceName)), HostName)),
                PairAttempt.TooManyAttempts => Error(429,
                    "Too many wrong codes. A new pairing code is showing on the PC."),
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
            return Results.Json(new StateResponse(
                HostName,
                Environment.TickCount64 / 1000,
                sample.CpuPercent,
                sample.CpuHistory,
                WindowsSystem.Memory(),
                new NetworkState(sample.DownBytesPerSecond, sample.UpBytesPerSecond,
                    sample.HistoryDownBytesPerSecond),
                WindowsSystem.Disks(),
                sample.Processes,
                AudioVolume.State(),
                await media.GetAsync(),
                shortcuts.States()));
        });

        app.MapPost("/api/v1/actions/{id}", (string id, HttpRequest request) =>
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
                return Error(409, "That app is not installed on this PC.");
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
