using Tracepad.Core.Analysis;
using Tracepad.Core.Export;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Sources;

namespace Tracepad.Tests.Core;

public sealed class GpuTests
{
    private const string Luid = "luid_0x00000000_0x0000C3A1_phys_0";

    private static KeyValuePair<string, double> E(int pid, int engine, string type, double value) =>
        new($"pid_{pid}_{Luid}_eng_{engine}_engtype_{type}", value);

    [Fact]
    public void ParsesInstanceNames()
    {
        Assert.True(GpuUsage.TryParse($"pid_1234_{Luid}_eng_3_engtype_VideoDecode", out var pid, out var engine));
        Assert.Equal(1234, pid);
        Assert.Equal($"{Luid}_eng_3", engine);
        Assert.False(GpuUsage.TryParse("pid_x_luid_1_eng_0_engtype_3D", out _, out _));
        Assert.False(GpuUsage.TryParse("_Total", out _, out _));
        Assert.False(GpuUsage.TryParse($"pid_-5_{Luid}_eng_0_engtype_3D", out _, out _));
        Assert.False(GpuUsage.TryParse($"pid_7_{Luid}", out _, out _));
    }

    [Fact]
    public void ProcessUseIsItsBusiestEngineAndTotalIsTheBusiestEngine()
    {
        var usage = GpuUsage.Aggregate(
        [
            E(100, 0, "3D", 30), E(100, 0, "3D", 5), E(100, 3, "VideoDecode", 20),
            E(200, 0, "3D", 40), E(200, 5, "Copy", 1),
            E(300, 3, "VideoDecode", double.NaN), E(300, 3, "VideoDecode", -4),
        ],
        [new($"pid_100_{Luid}", 1024), new($"pid_100_luid_0x0_0x2_phys_0", 2048), new("garbage", 99)]);

        Assert.Equal(35, usage.PercentByPid[100]);
        Assert.Equal(40, usage.PercentByPid[200]);
        Assert.False(usage.PercentByPid.ContainsKey(300));
        Assert.Equal(75, usage.SystemPercent);
        Assert.Equal(3072, usage.MemoryByPid[100]);
        Assert.Single(usage.MemoryByPid);
    }

    [Fact]
    public void TotalIsCappedAt100()
    {
        var usage = GpuUsage.Aggregate([E(1, 0, "3D", 80), E(2, 0, "3D", 70)], []);
        Assert.Equal(100, usage.SystemPercent);
    }

    [Fact]
    public void HighGpuEventNamesTheBusiestProcess()
    {
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var detector = new SlowdownDetector(new DetectorOptions { RecordProcessLifecycle = false });
        for (var i = 0; i < 10; i++)
        {
            var game = new ProcessStats(new ProcessKey(7, 7), 1, "game.exe", null, 5, 100, 100, null, null, 1, t0, GpuPercent: 96);
            var system = new SystemStats(t0.AddSeconds(i), 10, 100, 40, 0, 0, null, 0, 0, 1, 1, GpuPercent: 97);
            detector.Observe(new Snapshot(system, [game], [], []));
        }

        var e = Assert.Single(detector.Events);
        Assert.Equal(EventKind.HighGpu, e.Kind);
        Assert.Equal("game.exe", e.Culprits[0].Name);
        Assert.True(e.IsOngoing);
    }

    [Fact]
    public void SourcesWithoutGpuNeverRaiseGpuEvents()
    {
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var detector = new SlowdownDetector();
        for (var i = 0; i < 10; i++)
        {
            detector.Observe(new Snapshot(new SystemStats(t0.AddSeconds(i), 10, 100, 40, 0, 0, null, 0, 0, 0, 0), [], [], []));
        }

        Assert.DoesNotContain(detector.Events, e => e.Kind == EventKind.HighGpu);
    }

    [Fact]
    public void DemoSourceShowsAGpuSpike()
    {
        using var monitor = new SystemMonitor(new DemoSource());
        Snapshot last = Snapshot.Empty;
        for (var i = 0; i < 80; i++)
        {
            last = monitor.SampleOnce();
        }

        Assert.True(monitor.Source.Features.HasFlag(SourceFeatures.Gpu));
        Assert.True(last.System.GpuPercent > 80);
        Assert.Equal("blender.exe", last.Processes.MaxBy(p => p.GpuPercent)!.Name);
        Assert.Contains(monitor.Detector.Events, e => e.Kind == EventKind.HighGpu);
    }

    [Fact]
    public void CsvIncludesGpuColumns()
    {
        var csv = CsvExport.Processes([new ProcessStats(new ProcessKey(5, 1), 1, "x", null, 1, 10, 5, null, null, 2, null, 12.5, 2048)]);
        Assert.Contains("gpu_percent,gpu_memory_bytes", csv, StringComparison.Ordinal);
        Assert.Contains(",12.5,2048", csv, StringComparison.Ordinal);
    }
}
