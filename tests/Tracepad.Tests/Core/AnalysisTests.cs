using Tracepad.Core.Analysis;
using Tracepad.Core.Model;

namespace Tracepad.Tests.Core;

public sealed class AnalysisTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ProcessStats P(int pid, int parent, double cpu = 0, long ws = 100, int startOffset = 0, string? name = null, long priv = 100) =>
        new(new ProcessKey(pid, pid), parent, name ?? $"p{pid}", null, cpu, ws, priv, null, null, 1, T0.AddSeconds(startOffset));

    private static Snapshot S(int second, double cpu, IReadOnlyList<ProcessStats> procs, double mem = 40,
        IReadOnlyList<ProcessStats>? started = null, IReadOnlyList<ProcessStats>? exited = null) =>
        new(new SystemStats(T0.AddSeconds(second), cpu, 100, (long)mem, 0, 0, null, 0, 0, procs.Count, 0), procs, started ?? [], exited ?? []);

    [Fact]
    public void TreeLinksChildrenAndAggregatesTotals()
    {
        var roots = ProcessTree.Build([P(1, 0, 1, 10), P(2, 1, 2, 20), P(3, 2, 3, 30), P(4, 99, 4, 40)]);
        Assert.Equal(2, roots.Count);
        var one = roots.Single(r => r.Stats.Pid == 1);
        Assert.Equal(6, one.TotalCpu);
        Assert.Equal(60, one.TotalWorkingSet);
        Assert.Equal(2, one.Descendants);
    }

    [Fact]
    public void ParentThatStartedAfterTheChildIsIgnored()
    {
        var roots = ProcessTree.Build([P(1, 0, startOffset: 50), P(2, 1, startOffset: 10)]);
        Assert.Equal(2, roots.Count);
    }

    [Fact]
    public void CyclesAndSelfParentsDoNotHang()
    {
        var roots = ProcessTree.Build([P(1, 2), P(2, 1), P(3, 3)]);
        Assert.Equal(3, roots.Count);
    }

    [Fact]
    public void FlattenRespectsExpansionAndOrder()
    {
        var roots = ProcessTree.Build([P(1, 0, 1), P(2, 1, 5), P(3, 1, 9), P(4, 0, 2)]);
        Comparison<ProcessNode> byCpuDesc = (a, b) => b.TotalCpu.CompareTo(a.TotalCpu);
        var collapsed = ProcessTree.Flatten(roots, _ => false, byCpuDesc);
        Assert.Equal([1, 4], collapsed.Select(r => r.Node.Stats.Pid));
        var expanded = ProcessTree.Flatten(roots, _ => true, byCpuDesc);
        Assert.Equal([1, 3, 2, 4], expanded.Select(r => r.Node.Stats.Pid));
        Assert.Equal(1, expanded[1].Depth);
        Assert.True(expanded[0].HasChildren && expanded[0].Expanded);
    }

    [Fact]
    public void HighCpuNeedsToBeSustainedAndClearsWithHysteresis()
    {
        var detector = new SlowdownDetector(new DetectorOptions { RecordProcessLifecycle = false });
        var hot = new[] { P(10, 0, 70, name: "build.exe"), P(11, 0, 20, name: "game.exe") };
        for (var s = 0; s < 4; s++)
        {
            detector.Observe(S(s, 95, hot));
        }

        Assert.Empty(detector.Events);
        detector.Observe(S(5, 95, hot));
        var e = Assert.Single(detector.Events, x => x.Kind == EventKind.HighCpu);
        Assert.Equal(T0, e.Start);
        Assert.Equal("build.exe", e.Culprits[0].Name);
        Assert.True(e.IsOngoing);

        detector.Observe(S(6, 75, hot));
        detector.Observe(S(7, 60, hot));
        detector.Observe(S(8, 60, hot));
        Assert.True(e.IsOngoing);
        detector.Observe(S(10, 60, hot));
        Assert.Equal(T0.AddSeconds(10), e.End);
        Assert.Equal(95, e.Peak);
    }

    [Fact]
    public void ShortSpikesAreIgnored()
    {
        var detector = new SlowdownDetector();
        for (var s = 0; s < 30; s++)
        {
            detector.Observe(S(s, s % 4 == 0 ? 99 : 20, []));
        }

        Assert.DoesNotContain(detector.Events, e => e.Kind == EventKind.HighCpu);
    }

    [Fact]
    public void ProcessHogIsReportedOnceAndEndsWhenTheProcessExits()
    {
        var detector = new SlowdownDetector();
        var hog = P(42, 0, 80, name: "miner.exe");
        for (var s = 0; s <= 12; s++)
        {
            detector.Observe(S(s, 30, [hog]));
        }

        var e = Assert.Single(detector.Events, x => x.Kind == EventKind.ProcessHog);
        Assert.Contains("miner.exe", e.Title, StringComparison.Ordinal);
        detector.Observe(S(13, 10, [], exited: [hog]));
        Assert.NotNull(e.End);
    }

    [Fact]
    public void SteadyMemoryGrowthIsReported()
    {
        var detector = new SlowdownDetector(new DetectorOptions { GrowthBytes = 1000, GrowthWindow = TimeSpan.FromMinutes(1) });
        for (var s = 0; s < 10; s++)
        {
            detector.Observe(S(s, 10, [P(7, 0, name: "leaky.exe", priv: 100 + s * 200)]));
        }

        var e = Assert.Single(detector.Events, x => x.Kind == EventKind.MemoryGrowth);
        Assert.Contains("leaky.exe", e.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void LifecycleEventsAreSkippedForTheBaselineSample()
    {
        var detector = new SlowdownDetector();
        var p = P(5, 0, name: "new.exe");
        detector.Observe(S(0, 1, [p], started: [p]), isBaseline: true);
        Assert.Empty(detector.Events);
        detector.Observe(S(1, 1, [p], started: [p]));
        Assert.Equal("new.exe started", Assert.Single(detector.Events).Title);
    }

    [Fact]
    public void EventListIsBounded()
    {
        var detector = new SlowdownDetector(new DetectorOptions { MaxEvents = 100 });
        for (var s = 0; s < 150; s++)
        {
            var p = P(1000 + s, 0);
            detector.Observe(S(s, 1, [p], started: [p]));
        }

        Assert.Equal(100, detector.Events.Count);
    }

    [Fact]
    public void OptionsAreSanitized()
    {
        var options = new DetectorOptions { CpuHighPercent = 500, CpuClearPercent = 200, MaxEvents = 1 }.Sanitized();
        Assert.Equal(100, options.CpuHighPercent);
        Assert.Equal(99, options.CpuClearPercent);
        Assert.Equal(100, options.MaxEvents);
    }
}
