using Tracepad.Core.Analysis;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;

namespace Tracepad.Core.Storage;

/// <summary>
/// Writes a minute summary and every finished warning to a <see cref="HistoryStore"/>. It runs on the sampling
/// thread, so it sees the detector's events without extra locking.
/// </summary>
public sealed class HistoryRecorder : IDisposable
{
    private readonly SystemMonitor _monitor;
    private readonly HistoryStore _store;
    private readonly Lock _gate = new();
    private readonly HashSet<long> _saved = [];
    private readonly Dictionary<string, double> _processCpu = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset? _bucket;
    private int _samples;
    private double _cpuSum, _cpuMax, _memSum, _memMax, _gpuSum, _gpuMax, _diskSum, _netSum;
    private int _gpuSamples;
    private DateOnly _lastPrune;
    private DateTimeOffset _lastSeen;
    private int _keepDays;
    private bool _disposed;

    public HistoryRecorder(SystemMonitor monitor, HistoryStore store, int keepDays)
    {
        _monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _keepDays = keepDays;
        _monitor.Updated += OnUpdated;
    }

    public HistoryStore Store => _store;

    /// <summary>Days to keep; 0 stops recording.</summary>
    public int KeepDays
    {
        get => _keepDays;
        set
        {
            lock (_gate)
            {
                _keepDays = Math.Max(0, value);
                _lastPrune = default;
            }
        }
    }

    private void OnUpdated(object? sender, Snapshot snapshot) => Observe(snapshot, _monitor.Detector.Events);

    public void Observe(Snapshot snapshot, IReadOnlyList<TimelineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(events);
        lock (_gate)
        {
            if (_disposed || _keepDays <= 0 || snapshot.System.Timestamp == DateTimeOffset.MinValue)
            {
                return;
            }

            var now = snapshot.System.Timestamp;
            _lastSeen = now;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            if (today != _lastPrune)
            {
                _lastPrune = today;
                _store.Prune(_keepDays, now);
            }

            var minute = new DateTimeOffset(now.UtcDateTime.Ticks - (now.UtcDateTime.Ticks % TimeSpan.TicksPerMinute), TimeSpan.Zero);
            if (_bucket is { } bucket && bucket != minute)
            {
                FlushMinute();
            }

            _bucket = minute;
            Add(snapshot);
            SaveFinishedEvents(events);
        }
    }

    private void Add(Snapshot snapshot)
    {
        var s = snapshot.System;
        _samples++;
        _cpuSum += s.CpuPercent;
        _cpuMax = Math.Max(_cpuMax, s.CpuPercent);
        _memSum += s.MemoryPercent;
        _memMax = Math.Max(_memMax, s.MemoryPercent);
        _diskSum += s.DiskPerSec;
        _netSum += s.NetPerSec;
        if (s.GpuPercent is { } gpu)
        {
            _gpuSamples++;
            _gpuSum += gpu;
            _gpuMax = Math.Max(_gpuMax, gpu);
        }

        foreach (var p in snapshot.Processes)
        {
            if (p.CpuPercent > 0 && (_processCpu.Count < 2000 || _processCpu.ContainsKey(p.Name)))
            {
                _processCpu[p.Name] = _processCpu.GetValueOrDefault(p.Name) + p.CpuPercent;
            }
        }
    }

    private void FlushMinute()
    {
        if (_bucket is not { } at || _samples == 0)
        {
            return;
        }

        var n = _samples;
        var top = _processCpu.OrderByDescending(kv => kv.Value).Take(3)
            .Select(kv => new TopProcess(Truncate(kv.Key, 120), Math.Round(kv.Value / n, 2))).ToList();
        _store.Append(new MinuteRecord(at, Round(_cpuSum / n), Round(_cpuMax), Round(_memSum / n), Round(_memMax),
            _gpuSamples > 0 ? Round(_gpuSum / _gpuSamples) : null, _gpuSamples > 0 ? Round(_gpuMax) : null,
            Math.Round(_diskSum / n), Math.Round(_netSum / n), top));
        _samples = _gpuSamples = 0;
        _cpuSum = _cpuMax = _memSum = _memMax = _gpuSum = _gpuMax = _diskSum = _netSum = 0;
        _processCpu.Clear();
    }

    private void SaveFinishedEvents(IReadOnlyList<TimelineEvent> events)
    {
        foreach (var e in events)
        {
            if (e.Severity >= EventSeverity.Warning && e.End is { } end && _saved.Add(e.Id))
            {
                _store.Append(ToStored(e, end));
            }
        }

        if (_saved.Count > 4096)
        {
            var live = events.Select(e => e.Id).ToHashSet();
            _saved.RemoveWhere(id => !live.Contains(id));
        }
    }

    private static StoredEvent ToStored(TimelineEvent e, DateTimeOffset end) =>
        new(e.Kind, e.Severity, e.Start, end, Truncate(e.Title, 300), Truncate(e.Detail, 1000), Round(e.Peak),
            e.Culprits.Take(3).Select(c => c with { Name = Truncate(c.Name, 120) }).ToList());

    private static double Round(double v) => double.IsFinite(v) ? Math.Round(v, 1) : 0;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];

    /// <summary>Saves the current partial minute and any slowdowns still in progress (ending now).</summary>
    public void Flush()
    {
        lock (_gate)
        {
            if (_keepDays <= 0)
            {
                return;
            }

            FlushMinute();
            _bucket = null;
            foreach (var e in _monitor.Detector.Events.ToList())
            {
                if (e.Severity >= EventSeverity.Warning && e.End is null && _lastSeen > e.Start && _saved.Add(e.Id))
                {
                    _store.Append(ToStored(e, _lastSeen));
                }
            }
        }
    }

    public void Dispose()
    {
        _monitor.Updated -= OnUpdated;
        Flush();
        lock (_gate)
        {
            _disposed = true;
        }
    }
}
