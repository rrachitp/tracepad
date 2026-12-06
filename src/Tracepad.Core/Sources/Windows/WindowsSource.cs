using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Startup;

namespace Tracepad.Core.Sources.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsSource : ISystemSource, IProcessController
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<ProcessKey, string?> _pathCache = [];
    private readonly PdhDiskCounters? _disk;
    private readonly PdhGpuCounters? _gpu;
    private readonly EtwNetworkMonitor? _network;
    private readonly List<string> _notes = [];
    private TimeSpan _lastDiskSample;
    private double _diskRead;
    private double _diskWrite;

    public WindowsSource()
    {
        IsElevated = Environment.IsPrivilegedProcess;
        _disk = PdhDiskCounters.TryCreate();
        if (_disk is null)
        {
            _notes.Add("Disk activity counters are unavailable, so disk totals come from process I/O.");
        }

        _gpu = PdhGpuCounters.TryCreate();
        if (_gpu is null)
        {
            _notes.Add("GPU counters are unavailable on this PC, so GPU use isn't shown.");
        }

        if (IsElevated)
        {
            _network = EtwNetworkMonitor.TryStart(out var error);
            if (_network is null)
            {
                _notes.Add("Per-process network tracing could not start: " + error);
            }
        }
        else
        {
            _notes.Add("Run as administrator to see network use per process.");
        }

        Startup = new WindowsStartupSource(IsElevated);
    }

    public bool IsElevated { get; }

    public string Name => "Windows";

    public SourceFeatures Features =>
        SourceFeatures.ProcessDiskIo | SourceFeatures.EndProcess | SourceFeatures.StartupToggle |
        (_disk is null ? SourceFeatures.None : SourceFeatures.DiskActiveTime) |
        (_gpu is null ? SourceFeatures.None : SourceFeatures.Gpu) |
        (_network is null ? SourceFeatures.None : SourceFeatures.ProcessNetwork);

    public IReadOnlyList<string> Notes => _notes;

    public IStartupSource Startup { get; }

    public IProcessController Processes => this;

    public RawSnapshot Capture()
    {
        var monotonic = _clock.Elapsed;
        var gpu = _gpu?.Read();
        var processes = EnumerateProcesses(gpu);
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user;
        var busy = total - idle;
        var mem = new Native.MemoryStatusEx { Length = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<Native.MemoryStatusEx>() };
        Native.GlobalMemoryStatusEx(ref mem);

        double? active = null;
        if (_disk?.Read() is { } disk)
        {
            var dt = _lastDiskSample == TimeSpan.Zero ? 0 : (monotonic - _lastDiskSample).TotalSeconds;
            _diskRead += disk.ReadPerSec * dt;
            _diskWrite += disk.WritePerSec * dt;
            active = disk.ActivePercent;
            _lastDiskSample = monotonic;
        }
        else
        {
            _diskRead = processes.Sum(p => (double)(p.IoReadBytes ?? 0));
            _diskWrite = processes.Sum(p => (double)(p.IoWriteBytes ?? 0));
        }

        var (sent, received) = NetworkTotals();
        var system = new RawSystem(DateTimeOffset.UtcNow, busy, total, (long)mem.TotalPhys,
            (long)(mem.TotalPhys - mem.AvailPhys), (long)_diskRead, (long)_diskWrite, active, sent, received,
            Environment.ProcessorCount, gpu?.SystemPercent);
        return new RawSnapshot(system, processes, monotonic);
    }

    private List<RawProcess> EnumerateProcesses(GpuUsage? gpu)
    {
        var result = new List<RawProcess>(400);
        using var snapshot = Native.CreateToolhelp32Snapshot(Native.Th32csSnapProcess, 0);
        if (snapshot.IsInvalid)
        {
            return result;
        }

        var entry = new Native.ProcessEntry32 { Size = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<Native.ProcessEntry32>() };
        var seen = new HashSet<ProcessKey>();
        for (var ok = Native.Process32First(snapshot, ref entry); ok; ok = Native.Process32Next(snapshot, ref entry))
        {
            var pid = (int)entry.ProcessId;
            ReadOnlySpan<char> nameSpan = entry.ExeFile;
            var nul = nameSpan.IndexOf('\0');
            var name = (nul >= 0 ? nameSpan[..nul] : nameSpan).ToString();
            if (pid == 0)
            {
                name = "System Idle Process";
            }

            long start = 0, cpu = 0, workingSet = 0, privateBytes = 0;
            long? ioRead = null, ioWrite = null;
            string? path = null;
            using (var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, entry.ProcessId))
            {
                if (!handle.IsInvalid)
                {
                    if (Native.GetProcessTimes(handle, out var creation, out _, out var k, out var u))
                    {
                        start = creation > 0 ? DateTime.FromFileTimeUtc(creation).Ticks : 0;
                        cpu = k + u;
                    }

                    var counters = new Native.ProcessMemoryCountersEx { Size = (uint)System.Runtime.CompilerServices.Unsafe.SizeOf<Native.ProcessMemoryCountersEx>() };
                    if (Native.GetProcessMemoryInfo(handle, ref counters, counters.Size))
                    {
                        workingSet = (long)counters.WorkingSetSize;
                        privateBytes = (long)counters.PrivateUsage;
                    }

                    if (Native.GetProcessIoCounters(handle, out var io))
                    {
                        ioRead = (long)io.ReadTransferCount;
                        ioWrite = (long)io.WriteTransferCount;
                    }

                    path = CachedPath(new ProcessKey(pid, start), handle);
                }
            }

            var key = new ProcessKey(pid, start);
            if (pid == 0 || !seen.Add(key))
            {
                continue;
            }

            result.Add(new RawProcess(pid, (int)entry.ParentProcessId, name, start, TimeSpan.FromTicks(cpu), workingSet,
                privateBytes, ioRead, ioWrite, (int)entry.Threads, path, _network?.BytesFor(pid),
                gpu is null ? null : gpu.PercentByPid.GetValueOrDefault(pid),
                gpu is null ? null : gpu.MemoryByPid.GetValueOrDefault(pid)));
        }

        if (_pathCache.Count > 4096)
        {
            var live = result.Select(r => r.Key).ToHashSet();
            foreach (var stale in _pathCache.Keys.Where(k => !live.Contains(k)).ToList())
            {
                _pathCache.Remove(stale);
            }
        }

        return result;
    }

    private string? CachedPath(ProcessKey key, SafeProcessHandle handle)
    {
        if (_pathCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var buffer = new char[1024];
        var size = (uint)buffer.Length;
        var path = Native.QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, (int)size) : null;
        _pathCache[key] = path;
        return path;
    }

    private static (long Sent, long Received) NetworkTotals()
    {
        long sent = 0, received = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up
                    || nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                sent += stats.BytesSent;
                received += stats.BytesReceived;
            }
        }
        catch (NetworkInformationException)
        {
        }

        return (sent, received);
    }

    public EndProcessOutcome Terminate(ProcessKey key)
    {
        using var handle = Native.OpenProcess(Native.ProcessTerminate | Native.ProcessQueryLimitedInformation, false, (uint)key.Pid);
        if (handle.IsInvalid)
        {
            return Marshal.GetLastPInvokeError() == 5 ? EndProcessOutcome.AccessDenied : EndProcessOutcome.NotFound;
        }

        if (!Native.GetProcessTimes(handle, out var creation, out _, out _, out _)
            || DateTime.FromFileTimeUtc(creation).Ticks != key.StartTicks)
        {
            return EndProcessOutcome.NotFound;
        }

        var name = Path.GetFileName(CachedPath(key, handle));
        if (ProcessSafety.IsProtected(name, key.Pid))
        {
            return EndProcessOutcome.Protected;
        }

        if (Native.TerminateProcess(handle, 1))
        {
            return EndProcessOutcome.Ended;
        }

        return Marshal.GetLastPInvokeError() == 5 ? EndProcessOutcome.AccessDenied : EndProcessOutcome.Failed;
    }

    public void Dispose()
    {
        _disk?.Dispose();
        _gpu?.Dispose();
        _network?.Dispose();
    }
}
