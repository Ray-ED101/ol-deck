namespace RayedDeck.Core;

// Wire types for protocol v1. Serialized as camelCase JSON by the agent;
// the property names here are the contract, so rename with care. Fields
// added after v0.1 go at the end of their record and are nullable or
// defaulted by their meaning, so an older phone can ignore them and a
// newer phone can cope with an older agent that never sends them.

public sealed record HealthResponse(string Name, string Version, string HostName, bool PairingAvailable);

public sealed record PairRequest(string? Code, string? DeviceName);

public sealed record PairResponse(string Token, string HostName);

public sealed record ErrorResponse(string Error);

public sealed record OkResponse(bool Ok);

/// <summary>How an action ended. <see cref="Running"/> is the app a
/// fixed app action names, read back after the tap: true or false only
/// when that app's running state is reliably readable, and null for a
/// control that is not an app (mute, lock, a chord), for an app whose
/// state cannot be read reliably, and for every answer an older agent
/// sent without the field. Never a guessed false.</summary>
public sealed record ActionResponse(bool Ok, string Message, bool? Running = null);

public sealed record VolumeRequest(int? Level);

public sealed record VolumeResponse(bool Ok, int Level);

/// <summary>One per-app volume change, after the strict check in
/// <see cref="Validation.TryParseAppVolume"/>: the opaque id the state
/// issued for one audio session, and a level, a mute, or both. There is
/// deliberately no process id, program name or path in this shape — the
/// id names a session this agent is holding, or nothing at all.</summary>
public sealed record AppVolumeRequest(string Id, int? Level, bool? Muted);

/// <summary>A per-app volume change as Windows read it back from the
/// session itself, so the phone shows what the session now is rather
/// than what it asked for.</summary>
public sealed record AppVolumeResponse(bool Ok, string Id, int Level, bool Muted);

/// <summary>One program the person at the PC chose for the phone, as the
/// phone may see it: the opaque id the agent issued (see
/// <see cref="CustomAppRules"/>) and the label chosen at the PC. Never a
/// path and never arguments — the id is the only thing a launch or an
/// icon request may name, and the icon itself is fetched by that id
/// from its own endpoint, so this list stays ids and labels.</summary>
public sealed record CustomAppState(string Id, string Label);

/// <summary>Every custom app, in the order they were added at the PC.
/// An empty list is a PC where none were chosen, which is the ordinary
/// starting state, not an error.</summary>
public sealed record CustomAppsResponse(IReadOnlyList<CustomAppState> Apps);

/// <summary>One PC-approved program in the state, with whether its
/// program is really running now, so its tile can be lit while it runs
/// and a tap can close it gracefully. The same opaque id and label the
/// editors already see; never a path.</summary>
public sealed record PcAppState(string Id, string Label, bool Running);

/// <summary>How a PC app toggle ended, in the taskbar toggle's shape:
/// a graceful close the program refused or has not finished is Ok
/// false with Running still true, never a force-kill and never a claim
/// it closed.</summary>
public sealed record CustomAppToggleResponse(bool Ok, string Id, bool Running, string Message);

/// <summary>One command the phone may put on a tile: a built-in Windows
/// shortcut or a hotkey made at the PC. The opaque id is the only thing
/// a run request may name; <see cref="Detail"/> is the shortcut in words
/// for the tile to show, and no key code, path or argument is ever sent.</summary>
public sealed record CommandState(
    string Id, string Label, string Kind, string Detail, string Icon);

/// <summary>Every command: the built-ins, then the custom hotkeys in the
/// order they were made at the PC.</summary>
public sealed record CommandsResponse(IReadOnlyList<CommandState> Commands);

/// <summary>One display the PC has, as the phone may see it: an opaque
/// id, a cleaned name, its real brightness percent or null, whether
/// that brightness can be set, and "internal" or "external". A display
/// whose brightness Windows or the monitor will not give up is listed
/// unavailable with no number, never a gamma guess.</summary>
public sealed record DisplayState(
    string Id, string Name, int? Brightness, bool Available, string Kind);

/// <summary>A brightness change as the display read it back.</summary>
public sealed record BrightnessResponse(bool Ok, string Id, int Level);

/// <summary>One pinned taskbar app: an opaque id, its name, and whether
/// its program is running. Never a shortcut, a target or a path.</summary>
public sealed record TaskbarAppState(string Id, string Label, bool Running);

/// <summary>How a taskbar toggle ended. A graceful close the program
/// refused or has not finished is Ok false with Running still true,
/// never a force-kill and never a claim it closed.</summary>
public sealed record TaskbarToggleResponse(bool Ok, string Id, bool Running, string Message);

/// <summary>One fixed Windows control. Active is a genuine toggle's
/// real on or off, read back from Windows, and null for an action, an
/// unavailable control and a state that cannot be read reliably (see
/// <see cref="WindowsControls"/>). Detail is a short honest label the
/// tile may show — a VPN connection's name, "Priority only", "Device
/// off" — and nothing private beside it.</summary>
public sealed record WindowsControlState(
    string Id, bool Available, bool? Active, string? Detail = null);

/// <summary>How running one Windows control ended. Active is read back
/// after the change, never the value asked for; it is null for an
/// action, and a failed or unverified toggle is Ok false with the
/// actual state when it can still be read.</summary>
public sealed record WindowsControlResponse(bool Ok, string Message, bool? Active);

/// <summary>One active audio endpoint: an opaque id, its friendly name,
/// and whether it is the current default for its direction.</summary>
public sealed record AudioDeviceState(string Id, string Name, bool Current);

public sealed record AudioDevicesState(
    IReadOnlyList<AudioDeviceState> Outputs, IReadOnlyList<AudioDeviceState> Inputs);

/// <summary>A default-device change as Windows read it back; Kind is
/// "output" or "input".</summary>
public sealed record AudioDefaultResponse(bool Ok, string Id, string Kind);

public sealed record MemoryState(long TotalBytes, long UsedBytes);

/// <summary>PingMs is the last ICMP round trip to 1.1.1.1, or null when
/// there is no fresh answer (offline, ICMP blocked, or not measured yet).
/// It is never a carried-over old number.</summary>
public sealed record NetworkState(
    double DownBytesPerSecond,
    double UpBytesPerSecond,
    IReadOnlyList<double> HistoryDownBytesPerSecond,
    int? PingMs);

public sealed record DiskState(string Name, string Label, long TotalBytes, long FreeBytes);

/// <summary>One grouped app. <see cref="GpuPercent"/> is its share of
/// the busiest engine type it used on the GPU the state is showing, or
/// null when per-process GPU readings are unavailable — never a zero
/// standing in for "not measured". An app with no engine instance on
/// that GPU in a valid reading is a real zero.</summary>
public sealed record ProcessState(
    string Name, double CpuPercent, long MemoryBytes, double? GpuPercent = null);

/// <summary>DeviceName is the default output device's friendly name,
/// cleaned for display, or null when Windows would not name it.</summary>
public sealed record VolumeState(bool Available, int Level, bool Muted, string? DeviceName);

/// <summary>The selected media session (see
/// <see cref="MediaSessionsState"/>), in the shape this field has always
/// had. Title/Artist are null when nothing is playing (never faked).
/// ArtworkId is the lowercase hex SHA-256 of the current thumbnail's exact
/// bytes (fetched from /api/v1/media/artwork/{id}), or null when there is
/// no usable artwork. PositionMs/DurationMs are the track timeline in
/// milliseconds (duration always positive when sent), or null when the
/// playing app reports no valid timeline; CanSeek is true only when there
/// is such a timeline and the app says its position can be changed.</summary>
public sealed record MediaState(
    bool Available, string? Title, string? Artist, bool IsPlaying, string? ArtworkId,
    long? PositionMs, long? DurationMs, bool CanSeek);

/// <summary>One fixed action: whether this PC has it, and, for an app
/// action whose running state is reliably readable, whether it is
/// running now. Running is null for a control that is not an app, an
/// app that is not here, and a state Windows would not give up
/// reliably — never a guessed false.</summary>
public sealed record ActionState(string Id, bool Available, bool? Running = null);

/// <summary>The same grouped process rows ranked three ways: Cpu is the
/// top apps by CPU (exactly the state's Processes list, which stays for
/// older phones), Ram the top apps by summed memory, and Gpu the top
/// apps by GPU engine use on the GPU the state is showing, each row
/// still carrying every number. The CPU and memory come from one process
/// sample, grouped by app before any ranking, and the GPU from the
/// engine reading taken at that same tick, so the lists can never
/// disagree about an app. Gpu is null when per-process GPU readings are
/// unavailable — no usable counter sample yet, or no GPU to read — and
/// every row's GpuPercent is null with it. There is still deliberately
/// no network ranking: Windows offers no reliable per-process network
/// bytes without admin rights.</summary>
public sealed record ProcessRankings(
    IReadOnlyList<ProcessState> Cpu,
    IReadOnlyList<ProcessState> Ram,
    IReadOnlyList<ProcessState>? Gpu = null);

/// <summary>One usable media session the phone may switch to. Id is the
/// opaque, agent-issued session id (see <see cref="MediaSessionIds"/>) —
/// never an app id or a path — and the only thing a selection request may
/// name. AppName is the cleaned display name of the app playing it, never
/// empty. A session naming neither a title nor an artist is not listed at
/// all, so at least one of the two is always present.</summary>
public sealed record MediaSessionState(
    string Id, string AppName, string? Title, string? Artist, bool IsPlaying);

/// <summary>Every usable media session, in the order Windows enumerated
/// them, and which one the state's Media is: Mode is "auto" or "pinned"
/// (see <see cref="MediaSessionSelector"/>), and SelectedId is that
/// session's id, or null when there is none to show. Media and this come
/// from one reading, so they can never name different sessions.</summary>
public sealed record MediaSessionsState(
    string Mode, string? SelectedId, IReadOnlyList<MediaSessionState> Sessions);

/// <summary>
/// The one GPU the panel is showing, measured the way Task Manager
/// presents it: <see cref="UtilizationPercent"/> is the busiest engine
/// type on that adapter (every process's use of that type summed, capped
/// at 100) and <see cref="EngineName"/> says which type that was, so a
/// video decode spike is never passed off as 3D load.
/// <see cref="History"/> is that number once a second for the last
/// minute, oldest first, and it only ever holds one adapter: a switch
/// to another GPU clears it. The name and the memory totals come from
/// DXGI, the used bytes from the adapter memory counters; each is null
/// on its own when Windows would not give a figure that can be trusted
/// (no DXGI match, a pool the adapter does not have, a used figure past
/// its own total), never an estimate. Temperature is NVIDIA NVML's
/// die sensor when that driver library can be matched to this adapter
/// without ambiguity, and null otherwise; there is no fan or clock.
/// Available is false, with everything else null and no history, when
/// there is no usable GPU reading at all.
/// </summary>
public sealed record GpuState(
    bool Available,
    string? AdapterName,
    double? UtilizationPercent,
    IReadOnlyList<double> History,
    string? EngineName,
    long? DedicatedUsedBytes,
    long? DedicatedTotalBytes,
    long? SharedUsedBytes,
    long? SharedTotalBytes,
    double? TemperatureCelsius = null);

/// <summary>One audio session on the default output device, one row per
/// session exactly as Windows holds them — an app with two sessions is
/// two rows, told apart in the name, because each row's slider has to
/// move the session it says. Id is the random opaque id the agent issued
/// for this session instance and the only thing a volume request may
/// name; no process id, executable or path is ever sent. Active is
/// Windows' own session state: sound is flowing, not merely open.</summary>
public sealed record AppAudioSessionState(
    string Id, string Name, int Level, bool Muted, bool Active);

/// <summary>Every session on the default render endpoint, active ones
/// first, and that device's friendly name when Windows gives one.
/// Available is false, with no sessions, when there is no output device
/// or its sessions cannot be read; a device with nothing open is
/// available with an empty list, so the two are never confused. The
/// master volume is the state's Volume, unchanged by any of this.</summary>
public sealed record AppAudioState(
    bool Available, string? DeviceName, IReadOnlyList<AppAudioSessionState> Sessions);

/// <summary>Whether Game Bar is really recording now, for the one
/// built-in command that starts and stops it: that command's opaque
/// id, and true or false only where Windows' own capture service and
/// the clip it is writing prove it (see the agent's recording
/// reading). Null is "cannot say" — never inferred from a tap this
/// panel sent, and no highlight is claimed from it.</summary>
public sealed record ScreenRecordingState(string CommandId, bool? Active);

public sealed record StateResponse(
    string HostName,
    long UptimeSeconds,
    double CpuPercent,
    IReadOnlyList<double> CpuHistory,
    MemoryState Memory,
    NetworkState Network,
    IReadOnlyList<DiskState> Disks,
    IReadOnlyList<ProcessState> Processes,
    VolumeState Volume,
    MediaState Media,
    IReadOnlyList<ActionState> Actions,
    // Null only until the first process sample exists; an older agent
    // never sends the field at all, and an older phone ignores it.
    ProcessRankings? ProcessRankings,
    // Null only when the Windows media session API is unavailable; a PC
    // with nothing playing sends the object with no sessions, automatic
    // and no selection, so a phone can tell the two apart. An older agent
    // never sends the field, and an older phone ignores it and keeps
    // reading Media alone.
    MediaSessionsState? MediaSessions,
    // The GPU and the per-app mixer, appended after everything an older
    // phone knows. This agent always sends both objects, unavailable
    // ones included, so a newer phone can tell "this PC has no usable
    // GPU reading" from an older agent that never sends the fields at
    // all; the nulls in the shape are that older agent's absence.
    GpuState? Gpu,
    AppAudioState? AppAudio,
    // Null unless an already-installed LibreHardwareMonitor or
    // OpenHardwareMonitor is publishing a CPU sensor over WMI (see
    // CpuTemperatureSelection): no driver, no elevation, no ACPI
    // guess. The field is sent anyway, so the panel can say
    // unavailable honestly rather than guessing from silence.
    double? CpuTemperatureCelsius = null,
    // The v0.7.5 additions, appended and nullable: null is an
    // enumeration that failed whole (its own fault, never the state's)
    // or an older agent that never sent the field; a list, empty
    // included, is what this PC really has.
    IReadOnlyList<DisplayState>? Displays = null,
    IReadOnlyList<TaskbarAppState>? TaskbarApps = null,
    IReadOnlyList<WindowsControlState>? WindowsControls = null,
    AudioDevicesState? AudioDevices = null,
    // The PC-approved programs with their real running state, appended
    // in v0.7.7: null is a process enumeration that failed whole, or
    // an older agent that never sent the field; a list, empty
    // included, is what this PC really has. The custom-apps endpoint
    // keeps its ids-and-labels shape for the editors.
    IReadOnlyList<PcAppState>? PcApps = null,
    // The processor's real name as Windows names it, cleaned of its
    // trademark marks and doubled spaces and read once, or null
    // where Windows gives no name — the panel's generic words are
    // that absence's alone, never an invented model.
    string? CpuName = null,
    // Game Bar recording, appended in v0.7.8: null only from an older
    // agent that never sent it; this agent always names the command,
    // with Active null where the state cannot be proven.
    ScreenRecordingState? ScreenRecording = null,
    // Whether this agent really holds administrator rights, read
    // from its token and always sent by this version; null only
    // from an older agent that never said. The phone shows the mode
    // and offers nothing new for it: every request it may make is
    // the same authenticated opaque id or fixed action either way.
    bool? AgentAdmin = null);
