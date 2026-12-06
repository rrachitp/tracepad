using Tracepad.Core.Analysis;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Sources;
using Tracepad.Core.Storage;

namespace Tracepad.Tests.Core;

public sealed class HistoryTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Directory.CreateTempSubdirectory("tracepad-history").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static MinuteRecord M(DateTimeOffset at, double cpu = 10) => new(at, cpu, cpu + 5, 40, 42, null, null, 100, 200, [new("a.exe", 3)]);

    private static StoredEvent E(DateTimeOffset start, int minutes = 3) =>
        new(EventKind.HighCpu, EventSeverity.Warning, start, start.AddMinutes(minutes), "High CPU usage", "detail", 97, [new("a.exe", 1, 90)]);

    [Fact]
    public void RecordsRoundTripAcrossDays()
    {
        var store = new HistoryStore(_dir);
        Assert.True(store.Append(M(T0)));
        Assert.True(store.Append(M(T0.AddDays(1), 55)));
        Assert.True(store.Append(E(T0.AddMinutes(5))));
        var data = new HistoryStore(_dir).Load(T0.AddHours(-1), T0.AddDays(2));
        Assert.Equal(2, data.Minutes.Count);
        Assert.Equal(55, data.Minutes[1].CpuAvg);
        var e = Assert.Single(data.Events);
        Assert.Equal("a.exe", e.Culprits[0].Name);
        Assert.Equal(2, Directory.GetFiles(_dir, "*.jsonl").Length);
    }

    [Fact]
    public void CorruptAndHostileLinesAreSkipped()
    {
        var store = new HistoryStore(_dir);
        store.Append(M(T0));
        var file = Directory.GetFiles(_dir).Single();
        File.AppendAllText(file, "{not json\n{\"type\":\"minute\"}\n{\"type\":\"event\",\"event\":{\"kind\":\"Nope\"}}\n" + new string('x', 70_000) + "\n");
        store.Append(M(T0.AddMinutes(1)));
        var data = store.Load(T0.AddHours(-1), T0.AddHours(1));
        Assert.Equal(2, data.Minutes.Count);
        Assert.Equal(4, data.SkippedLines);
    }

    [Fact]
    public void DayFilesAreSizeCapped()
    {
        var store = new HistoryStore(_dir);
        store.Append(M(T0));
        var file = Directory.GetFiles(_dir).Single();
        using (var fs = new FileStream(file, FileMode.Append))
        {
            fs.SetLength(HistoryStore.MaxFileBytes - 10);
        }

        Assert.False(store.Append(M(T0.AddMinutes(1))));
        Assert.Equal(HistoryStore.MaxFileBytes - 10, new FileInfo(file).Length);
    }

    [Fact]
    public void PruneOnlyDeletesOldDayFiles()
    {
        var store = new HistoryStore(_dir);
        for (var d = 0; d < 10; d++)
        {
            store.Append(M(T0.AddDays(-d)));
        }

        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "keep me");
        File.WriteAllText(Path.Combine(_dir, "2026-01-01.jsonl.bak"), "keep me");
        Assert.Equal(2, store.Prune(7, T0));
        Assert.Equal(8, Directory.GetFiles(_dir, "*.jsonl").Length);
        store.Clear();
        Assert.Empty(Directory.GetFiles(_dir, "*.jsonl"));
        Assert.True(File.Exists(Path.Combine(_dir, "notes.txt")));
        Assert.True(File.Exists(Path.Combine(_dir, "2026-01-01.jsonl.bak")));
        Assert.Equal(0, store.SizeBytes());
    }

    [Fact]
    public void RecorderWritesMinutesAndFinishedSlowdownsThatSurviveARestart()
    {
        var store = new HistoryStore(_dir);
        using (var monitor = new SystemMonitor(new DemoSource()))
        using (var recorder = new HistoryRecorder(monitor, store, keepDays: 7))
        {
            for (var i = 0; i < 150; i++)
            {
                monitor.SampleOnce();
            }
        }

        var data = new HistoryStore(_dir).Load(DemoHistory.Now.AddDays(-1), DemoHistory.Now.AddDays(1));
        Assert.InRange(data.Minutes.Count, 2, 4);
        Assert.All(data.Minutes, m => Assert.InRange(m.CpuAvg, 0, 100));
        Assert.Contains(data.Minutes, m => m.Top.Count == 3);
        Assert.Contains(data.Events, e => e.Kind == EventKind.HighCpu);
        Assert.Contains(data.Events, e => e.Kind == EventKind.HighGpu);
        Assert.DoesNotContain(data.Events, e => e.Kind == EventKind.ProcessStarted);
        Assert.Equal(data.Events.Count, data.Events.Select(e => (e.Kind, e.Start, e.Title)).Distinct().Count());
    }

    [Fact]
    public void RecorderWritesNothingWhenTurnedOff()
    {
        var store = new HistoryStore(_dir);
        using (var monitor = new SystemMonitor(new DemoSource()))
        using (var recorder = new HistoryRecorder(monitor, store, keepDays: 0))
        {
            for (var i = 0; i < 70; i++)
            {
                monitor.SampleOnce();
            }
        }

        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void DemoHistoryCoversAWeekWithSlowdowns()
    {
        var store = new HistoryStore(_dir);
        DemoHistory.Seed(store);
        var data = store.Load(DemoHistory.Now.AddDays(-7), DemoHistory.Now);
        Assert.InRange(data.Minutes.Count, 2000, 2020);
        Assert.Contains(data.Events, e => e.Kind == EventKind.HighGpu);
        Assert.Contains(data.Events, e => e.Kind == EventKind.DiskBusy);
        Assert.InRange(store.SizeBytes(), 100_000, 2_000_000);
    }

    [Fact]
    public void RestoredEventsKeepTheirTimesAndCulprits()
    {
        var e = TimelineEvent.Restore(-1, EventKind.DiskBusy, EventSeverity.Warning, T0, T0.AddMinutes(4), "Disk is busy", "d", 99,
            [new Culprit("x.exe", 3, 5)]);
        Assert.False(e.IsOngoing);
        Assert.Equal(TimeSpan.FromMinutes(4), e.Duration(T0.AddDays(1)));
        Assert.Equal(99, e.Peak);
    }
}
