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
    ProcessRankings? ProcessRankings,
    // Always an object: unavailable until the first trustworthy GPU
    // reading, and again if the counters go away.
    GpuState Gpu);

/// <summary>
/// Samples CPU, network and GPU every second and processes every two
/// (Core's <see cref="SamplingCadence"/>), continuously, whether or
/// not a phone has polled or an editor is open — v0.7.0's behaviour,
/// restored whole at the user's word after v0.7.1 gated and cached
/// this to save agent CPU. The histories are therefore already filled
/// when the phone connects, and a first poll is a live reading, never
/// a wake-up. Headline CPU is % Processor Utility, the metric Task
/// Manager shows (see <see cref="ProcessorUtility"/>); the sampling
/// interval differs from Task Manager's, so the two track closely
/// rather than matching every second. If the counter is unavailable
/// the sampler falls back to GetSystemTimes for good, and the history
/// is cleared at the switch so one graph never mixes two metrics. The
/// GPU is the counters and DXGI of <see cref="GpuMonitor"/>, aggregated
/// and chosen between in Core; its history is cleared the same way
/// when the shown adapter changes, so one graph never mixes two GPUs
/// either. A process sample ranks with the engine reading taken at its
/// own tick, the nearest there is: the CPU delta covers two seconds
/// and the GPU rate the last one of them.
///
/// Every section is fault-isolated, which v0.7.1 proved the need for:
/// its new NVML temperature read threw an ArgumentException the
/// reader did not catch (a generic delegate handed to
/// Marshal.GetDelegateForFunctionPointer), on the sampler thread,
/// before that tick's GPU or CPU was published — and with no guard in
/// the loop the whole sampler task died with it, so the phone kept
/// the per-poll memory and disks and lost CPU, GPU, network history
/// and processes for the rest of the run. Now CPU is published before
/// the GPU is even asked, the GPU before its temperature, and a fault
/// in any one section is logged in fixed words and costs that section
/// that tick, never the sampler.
/// </summary>
internal sealed class SystemSampler(AgentLog log, DiagnosticsState diagnostics)
{
    private readonly HistoryBuffer _cpuHistory = new(60);
    private readonly HistoryBuffer _downHistory = new(60);
    private readonly HistoryBuffer _gpuHistory = new(60);
    private readonly GpuAdapterSelector _gpuSelector = new();
    private readonly object _gate = new();

    private double _cpuPercent;
    private double _downPerSecond;
    private double _upPerSecond;
    private IReadOnlyList<ProcessState> _processes = [];
    private ProcessRankings? _processRankings;
    private GpuAdapterReading? _gpu;

    private ProcessorUtility? _utility = ProcessorUtility.TryCreate();
    private int _utilityFailures;
    private bool _baselined;
    private (ulong Idle, ulong Kernel, ulong User)? _lastTimes;
    private (long Down, long Up, DateTimeOffset At)? _lastNetwork;
    private GpuMonitor? _gpuMonitor;
    private GpuDiagnostic? _gpuDiagnostic;
    private readonly Dictionary<string, string> _faults = [];
    private int _gpuFailures;
    private int _gpuRetryTicks;
    // The shown adapter's engine readings from the latest valid tick,
    // for the next process sample to rank with, and for the recording
    // reading's one question about the capture service's encode use.
    // Written on the sampler thread, read whole wherever; the engines
    // inside are every adapter's, as they were collected.
    private volatile GpuProcessReadings? _gpuProcesses;
    private Dictionary<int, (string Name, TimeSpan Cpu)> _lastProcessCpu = [];
    private DateTimeOffset _lastProcessSample;
    private readonly GpuTemperature _gpuTemperature = new();
    private double? _gpuTemp;
    private string? _gpuTempFor;

    public SampleSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new SampleSnapshot(
                _cpuPercent, _cpuHistory.Snapshot(),
                _downPerSecond, _upPerSecond, _downHistory.Snapshot(),
                _processes, _processRankings,
                _gpu is { } gpu
                    ? new GpuState(
                        true, gpu.Name, gpu.UtilizationPercent, _gpuHistory.Snapshot(),
                        gpu.EngineName, gpu.DedicatedUsedBytes, gpu.DedicatedTotalBytes,
                        gpu.SharedUsedBytes, gpu.SharedTotalBytes,
                        _gpuTempFor == gpu.Name ? _gpuTemp : null)
                    : new GpuState(false, null, null, [], null, null, null, null, null));
        }
    }

    /// <summary>These processes' GPU video encode use in the latest
    /// engine reading, summed, or null where there is no valid GPU
    /// reading to ask. The recording tile's signal, taken from the
    /// reading the sampler already collects every second: asking it
    /// costs a walk of that list, never a counter collection of its
    /// own. No encode instance at all in a valid reading is a real
    /// zero, as it is for an app's GPU row.</summary>
    public double? VideoEncodePercent(IReadOnlyCollection<int> processIds)
    {
        if (_gpuProcesses is not { } readings)
        {
            return null;
        }

        var percent = 0.0;
        foreach (var engine in readings.Engines)
        {
            if (processIds.Contains(engine.ProcessId)
                && ScreenRecordingRules.IsEncodeEngine(engine.EngineType)
                && double.IsFinite(engine.UtilizationPercent))
            {
                percent += Math.Max(0, engine.UtilizationPercent);
            }
        }

        return percent;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // The GPU query first, so its baseline collection is a real
        // interval behind the first read, as the CPU counter's is.
        Guard("gpu", () =>
        {
            _gpuMonitor = GpuMonitor.TryCreate(out var diagnostic);
            NoteGpu(diagnostic);
        });
        // Baseline first: deltas need a previous reading, and the process
        // list can start out ranked by memory until the first CPU delta.
        Guard("system", SampleSystem, timed: false);
        Guard("processes", SampleProcesses);
        // One-second boundaries from here, missed ones skipped (see
        // SamplingCadence.NextTickAfter): a PeriodicTimer would run an
        // overrun sample's next tick immediately, so a saturated PC got
        // a sampler that never slept.
        var clock = Stopwatch.StartNew();
        long tick = 1;
        try
        {
            while (true)
            {
                var due = SamplingCadence.Tick * tick - clock.Elapsed;
                if (due > TimeSpan.Zero)
                {
                    await Task.Delay(due, cancellationToken);
                }

                if (SamplingCadence.SystemOnTick(tick))
                {
                    Guard("system", SampleSystem, timed: false);
                }

                if (SamplingCadence.ProcessesOnTick(tick))
                {
                    Guard("processes", SampleProcesses);
                }

                tick = SamplingCadence.NextTickAfter(clock.Elapsed, tick);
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
            _gpuMonitor?.Dispose();
            _gpuMonitor = null;
            _gpuTemperature.Dispose();
        }
    }

    /// <summary>One section of a tick, fault-isolated: a driver call or
    /// a counter throwing costs that section that tick and a fixed-word
    /// log line (the section and the exception type only, once per
    /// distinct fault, so a fault every second is one line), never the
    /// sampler and never the sections beside it. This is the guard
    /// whose absence let v0.7.1's NVML throw take CPU, GPU, network
    /// and processes down together.</summary>
    private void Guard(string section, Action sample, bool timed = true)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            sample();
            _faults.Remove(section);
        }
        catch (Exception ex)
        {
            var kind = ex.GetType().Name;
            if (_faults.GetValueOrDefault(section) != kind)
            {
                _faults[section] = kind;
                log.Write(AgentLogLevel.Error, "sampler-fault",
                    $"section={section} kind={kind}");
            }
        }

        // Counted in the live diagnostics, fast or slow, and the log
        // hears one summary in ten minutes at most: a warning a
        // minute a section was a dozen lines a minute on the real
        // PC, and it pushed the start, the recording and the close
        // out of the copied report (see Core's DiagnosticsState).
        // The cadence is untouched — this only times the reading
        // that was already taken.
        if (timed
            && diagnostics.NoteSection(
                section, Stopwatch.GetElapsedTime(started), DateTimeOffset.UtcNow)
                is { } summary)
        {
            log.Write(AgentLogLevel.Warning, "slow-summary", summary);
        }
    }

    /// <summary>The GPU's diagnostic, logged when it changes: fixed
    /// reason, PDH status codes and counts only (see Core's
    /// <see cref="GpuDiagnostic"/>), so "GPU unavailable" in the copied
    /// diagnostics says which counter step answered what, with no
    /// instance name, process id or adapter name anywhere in it.</summary>
    private void NoteGpu(GpuDiagnostic diagnostic)
    {
        // Counts move every second on a busy PC; the reason and the
        // status codes are the change worth a line.
        if (_gpuDiagnostic is { } held
            && held.Reason == diagnostic.Reason
            && held.CollectStatus == diagnostic.CollectStatus
            && held.ArrayStatus == diagnostic.ArrayStatus)
        {
            _gpuDiagnostic = diagnostic;
            return;
        }

        var wasOk = _gpuDiagnostic?.Reason == GpuDiagnostic.Ok;
        _gpuDiagnostic = diagnostic;
        if (diagnostic.Reason != GpuDiagnostic.Ok)
        {
            log.Write(AgentLogLevel.Warning, "gpu-unavailable", diagnostic.Format());
        }
        else if (!wasOk)
        {
            log.Write(AgentLogLevel.Info, "gpu-available", diagnostic.Format());
        }
    }

    private void SampleSystem()
    {
        // Each section timed as itself: the parent used to be timed
        // too, so one slow GPU reading was also a slow "system" and
        // the summary counted it twice.
        var baselined = false;
        Guard("cpu", () => baselined = SampleCpu());
        Guard("network", SampleNetwork);
        if (baselined)
        {
            Guard("gpu", SampleGpu);
        }
    }

    private bool SampleCpu()
    {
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
        // second collection a real interval after the one at creation,
        // and the GPU engine rates need exactly the same.
        var baselined = _baselined;
        var cpu = baselined ? ReadCpu(systemTimes) : null;
        _baselined = true;

        // CPU published first, on its own: nothing the network, the GPU
        // counters or a driver library do after this can hold it back.
        if (cpu is { } cpuValue)
        {
            lock (_gate)
            {
                _cpuPercent = Math.Round(cpuValue, 1);
                _cpuHistory.Add(_cpuPercent);
            }
        }

        return baselined;
    }

    private void SampleNetwork()
    {
        var now = DateTimeOffset.UtcNow;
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
        if (downRate is { } downValue)
        {
            lock (_gate)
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
    /// One GPU reading, chosen and held. A single counter hiccup skips a
    /// tick and keeps the last reading, as the CPU counter does; five in
    /// a row mean the counters are gone — a driver restarted, a GPU
    /// removed — so the GPU reads unavailable, its history and its place
    /// in the process rows go with it, and the query is tried again every
    /// half minute rather than every second for ever. A recreated query
    /// only baselines on its first tick: its first real rate is the next
    /// one.
    /// </summary>
    private void SampleGpu()
    {
        if (_gpuMonitor is null)
        {
            if (++_gpuRetryTicks >= 30)
            {
                _gpuRetryTicks = 0;
                _gpuMonitor = GpuMonitor.TryCreate(out var diagnostic);
                NoteGpu(diagnostic);
            }

            return;
        }

        var reading = _gpuMonitor.TryRead();
        NoteGpu(_gpuMonitor.LastDiagnostic);
        if (reading is not { } sample)
        {
            if (++_gpuFailures < 5)
            {
                return;
            }

            _gpuMonitor.Dispose();
            _gpuMonitor = null;
            _gpuFailures = 0;
            _gpuRetryTicks = 0;
            _gpuProcesses = null;
            _gpuSelector.Reset();
            lock (_gate)
            {
                _gpu = null;
                _gpuHistory.Clear();
                // The process rows lose the GPU with the card, not at
                // their next sample: one state never shows a GPU ranking
                // for a GPU it says is not there.
                _processes = WithoutGpu(_processes);
                _processRankings = _processRankings is { } rankings
                    ? new ProcessRankings(
                        WithoutGpu(rankings.Cpu), WithoutGpu(rankings.Ram))
                    : null;
            }

            return;
        }

        _gpuFailures = 0;
        var (selected, changed) = _gpuSelector.Select(GpuAggregation.Adapters(
            sample.Engines, sample.DedicatedUsed, sample.SharedUsed, sample.Catalogue));
        _gpuProcesses = selected is null
            ? null
            : new GpuProcessReadings(selected.Key, sample.Engines);
        lock (_gate)
        {
            if (changed)
            {
                _gpuHistory.Clear();
            }

            _gpu = selected;
            if (selected is not null)
            {
                _gpuHistory.Add(selected.UtilizationPercent);
            }
        }
        // The temperature last and on its own guard, read every tick
        // (v0.7.1 cached it for three seconds; that cut is undone with
        // the rest): the GPU above is already published, so a driver
        // library that throws, hangs up or answers nonsense costs the
        // temperature alone. That ordering is the v0.7.1 bug in
        // reverse — there the temperature was read first and its throw
        // took the GPU and the CPU with it.
        if (selected is not null)
        {
            Guard("gpu-temperature", () =>
            {
                var temperature = _gpuTemperature.Read(selected.Name);
                lock (_gate)
                {
                    _gpuTemp = temperature;
                    _gpuTempFor = selected.Name;
                }
            });
        }
    }

    private static IReadOnlyList<ProcessState> WithoutGpu(IReadOnlyList<ProcessState> rows) =>
        rows.Select(p => p with { GpuPercent = null }).ToList();

    /// <summary>
    /// Bytes received/sent summed over every adapter that is up and not
    /// loopback. Honest total, but a VPN tunnel can make traffic count twice.
    /// </summary>
    private (long Down, long Up) NetworkTotals()
    {
        long down = 0, up = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(nic => nic.OperationalStatus == OperationalStatus.Up
                         && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback))
        {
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
        var rows = new List<ProcessSample>();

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
                    rows.Add(new ProcessSample(process.Id, name, percent, process.WorkingSet64));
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
        // app, before any top 6 is taken (see ProcessGrouping). Every
        // ranking comes from this one sample — the GPU from the engine
        // reading at this same tick, joined by PID — and the plain
        // process list older phones read is the CPU ranking itself, never
        // a second computation that could drift from it.
        var rankings = ProcessGrouping.Rankings(rows, _gpuProcesses, count: 6);
        lock (_gate)
        {
            _processes = rankings.Cpu;
            _processRankings = rankings;
        }
    }
}
