using System.Diagnostics;
using System.Globalization;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Startup;

namespace Tracepad.Core.Sources;

public sealed class LinuxProcSource : ISystemSource, IProcessController
{
    private const double ClockTicks = 100.0;
    private readonly string _root;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly long _bootUnixSeconds;

    public LinuxProcSource(string root = "/proc", IStartupSource? startup = null)
    {
        _root = root;
        _bootUnixSeconds = ReadBootTime();
        Startup = startup ?? new XdgAutostartSource();
    }

    public string Name => "Linux /proc";

    public SourceFeatures Features => SourceFeatures.ProcessDiskIo | SourceFeatures.EndProcess | SourceFeatures.StartupToggle;

    public IReadOnlyList<string> Notes { get; } =
        ["Linux support is for development. Per-process network use needs Windows with administrator rights."];

    public IStartupSource Startup { get; }

    public IProcessController Processes => this;

    public RawSnapshot Capture()
    {
        var monotonic = _clock.Elapsed;
        var (busy, total, cores) = ProcParsers.ParseCpu(ReadLines("stat"));
        var (memTotal, memAvailable) = ProcParsers.ParseMeminfo(ReadLines("meminfo"));
        var (read, write) = ProcParsers.ParseDiskstats(ReadLines("diskstats"));
        var (sent, received) = ProcParsers.ParseNetDev(ReadLines("net/dev"));
        var processes = new List<RawProcess>();
        foreach (var dir in SafeEnumerate())
        {
            var name = Path.GetFileName(dir);
            if (!int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                continue;
            }

            var process = ReadProcess(dir, pid);
            if (process is not null)
            {
                processes.Add(process);
            }
        }

        var system = new RawSystem(DateTimeOffset.UtcNow, busy, total, memTotal, memTotal - memAvailable, read, write, null,
            sent, received, cores);
        return new RawSnapshot(system, processes, monotonic);
    }

    private RawProcess? ReadProcess(string dir, int pid)
    {
        try
        {
            var stat = ProcParsers.ParseProcessStat(File.ReadAllText(Path.Combine(dir, "stat")));
            if (stat is null)
            {
                return null;
            }

            var s = stat.Value;
            long? ioRead = null;
            long? ioWrite = null;
            try
            {
                (ioRead, ioWrite) = ProcParsers.ParseIo(File.ReadLines(Path.Combine(dir, "io")));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }

            string? exe = null;
            try
            {
                exe = new FileInfo(Path.Combine(dir, "exe")).LinkTarget;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
            }

            var startUnix = _bootUnixSeconds + s.StartTicks / ClockTicks;
            var startTicks = DateTimeOffset.UnixEpoch.AddSeconds(startUnix).UtcTicks;
            var cpu = TimeSpan.FromSeconds((s.UserTicks + s.SystemTicks) / ClockTicks);
            var pageSize = Environment.SystemPageSize;
            var (resident, shared) = ProcParsers.ParseStatm(File.ReadAllText(Path.Combine(dir, "statm")));
            return new RawProcess(pid, s.ParentPid, s.Name, startTicks, cpu, resident * pageSize,
                Math.Max(0, resident - shared) * pageSize, ioRead, ioWrite, s.Threads, exe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    public EndProcessOutcome Terminate(ProcessKey key)
    {
        try
        {
            using var process = Process.GetProcessById(key.Pid);
            var current = ReadProcess(Path.Combine(_root, key.Pid.ToString(CultureInfo.InvariantCulture)), key.Pid);
            if (current is null || Math.Abs(current.StartTicks - key.StartTicks) > TimeSpan.TicksPerSecond)
            {
                return EndProcessOutcome.NotFound;
            }

            if (ProcessSafety.IsProtected(current.Name, key.Pid))
            {
                return EndProcessOutcome.Protected;
            }

            process.Kill();
            return EndProcessOutcome.Ended;
        }
        catch (ArgumentException)
        {
            return EndProcessOutcome.NotFound;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return EndProcessOutcome.AccessDenied;
        }
        catch (InvalidOperationException)
        {
            return EndProcessOutcome.NotFound;
        }
    }

    private List<string> SafeEnumerate()
    {
        try
        {
            return Directory.EnumerateDirectories(_root).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string[] ReadLines(string relative)
    {
        try
        {
            return File.ReadAllLines(Path.Combine(_root, relative));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private long ReadBootTime()
    {
        foreach (var line in ReadLines("stat"))
        {
            if (line.StartsWith("btime ", StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(6).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var boot))
            {
                return boot;
            }
        }

        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - Environment.TickCount64 / 1000;
    }

    public void Dispose()
    {
    }
}

public readonly record struct ProcStat(int Pid, string Name, int ParentPid, long UserTicks, long SystemTicks, int Threads, long StartTicks);

public static class ProcParsers
{
    private static long L(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    public static ProcStat? ParseProcessStat(string text)
    {
        var open = text.IndexOf('(', StringComparison.Ordinal);
        var close = text.LastIndexOf(')');
        if (open < 0 || close < open)
        {
            return null;
        }

        var pid = (int)L(text[..open].Trim());
        var name = text[(open + 1)..close];
        var rest = text[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (rest.Length < 20)
        {
            return null;
        }

        return new ProcStat(pid, name, (int)L(rest[1]), L(rest[11]), L(rest[12]), (int)L(rest[17]), L(rest[19]));
    }

    public static (long Busy, long Total, int Cores) ParseCpu(IEnumerable<string> lines)
    {
        long busy = 0, total = 0;
        var cores = 0;
        foreach (var line in lines)
        {
            if (line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(L).ToArray();
                var idle = (f.Length > 3 ? f[3] : 0) + (f.Length > 4 ? f[4] : 0);
                total = f.Take(8).Sum();
                busy = total - idle;
            }
            else if (line.StartsWith("cpu", StringComparison.Ordinal) && line.Length > 3 && char.IsDigit(line[3]))
            {
                cores++;
            }
        }

        return (busy, total, Math.Max(1, cores));
    }

    public static (long Total, long Available) ParseMeminfo(IEnumerable<string> lines)
    {
        long total = 0, available = 0, free = 0, buffers = 0, cached = 0;
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var kb = L(parts[1]) * 1024;
            switch (parts[0])
            {
                case "MemTotal:": total = kb; break;
                case "MemAvailable:": available = kb; break;
                case "MemFree:": free = kb; break;
                case "Buffers:": buffers = kb; break;
                case "Cached:": cached = kb; break;
            }
        }

        return (total, available > 0 ? available : free + buffers + cached);
    }

    public static (long Read, long Write) ParseDiskstats(IEnumerable<string> lines)
    {
        long read = 0, write = 0;
        foreach (var line in lines)
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length < 10)
            {
                continue;
            }

            var dev = f[2];
            var isWhole = (dev.StartsWith("sd", StringComparison.Ordinal) || dev.StartsWith("vd", StringComparison.Ordinal)
                           || dev.StartsWith("xvd", StringComparison.Ordinal)) && !char.IsDigit(dev[^1])
                          || dev.StartsWith("nvme", StringComparison.Ordinal) && !dev.Contains('p', StringComparison.Ordinal);
            if (!isWhole)
            {
                continue;
            }

            read += L(f[5]) * 512;
            write += L(f[9]) * 512;
        }

        return (read, write);
    }

    public static (long Sent, long Received) ParseNetDev(IEnumerable<string> lines)
    {
        long sent = 0, received = 0;
        foreach (var line in lines)
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
            {
                continue;
            }

            var iface = line[..colon].Trim();
            if (iface == "lo")
            {
                continue;
            }

            var f = line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length >= 9)
            {
                received += L(f[0]);
                sent += L(f[8]);
            }
        }

        return (sent, received);
    }

    public static (long? Read, long? Write) ParseIo(IEnumerable<string> lines)
    {
        long? read = null, write = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("read_bytes:", StringComparison.Ordinal))
            {
                read = L(line[11..].Trim());
            }
            else if (line.StartsWith("write_bytes:", StringComparison.Ordinal))
            {
                write = L(line[12..].Trim());
            }
        }

        return (read, write);
    }

    public static (long Resident, long Shared) ParseStatm(string text)
    {
        var f = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return f.Length >= 3 ? (L(f[1]), L(f[2])) : (0, 0);
    }
}
