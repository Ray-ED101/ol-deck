using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using RayedDeck.Core;

namespace RayedDeck.Agent;

internal sealed record SampleSnapshot(
    double CpuPercent,
    IReadOnlyList<double> CpuHistory,
    double DownBytesPerSecond,
    double UpBytesPerSecond,
    IReadOnlyList<double> HistoryDownBytesPerSecond,
    IReadOnlyList<ProcessState> Processes);

/// <summary>
/// Samples CPU and network every second (processes every two) in the
/// background, so the history graphs are already filled when the phone
/// connects instead of only moving while it polls.
/// </summary>
internal sealed class SystemSampler
{
    private readonly HistoryBuffer _cpuHistory = new(60);
    private readonly HistoryBuffer _downHistory = new(60);
    private readonly object _gate = new();

    private double _cpuPercent;
    private double _downPerSecond;
    private double _upPerSecond;
    private IReadOnlyList<ProcessState> _processes = [];

    private (ulong Idle, ulong Kernel, ulong User)? _lastTimes;
    private (long Down, long Up, DateTimeOffset At)? _lastNetwork;
    private Dictionary<int, (string Name, TimeSpan Cpu)> _lastProcessCpu = [];
    private DateTimeOffset _lastProcessSample;

    public SampleSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new SampleSnapshot(
                _cpuPercent, _cpuHistory.Snapshot(),
                _downPerSecond, _upPerSecond, _downHistory.Snapshot(),
                _processes);
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Baseline first: deltas need a previous reading, and the process
        // list can start out ranked by memory until the first CPU delta.
        SampleSystem();
        SampleProcesses();
        var tick = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                SampleSystem();
                if (++tick % 2 == 0)
                {
                    SampleProcesses();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Agent is shutting down.
        }
    }

    private void SampleSystem()
    {
        var now = DateTimeOffset.UtcNow;
        double? cpu = null;
        if (Native.TryGetSystemTimes(out var idle, out var kernel, out var user))
        {
            if (_lastTimes is { } last && idle >= last.Idle && kernel >= last.Kernel && user >= last.User)
            {
                cpu = CpuMath.SystemPercent(idle - last.Idle, kernel - last.Kernel, user - last.User);
            }

            _lastTimes = (idle, kernel, user);
        }

        var (down, up) = NetworkTotals();
        double? downRate = null;
        var upRate = 0.0;
        if (_lastNetwork is { } previous)
        {
            var elapsed = now - previous.At;
            downRate = CpuMath.BytesPerSecond(previous.Down, down, elapsed);
            upRate = CpuMath.BytesPerSecond(previous.Up, up, elapsed);
        }

        _lastNetwork = (down, up, now);

        lock (_gate)
        {
            if (cpu is { } cpuValue)
            {
                _cpuPercent = Math.Round(cpuValue, 1);
                _cpuHistory.Add(_cpuPercent);
            }

            if (downRate is { } downValue)
            {
                _downPerSecond = downValue;
                _upPerSecond = upRate;
                _downHistory.Add(downValue);
            }
        }
    }

    /// <summary>
    /// Bytes received/sent summed over every adapter that is up and not
    /// loopback. Honest total, but a VPN tunnel can make traffic count twice.
    /// </summary>
    private static (long Down, long Up) NetworkTotals()
    {
        long down = 0, up = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            try
            {
                var stats = nic.GetIPv4Statistics();
                down += stats.BytesReceived;
                up += stats.BytesSent;
            }
            catch (NetworkInformationException)
            {
                // Adapter vanished mid-sample; skip it this tick.
            }
        }

        return (down, up);
    }

    private void SampleProcesses()
    {
        var now = DateTimeOffset.UtcNow;
        var elapsed = now - _lastProcessSample;
        var current = new Dictionary<int, (string Name, TimeSpan Cpu)>();
        var rows = new List<ProcessState>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id <= 0)
                    {
                        continue;
                    }

                    var name = process.ProcessName;
                    var cpuTime = process.TotalProcessorTime;
                    current[process.Id] = (name, cpuTime);

                    var percent = 0.0;
                    if (_lastProcessCpu.TryGetValue(process.Id, out var last) &&
                        last.Name == name && cpuTime >= last.Cpu)
                    {
                        percent = CpuMath.ProcessPercent(
                            cpuTime - last.Cpu, elapsed, Environment.ProcessorCount);
                    }

                    rows.Add(new ProcessState(name, Math.Round(percent, 1), process.WorkingSet64));
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException
                                               or NotSupportedException)
                {
                    // Protected/elevated process, or it exited while we looked.
                }
            }
        }

        _lastProcessCpu = current;
        _lastProcessSample = now;
        var top = rows
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.MemoryBytes)
            .Take(6)
            .ToList();
        lock (_gate)
        {
            _processes = top;
        }
    }
}
