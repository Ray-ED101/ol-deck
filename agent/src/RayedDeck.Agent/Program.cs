using System.Net.Sockets;
using System.Text.Json;
using RayedDeck.Agent;
using RayedDeck.Core;

// rayed. deck agent v0.1 — a small home-LAN companion for the Android panel.
// It reports machine stats and runs a fixed set of shortcuts for a paired
// phone. HTTP on the home network only: never port-forward this.

const int Port = 8767;
const string Version = "0.1.0";

var hostName = Environment.MachineName;
var pairing = new PairingService();
var tokens = new TokenStore(Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "RayedDeck", "paired-devices.json"));
var sampler = new SystemSampler();
var media = new MediaSession();
var shortcuts = new ShortcutLauncher();
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

pairing.CodeChanged += info =>
    Console.WriteLine($"  New pairing code: {info.Code}  (valid until {info.ExpiresAt.ToLocalTime():HH:mm})");

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.SetMinimumLevel(LogLevel.Warning);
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

string? BearerToken(HttpRequest request)
{
    var header = request.Headers.Authorization.ToString();
    return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        ? header["Bearer ".Length..].Trim()
        : null;
}

bool IsAuthorized(HttpRequest request) => tokens.IsValid(BearerToken(request));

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

app.MapGet("/api/v1/health", () =>
{
    _ = pairing.Current; // rotate + print a fresh code if the old one expired
    return Results.Json(new HealthResponse("rayed-deck-agent", Version, hostName, true));
});

app.MapPost("/api/v1/pair", async (HttpRequest request) =>
{
    var body = await ReadJson<PairRequest>(request);
    if (body is null || !Validation.IsValidPairingCode(body.Code))
    {
        return Error(400, "Enter the 6-digit pairing code shown on the PC.");
    }

    return pairing.TryPair(body.Code!) switch
    {
        PairAttempt.Success => Results.Json(new PairResponse(
            tokens.Issue(Validation.NormalizeDeviceName(body.DeviceName)), hostName)),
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

    var sample = sampler.Snapshot();
    return Results.Json(new StateResponse(
        hostName,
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

    tokens.Revoke(BearerToken(request));
    return Results.Json(new OkResponse(true));
});

var stopping = app.Lifetime.ApplicationStopping;
_ = Task.Run(() => sampler.RunAsync(stopping), CancellationToken.None);
_ = Task.Run(async () =>
{
    // Print a fresh code on the console soon after the old one expires,
    // even if no phone is talking to the agent.
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
    try
    {
        while (await timer.WaitForNextTickAsync(stopping))
        {
            _ = pairing.Current;
        }
    }
    catch (OperationCanceledException)
    {
        // Agent is shutting down.
    }
}, CancellationToken.None);

try
{
    await app.StartAsync();
}
catch (IOException ex) when (ex.InnerException is SocketException
{ SocketErrorCode: SocketError.AddressAlreadyInUse })
{
    Console.Error.WriteLine(
        $"Port {Port} is already in use. Is the rayed. deck agent already running? " +
        "Close the other copy and try again.");
    return 1;
}

var addresses = WindowsSystem.LocalIPv4Addresses();
var code = pairing.Current;
Console.WriteLine();
Console.WriteLine("  rayed. deck agent v0.1");
Console.WriteLine($"  PC: {hostName}");
Console.WriteLine(addresses.Count > 0
    ? $"  Address: {string.Join(", ", addresses.Select(a => $"{a}:{Port}"))}"
    : $"  Address: no local network address found (port {Port}). Is this PC on Wi-Fi/Ethernet?");
Console.WriteLine($"  Pairing code: {code.Code}  (valid until {code.ExpiresAt.ToLocalTime():HH:mm})");
Console.WriteLine();
Console.WriteLine("  On the phone: join the same home Wi-Fi, open rayed. deck,");
Console.WriteLine("  enter this PC's address and the pairing code above.");
Console.WriteLine("  If Windows Firewall asks, allow Private networks only.");
Console.WriteLine("  Home network only — never port-forward this agent to the internet.");
Console.WriteLine("  Press Ctrl+C to stop.");
Console.WriteLine();

await app.WaitForShutdownAsync();
return 0;
