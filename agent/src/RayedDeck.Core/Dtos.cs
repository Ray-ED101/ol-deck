namespace RayedDeck.Core;

// Wire types for protocol v1. Serialized as camelCase JSON by the agent;
// the property names here are the contract, so rename with care.

public sealed record HealthResponse(string Name, string Version, string HostName, bool PairingAvailable);

public sealed record PairRequest(string? Code, string? DeviceName);

public sealed record PairResponse(string Token, string HostName);

public sealed record ErrorResponse(string Error);

public sealed record OkResponse(bool Ok);

public sealed record ActionResponse(bool Ok, string Message);

public sealed record VolumeRequest(int? Level);

public sealed record VolumeResponse(bool Ok, int Level);

public sealed record MemoryState(long TotalBytes, long UsedBytes);

public sealed record NetworkState(
    double DownBytesPerSecond,
    double UpBytesPerSecond,
    IReadOnlyList<double> HistoryDownBytesPerSecond);

public sealed record DiskState(string Name, string Label, long TotalBytes, long FreeBytes);

public sealed record ProcessState(string Name, double CpuPercent, long MemoryBytes);

public sealed record VolumeState(bool Available, int Level, bool Muted);

/// <summary>Title/Artist are null when nothing is playing (never faked).</summary>
public sealed record MediaState(bool Available, string? Title, string? Artist, bool IsPlaying);

public sealed record ActionState(string Id, bool Available);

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
    IReadOnlyList<ActionState> Actions);
