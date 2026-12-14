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

public sealed record ActionResponse(bool Ok, string Message);

public sealed record VolumeRequest(int? Level);

public sealed record VolumeResponse(bool Ok, int Level);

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

/// <summary>One command the phone may put on a tile: a built-in Windows
/// shortcut or a hotkey made at the PC. The opaque id is the only thing
/// a run request may name; <see cref="Detail"/> is the shortcut in words
/// for the tile to show, and no key code, path or argument is ever sent.</summary>
public sealed record CommandState(
    string Id, string Label, string Kind, string Detail, string Icon);

/// <summary>Every command: the built-ins, then the custom hotkeys in the
/// order they were made at the PC.</summary>
public sealed record CommandsResponse(IReadOnlyList<CommandState> Commands);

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

public sealed record ProcessState(string Name, double CpuPercent, long MemoryBytes);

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

public sealed record ActionState(string Id, bool Available);

/// <summary>The same grouped process rows ranked two ways: Cpu is the
/// top apps by CPU (exactly the state's Processes list, which stays for
/// older phones) and Ram the top apps by summed memory, each row still
/// carrying both numbers. Both lists come from one sample, grouped by
/// app before either ranking, so they can never disagree about an app.
/// There is deliberately no network or GPU ranking yet: Windows offers
/// no reliable per-process network bytes without admin rights, and no
/// GPU monitor exists here. If either ever becomes real it appends as a
/// nullable field after Ram, so a phone that knows only these two keeps
/// working.</summary>
public sealed record ProcessRankings(
    IReadOnlyList<ProcessState> Cpu, IReadOnlyList<ProcessState> Ram);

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
    MediaSessionsState? MediaSessions);
