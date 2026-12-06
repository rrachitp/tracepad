using Tracepad.Core.Model;

namespace Tracepad.Core.Analysis;

public enum EventKind { HighCpu, MemoryPressure, DiskBusy, ProcessHog, MemoryGrowth, ProcessStarted, ProcessExited, HighGpu }

public enum EventSeverity { Info, Warning, Critical }

public sealed record Culprit(string Name, int Pid, double Value);

public sealed class TimelineEvent
{
    internal TimelineEvent(long id, EventKind kind, EventSeverity severity, DateTimeOffset start, string title, string detail,
        IReadOnlyList<Culprit> culprits)
    {
        Id = id;
        Kind = kind;
        Severity = severity;
        Start = start;
        Title = title;
        Detail = detail;
        Culprits = culprits;
    }

    public long Id { get; }
    public EventKind Kind { get; }
    public EventSeverity Severity { get; internal set; }
    public DateTimeOffset Start { get; }
    public DateTimeOffset? End { get; internal set; }
    public string Title { get; }
    public string Detail { get; internal set; }
    public IReadOnlyList<Culprit> Culprits { get; internal set; }
    public double Peak { get; internal set; }

    /// <summary>Rebuilds a finished event loaded from saved history.</summary>
    public static TimelineEvent Restore(long id, EventKind kind, EventSeverity severity, DateTimeOffset start, DateTimeOffset end,
        string title, string detail, double peak, IReadOnlyList<Culprit> culprits) =>
        new(id, kind, severity, start, title, detail, culprits) { End = end, Peak = peak };

    public bool IsOngoing => End is null && Kind is not (EventKind.ProcessStarted or EventKind.ProcessExited);

    public TimeSpan Duration(DateTimeOffset now) => (End ?? now) - Start;
}

public sealed record DetectorOptions
{
    public double CpuHighPercent { get; init; } = 85;
    public double CpuClearPercent { get; init; } = 70;
    public double MemoryHighPercent { get; init; } = 90;
    public double MemoryClearPercent { get; init; } = 85;
    public double DiskBusyPercent { get; init; } = 90;
    public double DiskBusyBytesPerSec { get; init; } = 200 * 1024 * 1024;
    public double ProcessHogPercent { get; init; } = 50;
    public double GpuHighPercent { get; init; } = 90;
    public double GpuClearPercent { get; init; } = 70;
    public TimeSpan SustainFor { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan ClearAfter { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan HogSustainFor { get; init; } = TimeSpan.FromSeconds(10);
    public long GrowthBytes { get; init; } = 512L * 1024 * 1024;
    public TimeSpan GrowthWindow { get; init; } = TimeSpan.FromMinutes(5);
    public bool RecordProcessLifecycle { get; init; } = true;
    public int MaxEvents { get; init; } = 2000;

    public DetectorOptions Sanitized() => this with
    {
        CpuHighPercent = Math.Clamp(CpuHighPercent, 10, 100),
        CpuClearPercent = Math.Clamp(Math.Min(CpuClearPercent, CpuHighPercent - 1), 0, 99),
        MemoryHighPercent = Math.Clamp(MemoryHighPercent, 10, 100),
        MemoryClearPercent = Math.Clamp(Math.Min(MemoryClearPercent, MemoryHighPercent - 1), 0, 99),
        DiskBusyPercent = Math.Clamp(DiskBusyPercent, 10, 100),
        ProcessHogPercent = Math.Clamp(ProcessHogPercent, 5, 100),
        GpuHighPercent = Math.Clamp(GpuHighPercent, 10, 100),
        GpuClearPercent = Math.Clamp(Math.Min(GpuClearPercent, GpuHighPercent - 1), 0, 99),
        MaxEvents = Math.Clamp(MaxEvents, 100, 100_000),
    };
}

public sealed class SlowdownDetector
{
    private readonly List<TimelineEvent> _events = [];
    private readonly Dictionary<EventKind, Condition> _conditions = [];
    private readonly Dictionary<ProcessKey, Condition> _hogs = [];
    private readonly Dictionary<ProcessKey, Queue<(DateTimeOffset At, long Bytes)>> _growth = [];
    private readonly HashSet<ProcessKey> _growthReported = [];
    private readonly Dictionary<ProcessKey, double> _cpuAccumulator = [];
    private long _nextId = 1;
    private DetectorOptions _options;

    public SlowdownDetector(DetectorOptions? options = null) => _options = (options ?? new DetectorOptions()).Sanitized();

    public DetectorOptions Options
    {
        get => _options;
        set => _options = (value ?? new DetectorOptions()).Sanitized();
    }

    public IReadOnlyList<TimelineEvent> Events => _events;

    public event EventHandler<TimelineEvent>? EventRaised;

    public void Clear()
    {
        _events.Clear();
        _conditions.Clear();
        _hogs.Clear();
        _growth.Clear();
        _growthReported.Clear();
        _cpuAccumulator.Clear();
    }

    public void Observe(Snapshot snapshot, bool isBaseline = false)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var now = snapshot.System.Timestamp;
        var sys = snapshot.System;

        foreach (var p in snapshot.Processes)
        {
            _cpuAccumulator[p.Key] = _cpuAccumulator.GetValueOrDefault(p.Key) * 0.8 + p.CpuPercent;
        }

        Track(EventKind.HighCpu, sys.CpuPercent >= _options.CpuHighPercent, sys.CpuPercent < _options.CpuClearPercent,
            sys.CpuPercent, now, snapshot, _options.SustainFor,
            () => ("High CPU usage", $"Overall CPU stayed above {_options.CpuHighPercent:0}%."), TopCpu);

        Track(EventKind.MemoryPressure, sys.MemoryPercent >= _options.MemoryHighPercent,
            sys.MemoryPercent < _options.MemoryClearPercent, sys.MemoryPercent, now, snapshot, _options.SustainFor,
            () => ("Memory is nearly full", $"Memory use stayed above {_options.MemoryHighPercent:0}%."), TopMemory);

        var diskBusy = sys.DiskActivePercent is { } active
            ? active >= _options.DiskBusyPercent
            : sys.DiskPerSec >= _options.DiskBusyBytesPerSec;
        var diskClear = sys.DiskActivePercent is { } active2
            ? active2 < _options.DiskBusyPercent - 15
            : sys.DiskPerSec < _options.DiskBusyBytesPerSec * 0.6;
        Track(EventKind.DiskBusy, diskBusy, diskClear, sys.DiskActivePercent ?? sys.DiskPerSec, now, snapshot,
            _options.SustainFor, () => ("Disk is busy", "The disk was busy for a sustained period."), TopDisk);

        if (sys.GpuPercent is { } gpu)
        {
            Track(EventKind.HighGpu, gpu >= _options.GpuHighPercent, gpu < _options.GpuClearPercent, gpu, now, snapshot,
                _options.SustainFor, () => ("GPU is busy", $"GPU use stayed above {_options.GpuHighPercent:0}%."), TopGpu);
        }

        TrackHogs(snapshot, now);
        TrackGrowth(snapshot, now);

        if (_options.RecordProcessLifecycle && !isBaseline)
        {
            foreach (var p in snapshot.Started)
            {
                Add(EventKind.ProcessStarted, EventSeverity.Info, now, $"{p.Name} started", $"PID {p.Pid}", [], now);
            }

            foreach (var p in snapshot.Exited)
            {
                Add(EventKind.ProcessExited, EventSeverity.Info, now, $"{p.Name} exited", $"PID {p.Pid}", [], now);
            }
        }

        foreach (var gone in snapshot.Exited)
        {
            _cpuAccumulator.Remove(gone.Key);
            _growth.Remove(gone.Key);
            _growthReported.Remove(gone.Key);
        }
    }

    private void Track(EventKind kind, bool high, bool clear, double value, DateTimeOffset now, Snapshot snapshot,
        TimeSpan sustain, Func<(string Title, string Detail)> describe, Func<Snapshot, IReadOnlyList<Culprit>> culprits)
    {
        var c = _conditions.TryGetValue(kind, out var existing) ? existing : _conditions[kind] = new Condition();
        if (c.Active is { } active)
        {
            active.Peak = Math.Max(active.Peak, value);
            if (high)
            {
                active.Culprits = MergeCulprits(active.Culprits, culprits(snapshot));
            }

            if (clear)
            {
                c.ClearSince ??= now;
                if (now - c.ClearSince.Value >= _options.ClearAfter)
                {
                    active.End = now;
                    c.Active = null;
                    c.HighSince = null;
                    c.ClearSince = null;
                }
            }
            else
            {
                c.ClearSince = null;
            }

            return;
        }

        if (!high)
        {
            c.HighSince = null;
            return;
        }

        c.HighSince ??= now;
        if (now - c.HighSince.Value >= sustain)
        {
            var (title, detail) = describe();
            c.Active = Add(kind, EventSeverity.Warning, c.HighSince.Value, title, detail, culprits(snapshot), now);
            c.Active.Peak = value;
        }
    }

    private void TrackHogs(Snapshot snapshot, DateTimeOffset now)
    {
        var present = new HashSet<ProcessKey>();
        foreach (var p in snapshot.Processes)
        {
            present.Add(p.Key);
            var high = p.CpuPercent >= _options.ProcessHogPercent;
            if (!_hogs.TryGetValue(p.Key, out var c))
            {
                if (!high)
                {
                    continue;
                }

                c = _hogs[p.Key] = new Condition();
            }

            if (c.Active is { } active)
            {
                active.Peak = Math.Max(active.Peak, p.CpuPercent);
                if (p.CpuPercent < _options.ProcessHogPercent * 0.7)
                {
                    c.ClearSince ??= now;
                    if (now - c.ClearSince.Value >= _options.ClearAfter)
                    {
                        active.End = now;
                        _hogs.Remove(p.Key);
                    }
                }
                else
                {
                    c.ClearSince = null;
                }

                continue;
            }

            if (!high)
            {
                _hogs.Remove(p.Key);
                continue;
            }

            c.HighSince ??= now;
            if (now - c.HighSince.Value >= _options.HogSustainFor)
            {
                c.Active = Add(EventKind.ProcessHog, EventSeverity.Warning, c.HighSince.Value,
                    $"{p.Name} is using a lot of CPU",
                    $"PID {p.Pid} used over {_options.ProcessHogPercent:0}% of total CPU.",
                    [new Culprit(p.Name, p.Pid, p.CpuPercent)], now);
                c.Active.Peak = p.CpuPercent;
            }
        }

        foreach (var key in _hogs.Keys.Where(k => !present.Contains(k)).ToList())
        {
            if (_hogs[key].Active is { } gone)
            {
                gone.End = now;
            }

            _hogs.Remove(key);
        }
    }

    private void TrackGrowth(Snapshot snapshot, DateTimeOffset now)
    {
        foreach (var p in snapshot.Processes)
        {
            if (p.PrivateBytes <= 0 || _growthReported.Contains(p.Key))
            {
                continue;
            }

            if (!_growth.TryGetValue(p.Key, out var q))
            {
                q = _growth[p.Key] = new Queue<(DateTimeOffset, long)>();
            }

            q.Enqueue((now, p.PrivateBytes));
            while (q.Count > 0 && now - q.Peek().At > _options.GrowthWindow)
            {
                q.Dequeue();
            }

            if (q.Count < 3)
            {
                continue;
            }

            var first = q.Peek();
            var grew = p.PrivateBytes - first.Bytes;
            if (grew >= _options.GrowthBytes && IsMostlyRising(q))
            {
                _growthReported.Add(p.Key);
                Add(EventKind.MemoryGrowth, EventSeverity.Warning, first.At, $"{p.Name} memory keeps growing",
                    $"PID {p.Pid} grew by {Format.Bytes(grew)} in {Format.Duration(now - first.At)}.",
                    [new Culprit(p.Name, p.Pid, p.PrivateBytes)], now);
            }
        }
    }

    private static bool IsMostlyRising(Queue<(DateTimeOffset At, long Bytes)> q)
    {
        var rises = 0;
        var steps = 0;
        long? last = null;
        foreach (var (_, bytes) in q)
        {
            if (last is { } l)
            {
                steps++;
                if (bytes >= l)
                {
                    rises++;
                }
            }

            last = bytes;
        }

        return steps > 0 && rises >= steps * 0.8;
    }

    private IReadOnlyList<Culprit> TopCpu(Snapshot s) => s.Processes
        .Where(p => p.Pid > 4)
        .OrderByDescending(p => _cpuAccumulator.GetValueOrDefault(p.Key))
        .Take(3).Where(p => p.CpuPercent > 0.5)
        .Select(p => new Culprit(p.Name, p.Pid, p.CpuPercent)).ToList();

    private static IReadOnlyList<Culprit> TopGpu(Snapshot s) => s.Processes
        .Where(p => p.GpuPercent > 0.5).OrderByDescending(p => p.GpuPercent).Take(3)
        .Select(p => new Culprit(p.Name, p.Pid, p.GpuPercent ?? 0)).ToList();

    private static IReadOnlyList<Culprit> TopMemory(Snapshot s) => s.Processes
        .OrderByDescending(p => p.PrivateBytes).Take(3)
        .Select(p => new Culprit(p.Name, p.Pid, p.PrivateBytes)).ToList();

    private static IReadOnlyList<Culprit> TopDisk(Snapshot s) => s.Processes
        .Where(p => p.DiskPerSec > 0).OrderByDescending(p => p.DiskPerSec).Take(3)
        .Select(p => new Culprit(p.Name, p.Pid, p.DiskPerSec ?? 0)).ToList();

    private static IReadOnlyList<Culprit> MergeCulprits(IReadOnlyList<Culprit> existing, IReadOnlyList<Culprit> latest) =>
        latest.Count == 0 ? existing : latest;

    private TimelineEvent Add(EventKind kind, EventSeverity severity, DateTimeOffset start, string title, string detail,
        IReadOnlyList<Culprit> culprits, DateTimeOffset now)
    {
        var e = new TimelineEvent(_nextId++, kind, severity, start, title, detail, culprits);
        if (kind is EventKind.ProcessStarted or EventKind.ProcessExited or EventKind.MemoryGrowth)
        {
            e.End = now;
        }

        _events.Add(e);
        if (_events.Count > _options.MaxEvents)
        {
            var removable = _events.FindIndex(x => !x.IsOngoing);
            _events.RemoveAt(removable >= 0 ? removable : 0);
        }

        EventRaised?.Invoke(this, e);
        return e;
    }

    private sealed class Condition
    {
        public DateTimeOffset? HighSince { get; set; }
        public DateTimeOffset? ClearSince { get; set; }
        public TimelineEvent? Active { get; set; }
    }
}
