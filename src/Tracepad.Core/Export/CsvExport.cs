using System.Globalization;
using System.Text;
using Tracepad.Core.Analysis;
using Tracepad.Core.Model;

namespace Tracepad.Core.Export;

public static class CsvExport
{
    public static string Escape(string? value)
    {
        value ??= "";
        if (value.Length > 0 && (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r'))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Line(params string?[] cells) => string.Join(',', cells.Select(Escape));

    public static string Processes(IEnumerable<ProcessStats> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var sb = new StringBuilder();
        sb.AppendLine(Line("pid", "parent_pid", "name", "cpu_percent", "working_set_bytes", "private_bytes", "disk_bytes_per_sec",
            "network_bytes_per_sec", "threads", "start_time_utc", "path", "gpu_percent", "gpu_memory_bytes"));
        foreach (var p in processes)
        {
            sb.AppendLine(Line(p.Pid.ToString(CultureInfo.InvariantCulture), p.ParentPid.ToString(CultureInfo.InvariantCulture), p.Name,
                N(p.CpuPercent), p.WorkingSet.ToString(CultureInfo.InvariantCulture), p.PrivateBytes.ToString(CultureInfo.InvariantCulture),
                p.DiskPerSec is { } d ? N(d) : "", p.NetPerSec is { } n ? N(n) : "", p.Threads.ToString(CultureInfo.InvariantCulture),
                p.StartTime?.ToString("O", CultureInfo.InvariantCulture), p.Path, p.GpuPercent is { } g ? N(g) : "",
                p.GpuMemory?.ToString(CultureInfo.InvariantCulture)));
        }

        return sb.ToString();
    }

    public static string History(IEnumerable<SystemStats> history)
    {
        ArgumentNullException.ThrowIfNull(history);
        var sb = new StringBuilder();
        sb.AppendLine(Line("time_utc", "cpu_percent", "memory_used_bytes", "memory_total_bytes", "disk_read_bytes_per_sec",
            "disk_write_bytes_per_sec", "disk_active_percent", "net_send_bytes_per_sec", "net_receive_bytes_per_sec", "processes", "threads", "gpu_percent"));
        foreach (var s in history)
        {
            sb.AppendLine(Line(s.Timestamp.ToString("O", CultureInfo.InvariantCulture), N(s.CpuPercent),
                s.MemoryUsed.ToString(CultureInfo.InvariantCulture), s.MemoryTotal.ToString(CultureInfo.InvariantCulture), N(s.DiskReadPerSec),
                N(s.DiskWritePerSec), s.DiskActivePercent is { } a ? N(a) : "", N(s.NetSendPerSec), N(s.NetReceivePerSec),
                s.ProcessCount.ToString(CultureInfo.InvariantCulture), s.ThreadCount.ToString(CultureInfo.InvariantCulture),
                s.GpuPercent is { } g ? N(g) : ""));
        }

        return sb.ToString();
    }

    public static string Timeline(IEnumerable<TimelineEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var sb = new StringBuilder();
        sb.AppendLine(Line("start_utc", "end_utc", "kind", "severity", "title", "detail", "culprits"));
        foreach (var e in events)
        {
            sb.AppendLine(Line(e.Start.ToString("O", CultureInfo.InvariantCulture), e.End?.ToString("O", CultureInfo.InvariantCulture),
                e.Kind.ToString(), e.Severity.ToString(), e.Title, e.Detail,
                string.Join("; ", e.Culprits.Select(c => $"{c.Name} ({c.Pid})"))));
        }

        return sb.ToString();
    }

    public static async Task WriteAsync(string path, string content, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var temp = full + ".tmp";
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(true), token).ConfigureAwait(false);
        File.Move(temp, full, overwrite: true);
    }
}
