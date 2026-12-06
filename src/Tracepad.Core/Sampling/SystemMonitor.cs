using Tracepad.Core.Analysis;
using Tracepad.Core.Model;

namespace Tracepad.Core.Sampling;

public sealed class SystemMonitor : IDisposable
{
    public const int MinIntervalMs = 500;
    public const int MaxIntervalMs = 5000;
    private const int ProcessHistoryLength = 90;

    private readonly ISystemSource _source;
    private readonly RateCalculator _rates = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<ProcessKey, RingBuffer<double>> _processCpu = [];
    private readonly RingBuffer<SystemStats> _history;
    private readonly AlertEngine _alerts = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private PeriodicTimer? _timer;
    private int _intervalMs;
    private bool _disposed;

    public SystemMonitor(ISystemSource source, int intervalMs = 1000, int historySeconds = 600, DetectorOptions? detector = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _intervalMs = Math.Clamp(intervalMs, MinIntervalMs, MaxIntervalMs);
        _history = new RingBuffer<SystemStats>(HistoryCapacity(historySeconds, _intervalMs));
        Detector = new SlowdownDetector(detector);
    }

    public ISystemSource Source => _source;

    public SlowdownDetector Detector { get; }

    public Snapshot Latest { get; private set; } = Snapshot.Empty;

    public bool IsPaused { get; set; }

    public event EventHandler<Snapshot>? Updated;

    public event EventHandler<Exception>? SampleFailed;

    public event EventHandler<Alert>? AlertRaised;

    public void SetAlertRules(IReadOnlyList<AlertRule> rules)
    {
        lock (_gate)
        {
            _alerts.Rules = rules;
        }
    }

    public int IntervalMs
    {
        get => _intervalMs;
        set
        {
            var clamped = Math.Clamp(value, MinIntervalMs, MaxIntervalMs);
            lock (_gate)
            {
                _intervalMs = clamped;
                if (_timer is not null)
                {
                    _timer.Period = TimeSpan.FromMilliseconds(clamped);
                }
            }
        }
    }

    public void SetHistorySeconds(int seconds)
    {
        lock (_gate)
        {
            _history.Resize(HistoryCapacity(seconds, _intervalMs));
        }
    }

    private static int HistoryCapacity(int seconds, int intervalMs) =>
        Math.Clamp((int)Math.Ceiling(Math.Clamp(seconds, 60, 3600) * 1000.0 / intervalMs), 30, 7200);

    public SystemStats[] History()
    {
        lock (_gate)
        {
            return _history.ToArray();
        }
    }

    public double[] ProcessCpuHistory(ProcessKey key)
    {
        lock (_gate)
        {
            return _processCpu.TryGetValue(key, out var buffer) ? buffer.ToArray() : [];
        }
    }

    public Snapshot SampleOnce()
    {
        var raw = _source.Capture();
        Snapshot snapshot;
        IReadOnlyList<Alert> alerts = [];
        lock (_gate)
        {
            var baseline = !_rates.HasBaseline;
            snapshot = _rates.Next(raw);
            if (!baseline)
            {
                _history.Add(snapshot.System);
                foreach (var p in snapshot.Processes)
                {
                    if (!_processCpu.TryGetValue(p.Key, out var buffer))
                    {
                        buffer = _processCpu[p.Key] = new RingBuffer<double>(ProcessHistoryLength);
                    }

                    buffer.Add(p.CpuPercent);
                }

                foreach (var gone in snapshot.Exited)
                {
                    _processCpu.Remove(gone.Key);
                }
            }

            Detector.Observe(snapshot, baseline);
            if (!baseline)
            {
                alerts = _alerts.Evaluate(Detector.Events, snapshot.System.Timestamp);
            }

            Latest = snapshot;
        }

        Updated?.Invoke(this, snapshot);
        foreach (var alert in alerts)
        {
            AlertRaised?.Invoke(this, alert);
        }
        return snapshot;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_gate)
        {
            if (_loop is not null)
            {
                return;
            }

            _cts = new CancellationTokenSource();
            _timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_intervalMs));
            var token = _cts.Token;
            var timer = _timer;
            _loop = Task.Run(() => RunAsync(timer, token), token);
        }
    }

    private async Task RunAsync(PeriodicTimer timer, CancellationToken token)
    {
        TrySample();
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (!IsPaused)
                {
                    TrySample();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void TrySample()
    {
        try
        {
            SampleOnce();
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            SampleFailed?.Invoke(this, ex);
        }
    }

    public void Stop()
    {
        Task? loop;
        lock (_gate)
        {
            loop = _loop;
            _cts?.Cancel();
            _timer?.Dispose();
            _loop = null;
            _timer = null;
        }

        try
        {
            loop?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }

        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
        _source.Dispose();
    }
}
