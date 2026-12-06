namespace Tracepad.Core.Model;

public readonly record struct ProcessKey(int Pid, long StartTicks)
{
    public override string ToString() => $"{Pid}@{StartTicks}";
}

public sealed record RawProcess(
    int Pid,
    int ParentPid,
    string Name,
    long StartTicks,
    TimeSpan CpuTime,
    long WorkingSet,
    long PrivateBytes,
    long? IoReadBytes,
    long? IoWriteBytes,
    int Threads,
    string? Path = null,
    long? NetBytes = null,
    double? GpuPercent = null,
    long? GpuMemory = null)
{
    public ProcessKey Key => new(Pid, StartTicks);
}

public sealed record RawSystem(
    DateTimeOffset Timestamp,
    long CpuBusyTicks,
    long CpuTotalTicks,
    long MemoryTotal,
    long MemoryUsed,
    long DiskReadBytes,
    long DiskWriteBytes,
    double? DiskActivePercent,
    long NetSentBytes,
    long NetReceivedBytes,
    int LogicalProcessors,
    double? GpuPercent = null);

public sealed record RawSnapshot(RawSystem System, IReadOnlyList<RawProcess> Processes, TimeSpan Monotonic);

[Flags]
public enum SourceFeatures
{
    None = 0,
    ProcessDiskIo = 1,
    ProcessNetwork = 2,
    DiskActiveTime = 4,
    StartupToggle = 8,
    EndProcess = 16,
    Gpu = 32,
}

public sealed record SystemStats(
    DateTimeOffset Timestamp,
    double CpuPercent,
    long MemoryTotal,
    long MemoryUsed,
    double DiskReadPerSec,
    double DiskWritePerSec,
    double? DiskActivePercent,
    double NetSendPerSec,
    double NetReceivePerSec,
    int ProcessCount,
    int ThreadCount,
    double? GpuPercent = null)
{
    public double MemoryPercent => MemoryTotal <= 0 ? 0 : 100.0 * MemoryUsed / MemoryTotal;

    public double DiskPerSec => DiskReadPerSec + DiskWritePerSec;

    public double NetPerSec => NetSendPerSec + NetReceivePerSec;
}

public sealed record ProcessStats(
    ProcessKey Key,
    int ParentPid,
    string Name,
    string? Path,
    double CpuPercent,
    long WorkingSet,
    long PrivateBytes,
    double? DiskPerSec,
    double? NetPerSec,
    int Threads,
    DateTimeOffset? StartTime,
    double? GpuPercent = null,
    long? GpuMemory = null)
{
    public int Pid => Key.Pid;
}

public sealed record Snapshot(SystemStats System, IReadOnlyList<ProcessStats> Processes, IReadOnlyList<ProcessStats> Started, IReadOnlyList<ProcessStats> Exited)
{
    public static Snapshot Empty { get; } = new(
        new SystemStats(DateTimeOffset.MinValue, 0, 0, 0, 0, 0, null, 0, 0, 0, 0),
        [], [], []);
}
