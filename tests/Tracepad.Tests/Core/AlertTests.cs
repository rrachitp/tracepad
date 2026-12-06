using Tracepad.Core.Analysis;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Settings;
using Tracepad.Core.Sources;

namespace Tracepad.Tests.Core;

public sealed class AlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Snapshot S(int second, double cpu, params ProcessStats[] procs) =>
        new(new SystemStats(T0.AddSeconds(second), cpu, 100, 40, 0, 0, null, 0, 0, procs.Length, 0), procs, [], []);

    private static ProcessStats P(string name, double cpu) => new(new ProcessKey(name.Length, 1), 1, name, null, cpu, 1, 1, null, null, 1, T0);

    /// <summary>Runs CPU at the given level for <paramref name="seconds"/> and returns every alert raised.</summary>
    private static List<Alert> Run(AlertEngine engine, SlowdownDetector detector, int from, int seconds, double cpu, params ProcessStats[] procs)
    {
        var alerts = new List<Alert>();
        for (var t = from; t < from + seconds; t++)
        {
            detector.Observe(S(t, cpu, procs));
            alerts.AddRange(engine.Evaluate(detector.Events, T0.AddSeconds(t)));
        }

        return alerts;
    }

    [Fact]
    public void FiresOnceTheEventHasLastedLongEnough()
    {
        var detector = new SlowdownDetector();
        var engine = new AlertEngine { Rules = [new AlertRule { Kind = EventKind.HighCpu, MinDurationSeconds = 30 }] };
        var alerts = Run(engine, detector, 0, 25, 95, P("render.exe", 90));
        Assert.Empty(alerts);
        alerts = Run(engine, detector, 25, 60, 95, P("render.exe", 90));
        var alert = Assert.Single(alerts);
        Assert.Equal("High CPU usage", alert.Title);
        Assert.Contains("render.exe", alert.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortSlowdownsNeverNotify()
    {
        var detector = new SlowdownDetector();
        var engine = new AlertEngine { Rules = [new AlertRule { Kind = EventKind.HighCpu, MinDurationSeconds = 60 }] };
        var alerts = Run(engine, detector, 0, 20, 95);
        alerts.AddRange(Run(engine, detector, 20, 30, 10));
        Assert.Empty(alerts);
    }

    [Fact]
    public void CooldownSuppressesRepeatsUntilItExpires()
    {
        var detector = new SlowdownDetector();
        var engine = new AlertEngine { Rules = [new AlertRule { Kind = EventKind.HighCpu, MinDurationSeconds = 10, CooldownMinutes = 5 }] };
        var first = Run(engine, detector, 0, 20, 95);
        Run(engine, detector, 20, 10, 10);
        var second = Run(engine, detector, 30, 20, 95);
        Run(engine, detector, 50, 10, 10);
        var third = Run(engine, detector, 400, 20, 95);
        Assert.Single(first);
        Assert.Empty(second);
        Assert.Single(third);
    }

    [Fact]
    public void ProcessFilterMatchesCulprits()
    {
        var detector = new SlowdownDetector(new DetectorOptions { RecordProcessLifecycle = false });
        var chrome = new AlertEngine { Rules = [new AlertRule { Kind = EventKind.ProcessHog, MinDurationSeconds = 0, ProcessFilter = "CHROME" }] };
        var other = new AlertEngine { Rules = [new AlertRule { Kind = EventKind.ProcessHog, MinDurationSeconds = 0, ProcessFilter = "teams" }] };
        var alerts = new List<Alert>();
        var none = new List<Alert>();
        for (var t = 0; t < 20; t++)
        {
            detector.Observe(S(t, 60, P("chrome.exe", 70)));
            alerts.AddRange(chrome.Evaluate(detector.Events, T0.AddSeconds(t)));
            none.AddRange(other.Evaluate(detector.Events, T0.AddSeconds(t)));
        }

        Assert.Single(alerts);
        Assert.Empty(none);
    }

    [Fact]
    public void DisabledRulesAndOtherKindsStayQuiet()
    {
        var detector = new SlowdownDetector();
        var engine = new AlertEngine
        {
            Rules = [new AlertRule { Kind = EventKind.HighCpu, Enabled = false }, new AlertRule { Kind = EventKind.DiskBusy, MinDurationSeconds = 0 }],
        };
        Assert.Empty(Run(engine, detector, 0, 120, 99));
    }

    [Fact]
    public void RulesAreSanitizedAndCapped()
    {
        var bad = new AlertRule { Id = "", Kind = (EventKind)99, MinDurationSeconds = -5, CooldownMinutes = 0, ProcessFilter = "  a\u0007b" + new string('x', 200) };
        var clean = bad.Sanitized();
        Assert.NotEmpty(clean.Id);
        Assert.Equal(EventKind.HighCpu, clean.Kind);
        Assert.Equal(0, clean.MinDurationSeconds);
        Assert.Equal(1, clean.CooldownMinutes);
        Assert.StartsWith("ab", clean.ProcessFilter, StringComparison.Ordinal);
        Assert.True(clean.ProcessFilter.Length <= AlertRule.MaxProcessFilterLength);

        var many = Enumerable.Range(0, 50).Select(i => new AlertRule { Id = "r" + i }).ToList();
        Assert.Equal(AlertRule.MaxRules, new AppSettings { AlertRules = many }.Sanitized().AlertRules.Count);
    }

    [Fact]
    public void RulesSurviveASaveAndLoad()
    {
        var path = Path.Combine(Path.GetTempPath(), "tracepad-alerts-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var store = new SettingsStore(path);
            var rule = new AlertRule { Kind = EventKind.HighGpu, MinDurationSeconds = 10, ProcessFilter = "blender", CooldownMinutes = 60 };
            Assert.True(store.Save(new AppSettings { AlertRules = [rule], CloseToTray = true }));
            var loaded = store.Load();
            Assert.Equal(rule, Assert.Single(loaded.AlertRules));
            Assert.True(loaded.CloseToTray);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [Fact]
    public void MonitorRaisesAlertsFromDemoData()
    {
        using var monitor = new SystemMonitor(new DemoSource());
        monitor.SetAlertRules([new AlertRule { Kind = EventKind.HighGpu, MinDurationSeconds = 5 }]);
        var raised = new List<Alert>();
        monitor.AlertRaised += (_, a) => raised.Add(a);
        for (var i = 0; i < 90; i++)
        {
            monitor.SampleOnce();
        }

        var alert = Assert.Single(raised);
        Assert.Contains("blender.exe", alert.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescriptionsReadNaturally()
    {
        Assert.Equal("When CPU stays high for 1 min", new AlertRule { Kind = EventKind.HighCpu, MinDurationSeconds = 60 }.Describe());
        Assert.Equal("When a process starts (steam)", new AlertRule { Kind = EventKind.ProcessStarted, ProcessFilter = "steam" }.Describe());
    }
}
