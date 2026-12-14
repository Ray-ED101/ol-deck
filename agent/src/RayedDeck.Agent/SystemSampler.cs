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
    IReadOnlyList<ProcessState> Processes,
    // Null until the first process sample; its Cpu list is Processes.
    ProcessRankings? ProcessRankings);

/// <summary>
/// Samples CPU and network every second (processes every two) in the
/// background, so the history graphs are already filled when the phone
/// connects instead of only moving while it polls. Headline CPU is
/// % Processor Utility, the metric Task Manager shows (see
/// <see cref="ProcessorUtility"/>); the sampling interval differs from Task
/// Manager's, so the two track closely rather than matching every second.
/// If the counter is unavailable the sampler falls back to GetSystemTimes
/// for good, and the history is cleared at the switch so one graph never
/// mixes two metrics.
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
    private ProcessRankings? _processRankings;

    private ProcessorUtility? _utility = ProcessorUtility.TryCreate();
    private int _utilityFailures;
    private bool _baselined;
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
                _processes, _processRankings);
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
        finally
        {
            _utility?.Dispose();
            _utility = null;
        }
    }

    private void SampleSystem()
    {
        var now = DateTimeOffset.UtcNow;

        // GetSystemTimes is tracked every tick even while the utility
        // counter is in charge, so a fallback never waits for a new baseline.
        double? systemTimes = null;
        if (Native.TryGetSystemTimes(out var idle, out var kernel, out var user))
        {
            if (_lastTimes is { } last && idle >= last.Idle && kernel >= last.Kernel && user >= last.User)
            {
                systemTimes = CpuMath.SystemPercent(idle - last.Idle, kernel - last.Kernel, user - last.User);
            }

            _lastTimes = (idle, kernel, user);
        }

        // The first tick is baselines only: the utility counter needs a
        // second collection a real interval after the one at creation.
        var cpu = _baselined ? ReadCpu(systemTimes) : null;
        _baselined = true;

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

    /// <summary>This tick's headline CPU, or null to keep the previous
    /// reading. A single PDH hiccup skips a tick rather than mixing metrics;
    /// five in a row mean the counter is gone, so it is closed and
    /// GetSystemTimes takes over with a fresh history.</summary>
    private double? ReadCpu(double? systemTimes)
    {
        if (_utility is null)
        {
            return systemTimes;
        }

        if (_utility.TryRead(out var utility))
        {
            _utilityFailures = 0;
            return CpuMath.UtilityPercent(utility);
        }

        if (++_utilityFailures < 5)
        {
            return null;
        }

        _utility.Dispose();
        _utility = null;
        _cpuHistory.Clear();
        return systemTimes;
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

                    // Unrounded on purpose: grouping sums these first and
                    // rounds the app total, so small helpers are not lost.
                    rows.Add(new ProcessState(name, percent, process.WorkingSet64));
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

        // CPU deltas above stay per PID, keyed on the previous sample;
        // only the resulting percents and memory are grouped, one row per
        // app, before either top 6 is taken (see ProcessGrouping). Both
        // rankings come from this one sample, and the plain process list
        // older phones read is the CPU ranking itself, never a second
        // computation that could drift from it.
        var rankings = ProcessGrouping.Rankings(rows, count: 6);
        lock (_gate)
        {
            _processes = rankings.Cpu;
            _processRankings = rankings;
        }
    }
}
