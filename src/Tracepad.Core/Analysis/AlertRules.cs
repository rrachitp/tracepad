namespace Tracepad.Core.Analysis;

/// <summary>A user rule: notify when an event of this kind lasts at least <see cref="MinDurationSeconds"/>.</summary>
public sealed record AlertRule
{
    public const int MaxRules = 20;
    public const int MaxProcessFilterLength = 64;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public bool Enabled { get; init; } = true;
    public EventKind Kind { get; init; } = EventKind.HighCpu;
    public int MinDurationSeconds { get; init; } = 30;
    public string ProcessFilter { get; init; } = "";
    public int CooldownMinutes { get; init; } = 15;

    public AlertRule Sanitized() => this with
    {
        Id = string.IsNullOrWhiteSpace(Id) || Id.Length > 64 ? Guid.NewGuid().ToString("N") : Id,
        Kind = Enum.IsDefined(Kind) ? Kind : EventKind.HighCpu,
        MinDurationSeconds = Math.Clamp(MinDurationSeconds, 0, 24 * 3600),
        ProcessFilter = Clean(ProcessFilter),
        CooldownMinutes = Math.Clamp(CooldownMinutes, 1, 24 * 60),
    };

    public string Describe()
    {
        var what = Kind switch
        {
            EventKind.HighCpu => "CPU stays high",
            EventKind.HighGpu => "GPU stays busy",
            EventKind.MemoryPressure => "memory is nearly full",
            EventKind.DiskBusy => "the disk stays busy",
            EventKind.ProcessHog => "one process uses a lot of CPU",
            EventKind.MemoryGrowth => "a process's memory keeps growing",
            EventKind.ProcessStarted => "a process starts",
            EventKind.ProcessExited => "a process exits",
            _ => Kind.ToString(),
        };
        var who = ProcessFilter.Length > 0 ? $" ({ProcessFilter})" : "";
        var time = MinDurationSeconds > 0 && Kind is not (EventKind.ProcessStarted or EventKind.ProcessExited or EventKind.MemoryGrowth)
            ? $" for {Format.Duration(TimeSpan.FromSeconds(MinDurationSeconds))}"
            : "";
        return $"When {what}{who}{time}";
    }

    private static string Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var chars = value.Where(c => !char.IsControl(c)).Take(MaxProcessFilterLength).ToArray();
        return new string(chars).Trim();
    }
}

public sealed record Alert(AlertRule Rule, TimelineEvent Event, string Title, string Message);

/// <summary>
/// Turns timeline events into notifications. Each rule fires at most once per event and at most once per cooldown;
/// times come from the sample timestamps, so the logic is deterministic and testable.
/// </summary>
public sealed class AlertEngine
{
    private readonly HashSet<(string Rule, long Event)> _fired = [];
    private readonly Dictionary<string, DateTimeOffset> _lastFired = [];
    private IReadOnlyList<AlertRule> _rules = [];

    public IReadOnlyList<AlertRule> Rules
    {
        get => _rules;
        set
        {
            _rules = (value ?? []).Select(r => r.Sanitized()).DistinctBy(r => r.Id).Take(AlertRule.MaxRules).ToList();
            var ids = _rules.Select(r => r.Id).ToHashSet();
            _fired.RemoveWhere(f => !ids.Contains(f.Rule));
            foreach (var stale in _lastFired.Keys.Where(k => !ids.Contains(k)).ToList())
            {
                _lastFired.Remove(stale);
            }
        }
    }

    public IReadOnlyList<Alert> Evaluate(IEnumerable<TimelineEvent> events, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(events);
        var alerts = new List<Alert>();
        var recent = events.Where(e => e.End is null || now - e.End.Value <= TimeSpan.FromMinutes(1)).ToList();
        foreach (var rule in _rules.Where(r => r.Enabled))
        {
            foreach (var e in recent)
            {
                if (e.Kind != rule.Kind || _fired.Contains((rule.Id, e.Id)) || !Matches(rule, e))
                {
                    continue;
                }

                var tooShort = HasDuration(e.Kind) && e.Duration(now) < TimeSpan.FromSeconds(rule.MinDurationSeconds);
                if (tooShort && e.IsOngoing)
                {
                    continue;
                }

                _fired.Add((rule.Id, e.Id));
                if (tooShort)
                {
                    continue;
                }

                if (_lastFired.TryGetValue(rule.Id, out var last) && now - last < TimeSpan.FromMinutes(rule.CooldownMinutes))
                {
                    continue;
                }

                _lastFired[rule.Id] = now;
                alerts.Add(new Alert(rule, e, e.Title, Message(e, now)));
            }
        }

        var live = recent.Select(e => e.Id).ToHashSet();
        _fired.RemoveWhere(f => !live.Contains(f.Event));
        return alerts;
    }

    private static bool HasDuration(EventKind kind) => kind is not (EventKind.ProcessStarted or EventKind.ProcessExited or EventKind.MemoryGrowth);

    private static bool Matches(AlertRule rule, TimelineEvent e)
    {
        if (rule.ProcessFilter.Length == 0)
        {
            return true;
        }

        return e.Culprits.Any(c => c.Name.Contains(rule.ProcessFilter, StringComparison.OrdinalIgnoreCase))
               || e.Title.Contains(rule.ProcessFilter, StringComparison.OrdinalIgnoreCase);
    }

    private static string Message(TimelineEvent e, DateTimeOffset now)
    {
        var top = e.Culprits.Count > 0 ? $" Top: {string.Join(", ", e.Culprits.Take(3).Select(c => c.Name))}." : "";
        var lasted = HasDuration(e.Kind) ? $" Lasting {Format.Duration(e.Duration(now))} so far." : "";
        if (!e.IsOngoing && HasDuration(e.Kind))
        {
            lasted = $" Lasted {Format.Duration(e.Duration(now))}.";
        }

        return (e.Detail + lasted + top).Trim();
    }
}
