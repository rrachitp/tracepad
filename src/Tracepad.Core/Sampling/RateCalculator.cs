using Tracepad.Core.Model;

namespace Tracepad.Core.Sampling;

public sealed class RateCalculator
{
    private RawSnapshot? _previous;
    private Dictionary<ProcessKey, RawProcess> _previousByKey = [];
    private Dictionary<ProcessKey, ProcessStats> _previousStats = [];

    public bool HasBaseline => _previous is not null;

    public void Reset()
    {
        _previous = null;
        _previousByKey = [];
        _previousStats = [];
    }

    public Snapshot Next(RawSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var prev = _previous;
        var seconds = prev is null ? 0 : (current.Monotonic - prev.Monotonic).TotalSeconds;
        var hasInterval = seconds > 0.05;
        var cores = Math.Max(1, current.System.LogicalProcessors);

        var byKey = new Dictionary<ProcessKey, RawProcess>(current.Processes.Count);
        var stats = new List<ProcessStats>(current.Processes.Count);
        var started = new List<ProcessStats>();
        var threads = 0;
        foreach (var p in current.Processes)
        {
            if (!byKey.TryAdd(p.Key, p))
            {
                continue;
            }

            threads += Math.Max(0, p.Threads);
            _previousByKey.TryGetValue(p.Key, out var old);
            var cpu = 0.0;
            double? disk = p.IoReadBytes is null ? null : 0;
            double? net = p.NetBytes is null ? null : 0;
            if (old is not null && hasInterval)
            {
                cpu = Clamp((p.CpuTime - old.CpuTime).TotalSeconds / (seconds * cores) * 100.0, 0, 100);
                if (p.IoReadBytes is { } r && p.IoWriteBytes is { } w && old.IoReadBytes is { } or && old.IoWriteBytes is { } ow)
                {
                    disk = Math.Max(0, (r + w - or - ow) / seconds);
                }

                if (p.NetBytes is { } n && old.NetBytes is { } on)
                {
                    net = Math.Max(0, (n - on) / seconds);
                }
            }

            var start = p.StartTicks > 0 ? new DateTimeOffset(p.StartTicks, TimeSpan.Zero) : (DateTimeOffset?)null;
            var stat = new ProcessStats(p.Key, p.ParentPid, p.Name, p.Path, cpu, p.WorkingSet, p.PrivateBytes, disk, net,
                p.Threads, start, p.GpuPercent is { } g ? Clamp(g, 0, 100) : null, p.GpuMemory);
            stats.Add(stat);
            if (prev is not null && old is null)
            {
                started.Add(stat);
            }
        }

        var exited = prev is null
            ? []
            : _previousStats.Where(kv => !byKey.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();

        var system = SystemRates(prev?.System, current.System, hasInterval ? seconds : 0, stats.Count, threads);
        _previous = current;
        _previousByKey = byKey;
        _previousStats = stats.ToDictionary(s => s.Key);
        return new Snapshot(system, stats, started, exited);
    }

    private static SystemStats SystemRates(RawSystem? prev, RawSystem cur, double seconds, int processCount, int threads)
    {
        double cpu = 0, read = 0, write = 0, send = 0, recv = 0;
        if (prev is not null && seconds > 0)
        {
            var total = cur.CpuTotalTicks - prev.CpuTotalTicks;
            var busy = cur.CpuBusyTicks - prev.CpuBusyTicks;
            cpu = total > 0 ? Clamp(100.0 * busy / total, 0, 100) : 0;
            read = PerSecond(cur.DiskReadBytes, prev.DiskReadBytes, seconds);
            write = PerSecond(cur.DiskWriteBytes, prev.DiskWriteBytes, seconds);
            send = PerSecond(cur.NetSentBytes, prev.NetSentBytes, seconds);
            recv = PerSecond(cur.NetReceivedBytes, prev.NetReceivedBytes, seconds);
        }

        return new SystemStats(cur.Timestamp, cpu, cur.MemoryTotal, Math.Clamp(cur.MemoryUsed, 0, Math.Max(0, cur.MemoryTotal)),
            read, write, cur.DiskActivePercent is { } a ? Clamp(a, 0, 100) : null, send, recv, processCount, threads,
            cur.GpuPercent is { } g ? Clamp(g, 0, 100) : null);
    }

    private static double PerSecond(long now, long before, double seconds) => now < before ? 0 : (now - before) / seconds;

    private static double Clamp(double v, double min, double max) => double.IsFinite(v) ? Math.Clamp(v, min, max) : min;
}
