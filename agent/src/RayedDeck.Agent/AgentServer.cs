using System.Diagnostics;
using System.Runtime.InteropServices;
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
    private readonly SystemSampler _sampler;
    private readonly PingMonitor _ping;
    // The per-app sessions and the opaque ids issued for them; the map
    // back to a session exists only in here.
    private readonly AppAudioSessions _appAudio = new();
    // The v0.7.5 device readings, each cached and fault-isolated on
    // its own; the core sampler above is untouched by any of them.
    private readonly DisplayBrightness _displays;
    // The one process snapshot every app tile shares, and the panel
    // controls with a cache a control; neither touches the sampler.
    private readonly AppProcesses _processes;
    private readonly TaskbarApps _taskbar;
    private readonly WindowsControlRunner _controls = new();
    private readonly AudioDevices _audioDevices = new();
    private readonly CpuTemperature _cpuTemperature;
    private readonly GameBarRecording _recording;
    // PC app logos, cached in memory against each executable's stamp;
    // Core owns when to extract again, the extractor is the Windows half.
    private readonly CustomAppIconService _customAppIcons =
        new(CustomAppIconExtractor.Stamp, CustomAppIconExtractor.Extract);
    // The live diagnostics every section counts itself into: one
    // tracker for the sampler and the poll together, so the report
    // is one summary and the log one line in ten minutes at most.
    private readonly DiagnosticsState _diagnostics = new();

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
        // Whichever executable made the data first, it stays the
        // person's: switching modes never locks the pairing away.
        Elevation.EnsureUserAccess(data);
        Log = new AgentLog(Path.Combine(data, "logs"));
        _sampler = new SystemSampler(Log, _diagnostics);
        _cpuTemperature = new CpuTemperature(Log);
        _recording = new GameBarRecording(Log, _sampler, _diagnostics);
        _displays = new DisplayBrightness(Log);
        _processes = new AppProcesses(Log, _diagnostics);
        _taskbar = new TaskbarApps(_processes);
        _ping = new PingMonitor();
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

        TileIcons = new TileIconStore(Path.Combine(data, "tile-icons"));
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

    /// <summary>Custom tile icons per device, by opaque id only.</summary>
    public TileIconStore TileIcons { get; }

    /// <summary>The editor's phone-rendered preview: one draft request
    /// a device and the tiles the phone rendered for it, in memory
    /// only. The editor window sets the draft; the routes below are
    /// the phone's half.</summary>
    public EditorRenderService EditorRenders { get; } = new();

    /// <summary>Quitting, begun once however many doors ask.</summary>
    public ShutdownCoordinator Shutdown { get; } = new();

    /// <summary>The built-in Windows shortcuts and the hotkeys made at
    /// the PC. The chords stay in here; the protocol sees ids, labels
    /// and the shortcut's words only.</summary>
    public CommandStore Commands { get; }

    /// <summary>One chosen program's own logo as PNG bytes, through the
    /// same cache the phone's icon endpoint uses, so the editor preview
    /// and the tile carry the same picture. Null is no logo, honestly.</summary>
    public byte[]? CustomAppIconPng(string id) =>
        _customAppIcons.Get(id, CustomApps.Lookup(id)).Png;

    /// <summary>One state reading, timed: a section taking a tenth of
    /// a second or more is counted in the live diagnostics, fixed
    /// word and duration only, and summarised in the log at most
    /// once in ten minutes however many sections are slow. The sampler has said
    /// this of its own sections since v0.7.3; the poll's readings —
    /// WMI, COM, DDC/CI, the shell — never did, so "the agent is hot"
    /// could only be guessed at. Wall time, said plainly: a monitor
    /// slow to answer DDC/CI waits here without burning a core, so a
    /// line names where to look, not a CPU figure.</summary>
    private T Timed<T>(string section, Func<T> read)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            return read();
        }
        finally
        {
            NoteSlow(section, Stopwatch.GetElapsedTime(started));
        }
    }

    private async Task<T> TimedAsync<T>(string section, Func<Task<T>> read)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            return await read();
        }
        finally
        {
            NoteSlow(section, Stopwatch.GetElapsedTime(started));
        }
    }

    private void NoteSlow(string section, TimeSpan elapsed)
    {
        if (_diagnostics.NoteSection(section, elapsed, DateTimeOffset.UtcNow)
            is { } summary)
        {
            Log.Write(AgentLogLevel.Warning, "slow-summary", summary);
        }
    }

    /// <summary>The whole diagnostics report as clipboard text, in
    /// one call for the window's one button: versions and counts,
    /// the serving copy's mode and integrity, the latest recording
    /// reading with its signals, the last app close or none, the
    /// slow-section summary and the recent log. The recording is
    /// read first (through its own two-second cache), so a report
    /// copied while a recording runs carries that moment's signals
    /// even where no phone has polled; a first reading has no write
    /// baseline yet and says unknown rather than inventing a rate.
    /// Nothing here can carry a code, a token, a title, an address
    /// or a path (see Core).</summary>
    public string DiagnosticsText(NetworkCategory networkCategory)
    {
        _ = _recording.State();
        return new AgentDiagnostics(
            Version,
            RuntimeInformation.OSDescription,
            RuntimeInformation.ProcessArchitecture.ToString(),
            Port,
            Math.Max(0, (long)(DateTimeOffset.UtcNow - StartedAt).TotalSeconds),
            Tokens.Devices.Count,
            CustomApps.Apps.Count,
            AutoStart.IsEnabled(),
            networkCategory,
            Log.RecentLines(),
            _diagnostics.Snapshot(
                AgentModeRules.ModeName(Elevation.IsAdmin),
                AppCloseRules.IntegrityWord(Elevation.OwnIntegrity),
                DateTimeOffset.UtcNow)).Format();
    }

    /// <summary>The editor's view of the same cached device readings
    /// the state carries, so a tile is made from what the phone will
    /// be offered.</summary>
    public IReadOnlyList<DisplayState>? Displays() => _displays.State();

    public IReadOnlyList<TaskbarAppState>? Taskbar() => _taskbar.State();

    /// <summary>The selected adapter's real name from the sampler's
    /// latest reading, or null where no GPU reading has landed. A
    /// read of what the sampler already holds: the editor asks for
    /// no collection of its own, and the cadence is untouched.</summary>
    public string? GpuName() => _sampler.Snapshot().Gpu.AdapterName;

    public byte[]? TaskbarIconPng(string id) => _taskbar.IconPng(id);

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
        Log.Write(AgentLogLevel.Info, "agent-started",
            $"version={Version} port={Port} "
            + $"admin={(Elevation.IsAdmin ? "true" : "false")} "
            + $"integrity={AppCloseRules.IntegrityWord(Elevation.OwnIntegrity)}");
    }

    /// <summary>Stops the host and flushes the stores. Every await is
    /// ConfigureAwait(false) and the caller runs this off the UI thread
    /// under a bound (see Program): the v0.7.0 quit bug was this stop
    /// blocked on with GetResult() on the WPF thread after the
    /// dispatcher had shut down, its continuations posted to a loop
    /// that would never turn again, the process headless forever. The
    /// host's own shutdown timeout is set short in Build, so a phone
    /// holding a connection open cannot stretch this either.</summary>
    public async Task StopAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
        // No request can arrive now, so the coalesced last-seen times the
        // window was showing are the ones that reach the disk.
        Tokens.Flush();
        Log.Write(AgentLogLevel.Info, "agent-stopped");
    }

    /// <summary>The programs chosen at the PC with their real running
    /// state, or null where the shared enumeration failed whole. The
    /// paths stay in the store; the wire sees the id, the label and
    /// whether the program runs.</summary>
    private IReadOnlyList<PcAppState>? PcApps(ProcessSnapshot? held) =>
        held is { } snapshot
            ? CustomApps.Apps.Select(app => new PcAppState(
                app.Id, app.Label,
                snapshot.Target(app.ExecutablePath).Running == true)).ToList()
            : null;

    private WebApplication Build(string[] args)
    {
        var media = new MediaSession();
        var shortcuts = new ShortcutLauncher(_processes);
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var builder = WebApplication.CreateBuilder(args);
        // A windowed app has no console to log to; startup failures are
        // shown in a message box by Program instead.
        builder.Logging.ClearProviders();
        // Graceful, briefly: a poll in flight finishes, a connection a
        // phone is merely holding does not keep the process alive for
        // the host's default half minute.
        builder.Services.Configure<Microsoft.Extensions.Hosting.HostOptions>(
            options => options.ShutdownTimeout = TimeSpan.FromSeconds(3));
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

        // A panel config body, capped at the config's own 1 MiB rather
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

        // A raw body inside a cap of its own, the config read's rule
        // without the JSON: the feature is raised for this request
        // alone, before a byte is read, and the read itself counts, so
        // a body with no length or a lying one stops at the same place.
        async Task<(byte[]? Body, bool TooLarge)> ReadCappedBody(HttpRequest request, int cap)
        {
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>()
                is { IsReadOnly: false } feature)
            {
                feature.MaxRequestBodySize = cap;
            }

            if (request.ContentLength > cap)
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
                    if (stream.Length + read > cap)
                    {
                        return (null, true);
                    }

                    stream.Write(buffer, 0, read);
                }

                return (stream.ToArray(), false);
            }
            catch (BadHttpRequestException)
            {
                return (null, true);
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
            var mediaReading = await TimedAsync("media", media.GetAsync);
            // The one app snapshot this poll answers from, timed as
            // itself: shortcuts, the taskbar, the PC apps and the
            // temperature's monitor check all read it, where each
            // asking the two-second cache in turn could enumerate
            // every process and window again once a slow poll ran
            // past the cache — and blame the section that happened
            // to ask.
            var apps = Timed("app-snapshot", _processes.Current);
            return Results.Json(new StateResponse(
                HostName,
                Environment.TickCount64 / 1000,
                sample.CpuPercent,
                sample.CpuHistory,
                WindowsSystem.Memory(),
                new NetworkState(sample.DownBytesPerSecond, sample.UpBytesPerSecond,
                    sample.HistoryDownBytesPerSecond, _ping.CurrentMs),
                Timed("disks", WindowsSystem.Disks),
                sample.Processes,
                // Volume is read from Core Audio on every poll, never
                // cached, so a mute or a slider move is in the very next
                // state; the media cache is the short one in Core.
                Timed("volume", AudioVolume.State),
                mediaReading.Media,
                Timed("shortcuts", () => shortcuts.States(apps)),
                sample.ProcessRankings,
                mediaReading.Sessions,
                sample.Gpu,
                // A quarter-second reading of the default device's
                // sessions, so polling phones share one enumeration and
                // a slider move is in the next state but one at worst.
                Timed("app-audio", _appAudio.State),
                // Only an already-installed hardware monitor's WMI
                // sensor, never ACPI or a driver of ours; see
                // CpuTemperature. Null on the ordinary PC.
                CpuTemperatureCelsius: Timed("cpu-temperature", () => _cpuTemperature.Celsius(apps)),
                // Each cached and fault-isolated: a monitor that will
                // not answer DDC/CI, a shortcut that will not resolve
                // or Core Audio having a bad minute costs its own field
                // alone, never this state.
                Displays: Timed("displays", _displays.State),
                TaskbarApps: Timed("taskbar", () => _taskbar.State(apps)),
                WindowsControls: Timed("controls", _controls.States),
                AudioDevices: Timed("audio-devices", _audioDevices.State),
                // The chosen programs lit or not, from the same
                // snapshot the fixed apps and a saved taskbar tile
                // were just read from.
                PcApps: Timed("pc-apps", () => PcApps(apps)),
                // The processor's real name, read once; and Game Bar
                // recording as the capture service and the clip it is
                // writing prove it, cached and fault-isolated, never
                // inferred from a tap.
                CpuName: WindowsSystem.CpuName(),
                ScreenRecording: Timed("recording", _recording.State),
                AgentAdmin: Elevation.IsAdmin));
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
                // An app toggles, and a close the program refused is
                // the action response itself at 409, still running
                // said plainly, as a refused media control above is.
                var result = shortcuts.Run(id);
                return Results.Json(result, statusCode: result.Ok ? 200 : 409);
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

        // One app session's volume or mute. The body is checked strictly
        // in Core, so a process id, a path, an extra field or a change
        // that changes nothing is a 400 rather than something
        // interpreted; the id is matched against a fresh reading of the
        // default device, so a session that closed or a device that
        // changed is an honest 404, and a session Windows will not move
        // a 409. The master volume is the endpoint above, untouched.
        app.MapPost("/api/v1/app-volume", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            using var body = await ReadJsonDocument(request);
            if (body is null
                || !Validation.TryParseAppVolume(body.RootElement, out var change)
                || change is null)
            {
                return Error(400,
                    "App volume needs a session id from the state and a level "
                    + "from 0 to 100, a mute, or both.");
            }

            var result = _appAudio.Set(change);
            return result.Status switch
            {
                AppAudioSetStatus.Done => Results.Json(result.Response),
                AppAudioSetStatus.Unknown =>
                    Error(404, "That app session is not on this PC any more."),
                _ => Error(409, "Windows would not change that app's volume."),
            };
        });

        // A display's real brightness. The body is checked strictly
        // in Core — an opaque id and a whole percent — the id is
        // matched against this PC's displays as just read, a drag
        // never re-enumerating them a level, and success is the
        // display read back, never the level asked for.
        app.MapPost("/api/v1/brightness", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            using var body = await ReadJsonDocument(request);
            if (body is null
                || !Validation.TryParseBrightness(body.RootElement, out var id, out var level)
                || id is null)
            {
                return Error(400,
                    "Brightness needs a display id from the state and a level "
                    + "from 0 to 100.");
            }

            var result = await _displays.SetAsync(id, level);
            return result.Status switch
            {
                BrightnessStatus.Done => Results.Json(result.Response),
                BrightnessStatus.Unknown =>
                    Error(404, "That display is not on this PC any more."),
                _ => Error(409,
                    "That display would not change its brightness. DDC/CI may "
                    + "be switched off in the monitor's own menu, or a dock "
                    + "may not pass it."),
            };
        });

        // One pinned taskbar app, opened or closed gracefully. The id
        // is the whole request; no body is read, so there is nowhere
        // for a path or an argument to arrive. A program that will
        // not close is a 409 carrying the toggle's own answer, still
        // running said plainly — nothing is ever force-killed.
        app.MapPost("/api/v1/taskbar/{id}/toggle", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            if (!CustomAppRules.IsValidId(id))
            {
                return Error(400, "That is not a taskbar app id this agent issued.");
            }

            var result = _taskbar.Toggle(id);
            return result.Status switch
            {
                TaskbarToggleStatus.Done => Results.Json(result.Response),
                TaskbarToggleStatus.Unknown =>
                    Error(404, "That app is not pinned to this PC's taskbar any more."),
                _ => Results.Json(result.Response, statusCode: 409),
            };
        });

        // That pinned program's own icon, as a PC app's logo is served.
        app.MapGet("/api/v1/taskbar/{id}/icon", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            if (!CustomAppRules.IsValidId(id))
            {
                return Error(400, "That is not a taskbar app id this agent issued.");
            }

            if (_taskbar.IconPng(id) is not { } png)
            {
                return Error(404, _taskbar.Knows(id)
                    ? "That taskbar app has no icon to show."
                    : "That app is not pinned to this PC's taskbar any more.");
            }

            request.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            return Results.Bytes(png, "image/png");
        });

        // One fixed Windows panel control. The id is Core's list or
        // nothing; a toggle moves behind its guard and is read back,
        // an action keeps its real chord or page, and an unavailable
        // control says so. The log gets the control and a fixed
        // outcome word, never a value, a name or a credential.
        app.MapPost("/api/v1/windows-control/{id}/run", (string id, HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            if (WindowsControls.Find(id) is not { } control)
            {
                return Error(404, "Unknown Windows control.");
            }

            var outcome = _controls.Run(control);
            Log.Write(
                outcome.Response.Ok ? AgentLogLevel.Info : AgentLogLevel.Warning,
                outcome.Response.Ok ? "windows-control-run" : "windows-control-refused",
                $"control={control.Id} outcome={outcome.Diagnostic ?? "ok"}");
            return Results.Json(
                outcome.Response, statusCode: outcome.Response.Ok ? 200 : 409);
        });

        // The default sound device, output or input, all three roles
        // and read back. Strict body, opaque id, a device that was
        // unplugged meanwhile an honest 404.
        app.MapPost("/api/v1/audio-default", async (HttpRequest request) =>
        {
            if (!IsAuthorized(request))
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            using var body = await ReadJsonDocument(request);
            if (body is null
                || !Validation.TryParseAudioDefault(body.RootElement, out var id, out var kind)
                || id is null || kind is null)
            {
                return Error(400,
                    "A sound device needs an id from the state and a kind of "
                    + "output or input.");
            }

            var result = _audioDevices.SetDefault(id, kind);
            return result.Status switch
            {
                AudioDefaultStatus.Done => Results.Json(result.Response),
                AudioDefaultStatus.Unknown =>
                    Error(404, "That sound device is not on this PC any more."),
                _ => Error(409, "Windows would not make that the default device."),
            };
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

            var launch = CustomAppLauncher.Launch(customApp, _processes);
            Log.Write(
                launch.Ok ? AgentLogLevel.Info : AgentLogLevel.Warning,
                launch.Ok ? "custom-app-opened" : "custom-app-launch-failed",
                $"outcome={launch.Outcome}");
            return launch.Ok
                ? Results.Json(new ActionResponse(true, launch.Message))
                : Error(409, launch.Message);
        });

        // One of those programs, opened or closed gracefully, in the
        // taskbar toggle's exact shape. The id is the whole request
        // and no body is read; malformed is a 400 before any lookup, a
        // removed program a 404, and a program that will not close —
        // unsaved work, the tray, administrator rights — a 409
        // carrying the toggle's own answer, still running said
        // plainly. Nothing is ever force-killed, and the launch above
        // stays open-only for an older phone.
        app.MapPost("/api/v1/custom-apps/{id}/toggle", (string id, HttpRequest request) =>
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

            var toggle = CustomAppLauncher.Toggle(customApp, _processes);
            Log.Write(
                toggle.Response.Ok ? AgentLogLevel.Info : AgentLogLevel.Warning,
                toggle.Response.Ok ? "custom-app-toggled" : "custom-app-toggle-refused",
                $"outcome={toggle.Outcome}");
            return Results.Json(
                toggle.Response, statusCode: toggle.Response.Ok ? 200 : 409);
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
            if (sent && command.Id == CommandRules.RecordingCommandId)
            {
                // Evidence, never inference: the capture signals
                // read and logged over the next seconds, whatever
                // they show (see GameBarRecording).
                _recording.ObserveAfterCommand();
            }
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

        // Custom tile icons, per device. The id is the whole name an
        // icon has: 32 lowercase hex, PNG bytes only, bounded in Core,
        // storage derived from the token's device and the id. A phone
        // uploads the logos it picked and downloads the ones the PC
        // picked; neither side ever names a path.
        app.MapPut("/api/v1/tile-icons/{id}", async (string id, HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var (bytes, tooLarge) = await ReadCappedBody(request, TileIconStore.MaxBytes);
            if (tooLarge || bytes is null)
            {
                return Error(400, "That tile icon is larger than this agent accepts.");
            }

            try
            {
                return TileIcons.Put(deviceId, id, bytes) switch
                {
                    TileIconWriteStatus.Stored => Results.Json(new OkResponse(true)),
                    TileIconWriteStatus.Full => Error(409,
                        "This phone already has as many tile icons on this PC as it may."),
                    _ => Error(400, "A tile icon must be a bounded PNG under an icon id."),
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write(AgentLogLevel.Warning, "tile-icon-save-failed");
                return Error(500, "That tile icon could not be saved on this PC.");
            }
        });

        app.MapGet("/api/v1/tile-icons/{id}", (string id, HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            var png = TileIcons.Get(deviceId, id);
            if (png is null)
            {
                return Error(404, "That tile icon is not on this PC.");
            }

            request.HttpContext.Response.Headers.CacheControl = "private, no-cache";
            return Results.Bytes(png, "image/png");
        });

        // The editor preview the phone renders itself. The PC editor
        // leaves its draft in Core, in memory only; the phone polls
        // for it beside its ordinary polling, renders its own tiles
        // offscreen in the sample values, and uploads one PNG a tile
        // with the bounds it measured. Identity is the token's device
        // and never anything in a body, the draft is never applied to
        // the live panel by being rendered, and nothing here is a
        // screen, a stream or a file: a tile is named by its place in
        // the request, because tile ids are arbitrary text, and Core
        // bounds and checks every byte. Routine renders are not
        // logged, as routine polls are not. An older phone never asks
        // and the editor keeps its labelled approximation; an older
        // agent 404s the request route itself, which is how a newer
        // phone knows to stop asking.
        app.MapGet("/api/v1/editor-render/request", (HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            return EditorRenders.PendingRequest(deviceId) is { } pending
                ? Results.Json(pending.ToJson())
                : Results.NoContent();
        });

        app.MapPut("/api/v1/editor-render/{id}/tiles/{index}",
            async (string id, string index, HttpRequest request) =>
            {
                if (AuthenticatedDevice(request) is not { } deviceId)
                {
                    return Error(401, "This phone is not paired with the PC.");
                }

                if (!int.TryParse(index, out var place))
                {
                    return Error(400, "A rendered tile is named by its place in the page.");
                }

                var (bytes, tooLarge) =
                    await ReadCappedBody(request, EditorRenderService.MaxTileBytes);
                if (tooLarge || bytes is null)
                {
                    return Error(400, "That rendered tile is larger than this agent accepts.");
                }

                return EditorRenders.PutTile(deviceId, id, place, bytes) switch
                {
                    EditorRenderWriteStatus.Accepted => Results.Json(new OkResponse(true)),
                    EditorRenderWriteStatus.UnknownRequest =>
                        Error(404, "That editor preview is not the one being edited any more."),
                    _ => Error(400, "A rendered tile must be a bounded PNG in the page."),
                };
            });

        // The page whole, with its measured element bounds. The body
        // is capped and read as raw JSON for Core's strict checks, so
        // a fraction or an extra field is a 400 rather than a
        // coercion; a page whose pictures have not all arrived is a
        // 409, and a request the editor has left behind a 404.
        app.MapPost("/api/v1/editor-render/{id}/complete",
            async (string id, HttpRequest request) =>
            {
                if (AuthenticatedDevice(request) is not { } deviceId)
                {
                    return Error(401, "This phone is not paired with the PC.");
                }

                var (bytes, tooLarge) =
                    await ReadCappedBody(request, EditorRenderService.MaxCompleteBytes);
                if (tooLarge || bytes is null)
                {
                    return Error(413, "That editor preview is larger than this agent accepts.");
                }

                JsonDocument? document;
                try
                {
                    document = JsonDocument.Parse(bytes);
                }
                catch (JsonException)
                {
                    document = null;
                }

                using var body = document;
                if (body is null)
                {
                    return Error(400, "That editor preview could not be read.");
                }

                return EditorRenders.Complete(deviceId, id, body.RootElement) switch
                {
                    EditorRenderWriteStatus.Accepted => Results.Json(new OkResponse(true)),
                    EditorRenderWriteStatus.UnknownRequest =>
                        Error(404, "That editor preview is not the one being edited any more."),
                    EditorRenderWriteStatus.Incomplete =>
                        Error(409, "That editor preview's tiles have not all arrived."),
                    _ => Error(400, "That editor preview is not the page that was asked for."),
                };
            });

        app.MapPost("/api/v1/unpair", (HttpRequest request) =>
        {
            if (AuthenticatedDevice(request) is not { } deviceId)
            {
                return Error(401, "This phone is not paired with the PC.");
            }

            Tokens.Revoke(BearerToken(request));
            EditorRenders.RemoveDevice(deviceId);
            try
            {
                // The panel goes with the pairing; a config file that will
                // not be written leaves an entry no token can ever name.
                PanelConfigs.Remove(deviceId);
                TileIcons.RemoveDevice(deviceId);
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
