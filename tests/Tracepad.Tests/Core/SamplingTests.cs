using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Sources;

namespace Tracepad.Tests.Core;

public sealed class SamplingTests
{
    private static RawSystem Sys(int second, long busy, long total, long read = 0, long sent = 0) =>
        new(DateTimeOffset.UnixEpoch.AddSeconds(second), busy, total, 1000, 400, read, 0, null, sent, 0, 4);

    private static RawProcess Proc(int pid, long start, double cpuSeconds, long io = 0, string name = "app.exe") =>
        new(pid, 1, name, start, TimeSpan.FromSeconds(cpuSeconds), 100, 80, io, 0, 3);

    [Fact]
    public void FirstSampleHasNoRatesAndSecondComputesThem()
    {
        var calc = new RateCalculator();
        var first = calc.Next(new RawSnapshot(Sys(0, 0, 0), [Proc(10, 1, 0)], TimeSpan.Zero));
        Assert.Equal(0, first.System.CpuPercent);
        Assert.Empty(first.Started);

        var second = calc.Next(new RawSnapshot(Sys(1, 250, 1000, read: 4096, sent: 2048), [Proc(10, 1, 2.0, io: 1000)], TimeSpan.FromSeconds(1)));
        Assert.Equal(25, second.System.CpuPercent, 3);
        Assert.Equal(4096, second.System.DiskReadPerSec, 3);
        Assert.Equal(2048, second.System.NetSendPerSec, 3);
        var p = Assert.Single(second.Processes);
        Assert.Equal(50, p.CpuPercent, 3);
        Assert.Equal(1000, p.DiskPerSec!.Value, 3);
    }

    [Fact]
    public void PidReuseIsTreatedAsANewProcess()
    {
        var calc = new RateCalculator();
        calc.Next(new RawSnapshot(Sys(0, 0, 0), [Proc(10, 1, 100)], TimeSpan.Zero));
        var next = calc.Next(new RawSnapshot(Sys(1, 0, 1000), [Proc(10, 2, 0.5, name: "other.exe")], TimeSpan.FromSeconds(1)));
        Assert.Equal(0, Assert.Single(next.Processes).CpuPercent);
        Assert.Equal("other.exe", Assert.Single(next.Started).Name);
        Assert.Equal("app.exe", Assert.Single(next.Exited).Name);
    }

    [Fact]
    public void CounterResetsNeverProduceNegativeRates()
    {
        var calc = new RateCalculator();
        calc.Next(new RawSnapshot(Sys(0, 500, 1000, read: 9000, sent: 9000), [], TimeSpan.Zero));
        var next = calc.Next(new RawSnapshot(Sys(1, 100, 2000, read: 10, sent: 10), [], TimeSpan.FromSeconds(1)));
        Assert.Equal(0, next.System.CpuPercent);
        Assert.Equal(0, next.System.DiskReadPerSec);
        Assert.Equal(0, next.System.NetSendPerSec);
    }

    [Fact]
    public void ProcessCpuIsClampedToOneHundred()
    {
        var calc = new RateCalculator();
        calc.Next(new RawSnapshot(Sys(0, 0, 0), [Proc(10, 1, 0)], TimeSpan.Zero));
        var next = calc.Next(new RawSnapshot(Sys(1, 0, 1), [Proc(10, 1, 50)], TimeSpan.FromSeconds(1)));
        Assert.Equal(100, next.Processes[0].CpuPercent);
    }

    [Fact]
    public void RingBufferKeepsTheNewestItems()
    {
        var ring = new RingBuffer<int>(3);
        foreach (var i in Enumerable.Range(1, 5))
        {
            ring.Add(i);
        }

        Assert.Equal([3, 4, 5], ring.ToArray());
        ring.Resize(2);
        Assert.Equal([4, 5], ring.ToArray());
        ring.Resize(4);
        ring.Add(6);
        Assert.Equal([4, 5, 6], ring.ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(() => ring[3]);
    }

    [Fact]
    public void ProtectedProcessesIncludeCriticalSystemProcessesAndSelf()
    {
        Assert.True(ProcessSafety.IsProtected("csrss.exe", 700));
        Assert.True(ProcessSafety.IsProtected("CSRSS.EXE", 700));
        Assert.True(ProcessSafety.IsProtected("anything", 4));
        Assert.True(ProcessSafety.IsProtected("tracepad", Environment.ProcessId));
        Assert.False(ProcessSafety.IsProtected("notepad.exe", 1234));
    }

    [Fact]
    public void MonitorWithDemoSourceRaisesTheScriptedSlowdown()
    {
        using var monitor = new SystemMonitor(new DemoSource());
        for (var i = 0; i < 90; i++)
        {
            monitor.SampleOnce();
        }

        var events = monitor.Detector.Events;
        var cpu = Assert.Single(events, e => e.Kind == Tracepad.Core.Analysis.EventKind.HighCpu);
        Assert.NotNull(cpu.End);
        Assert.Contains(cpu.Culprits, c => c.Name == "MSBuild.exe");
        Assert.Contains(events, e => e.Kind == Tracepad.Core.Analysis.EventKind.ProcessHog && e.Title.StartsWith("MSBuild.exe", StringComparison.Ordinal));
        Assert.Contains(events, e => e.Kind == Tracepad.Core.Analysis.EventKind.MemoryGrowth && e.Title.StartsWith("node.exe", StringComparison.Ordinal));
        Assert.Contains(events, e => e.Kind == Tracepad.Core.Analysis.EventKind.ProcessStarted);
        Assert.Equal(89, monitor.History().Length);
        Assert.NotEmpty(monitor.ProcessCpuHistory(monitor.Latest.Processes[0].Key));
    }

    [Fact]
    public void DemoSourceEndsOrdinaryProcessesButNotProtectedOnes()
    {
        using var monitor = new SystemMonitor(new DemoSource());
        monitor.SampleOnce();
        var snapshot = monitor.SampleOnce();
        var spotify = snapshot.Processes.Single(p => p.Name == "Spotify.exe");
        var csrss = snapshot.Processes.Single(p => p.Name == "csrss.exe");
        Assert.Equal(EndProcessOutcome.Protected, monitor.Source.Processes.Terminate(csrss.Key));
        Assert.Equal(EndProcessOutcome.NotFound, monitor.Source.Processes.Terminate(spotify.Key with { StartTicks = 1 }));
        Assert.Equal(EndProcessOutcome.Ended, monitor.Source.Processes.Terminate(spotify.Key));
        Assert.DoesNotContain(monitor.SampleOnce().Processes, p => p.Name == "Spotify.exe");
    }

    [Fact]
    public async Task MonitorLoopStartsAndStopsCleanly()
    {
        using var monitor = new SystemMonitor(new DemoSource(), intervalMs: 500);
        var count = 0;
        using var got = new SemaphoreSlim(0);
        monitor.Updated += (_, _) =>
        {
            if (Interlocked.Increment(ref count) == 2)
            {
                got.Release();
            }
        };
        monitor.Start();
        monitor.Start();
        Assert.True(await got.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        monitor.Stop();
        var after = Volatile.Read(ref count);
        await Task.Delay(700, TestContext.Current.CancellationToken);
        Assert.Equal(after, Volatile.Read(ref count));
    }

    [Fact]
    public void LinuxSourceReadsLiveProcessesWhenAvailable()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Linux only");
        }

        using var monitor = new SystemMonitor(new LinuxProcSource());
        monitor.SampleOnce();
        Thread.Sleep(600);
        var snapshot = monitor.SampleOnce();
        Assert.Contains(snapshot.Processes, p => p.Pid == Environment.ProcessId);
        Assert.True(snapshot.System.MemoryTotal > 0);
        Assert.InRange(snapshot.System.CpuPercent, 0, 100);
    }

    [Fact]
    public void WindowsSourceReadsLiveProcessesWhenAvailable()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows only");
        }

        using var monitor = new SystemMonitor(SourceFactory.Create(demo: false));
        monitor.SampleOnce();
        Thread.Sleep(600);
        var snapshot = monitor.SampleOnce();
        var self = Assert.Single(snapshot.Processes, p => p.Pid == Environment.ProcessId);
        Assert.True(self.WorkingSet > 0);
        Assert.False(string.IsNullOrEmpty(self.Path));
        Assert.True(snapshot.System.MemoryTotal > 0);
        Assert.NotNull(monitor.Source.Startup.List());
    }
}
