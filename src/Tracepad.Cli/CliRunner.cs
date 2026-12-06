using System.Globalization;
using Tracepad.Core;
using Tracepad.Core.Export;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Sources;

namespace Tracepad.Cli;

public static class CliRunner
{
    public const string Usage = """
        tracepad-cli: command-line companion to the tracepad desktop app.

        Usage:
          tracepad-cli snapshot [--top N] [--sort cpu|memory|gpu|disk] [--demo]
          tracepad-cli watch [--seconds N] [--demo]
          tracepad-cli export processes|history|timeline --out FILE [--seconds N] [--demo]
          tracepad-cli startup [--demo]
          tracepad-cli --version | --help

        --demo uses simulated data and changes nothing on this PC.
        """;

    internal sealed record Options(string Command, string? What, int Top, string Sort, int Seconds, string? Out, bool Demo);

    internal static Options? Parse(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        if (args.Count == 0)
        {
            error = "Missing command.";
            return null;
        }

        var command = args[0];
        string? what = null;
        int top = 15, seconds = 10;
        string sort = "cpu";
        string? output = null;
        var demo = false;
        var i = 1;
        if (command == "export" && args.Count > 1 && !args[1].StartsWith("--", StringComparison.Ordinal))
        {
            what = args[1];
            i = 2;
        }

        for (; i < args.Count; i++)
        {
            string Next()
            {
                if (i + 1 >= args.Count)
                {
                    throw new ArgumentException($"{args[i]} needs a value.");
                }

                return args[++i];
            }

            try
            {
                switch (args[i])
                {
                    case "--demo": demo = true; break;
                    case "--top": top = Math.Clamp(int.Parse(Next(), CultureInfo.InvariantCulture), 1, 500); break;
                    case "--seconds": seconds = Math.Clamp(int.Parse(Next(), CultureInfo.InvariantCulture), 1, 3600); break;
                    case "--sort": sort = Next(); break;
                    case "--out": output = Next(); break;
                    default:
                        error = $"Unknown option {args[i]}.";
                        return null;
                }
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
            {
                error = ex is ArgumentException ? ex.Message : $"{args[i - 1]} needs a whole number.";
                return null;
            }
        }

        if (command is not ("snapshot" or "watch" or "export" or "startup"))
        {
            error = $"Unknown command {command}.";
            return null;
        }

        if (sort is not ("cpu" or "memory" or "gpu" or "disk"))
        {
            error = "--sort must be cpu, memory, gpu or disk.";
            return null;
        }

        if (command == "export" && (what is not ("processes" or "history" or "timeline") || string.IsNullOrWhiteSpace(output)))
        {
            error = "export needs processes, history or timeline and --out FILE.";
            return null;
        }

        return new Options(command, what, top, sort, seconds, output, demo);
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        if (args.Count > 0 && args[0] is "--help" or "-h" or "help")
        {
            await stdout.WriteLineAsync(Usage);
            return 0;
        }

        if (args.Count > 0 && args[0] == "--version")
        {
            await stdout.WriteLineAsync("tracepad-cli " + typeof(CliRunner).Assembly.GetName().Version?.ToString(3));
            return 0;
        }

        var options = Parse(args, out var error);
        if (options is null)
        {
            await stderr.WriteLineAsync(error);
            await stderr.WriteLineAsync(Usage);
            return 2;
        }

        using var monitor = new SystemMonitor(SourceFactory.Create(options.Demo), intervalMs: 1000);
        var delay = options.Demo ? TimeSpan.Zero : TimeSpan.FromSeconds(1);
        switch (options.Command)
        {
            case "snapshot":
                monitor.SampleOnce();
                await Task.Delay(delay, token);
                await PrintTable(monitor.SampleOnce(), options, stdout);
                return 0;
            case "startup":
                foreach (var item in monitor.Source.Startup.List())
                {
                    await stdout.WriteLineAsync($"{(item.Enabled ? "on " : "off")}  {item.Name}  [{item.Location}]  {item.Command}");
                }

                return 0;
            default:
                var seen = 0;
                for (var s = 0; s <= options.Seconds; s++)
                {
                    monitor.SampleOnce();
                    if (options.Command == "watch")
                    {
                        foreach (var e in monitor.Detector.Events.Skip(seen).Where(e => e.Severity != Core.Analysis.EventSeverity.Info))
                        {
                            await stdout.WriteLineAsync($"{e.Start.ToLocalTime():HH:mm:ss}  {e.Title}  {string.Join(", ", e.Culprits.Select(c => c.Name))}");
                        }

                        seen = monitor.Detector.Events.Count;
                    }

                    if (s < options.Seconds)
                    {
                        await Task.Delay(delay, token);
                    }
                }

                if (options.Command == "export")
                {
                    var csv = options.What switch
                    {
                        "processes" => CsvExport.Processes(monitor.Latest.Processes),
                        "history" => CsvExport.History(monitor.History()),
                        _ => CsvExport.Timeline(monitor.Detector.Events),
                    };
                    await CsvExport.WriteAsync(options.Out!, csv, token);
                    await stdout.WriteLineAsync($"Wrote {Path.GetFullPath(options.Out!)}");
                }
                else
                {
                    await stdout.WriteLineAsync($"Watched {options.Seconds} s: {monitor.Detector.Events.Count(e => e.Severity != Core.Analysis.EventSeverity.Info)} slowdown(s).");
                }

                return 0;
        }
    }

    private static async Task PrintTable(Snapshot snapshot, Options options, TextWriter stdout)
    {
        var s = snapshot.System;
        await stdout.WriteLineAsync($"CPU {Format.Percent(s.CpuPercent)} · Memory {Format.Bytes(s.MemoryUsed)} / {Format.Bytes(s.MemoryTotal)} · " +
                                    (s.GpuPercent is { } gpu ? $"GPU {Format.Percent(gpu)} · " : "") +
                                    $"Disk {Format.Rate(s.DiskPerSec)} · Network {Format.Rate(s.NetPerSec)} · {s.ProcessCount} processes");
        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync($"{"PID",7}  {"CPU",6}  {"MEMORY",10}  {"DISK",12}  NAME");
        IEnumerable<ProcessStats> rows = options.Sort switch
        {
            "memory" => snapshot.Processes.OrderByDescending(p => p.WorkingSet),
            "disk" => snapshot.Processes.OrderByDescending(p => p.DiskPerSec ?? 0),
            "gpu" => snapshot.Processes.OrderByDescending(p => p.GpuPercent ?? 0),
            _ => snapshot.Processes.OrderByDescending(p => p.CpuPercent),
        };
        foreach (var p in rows.Take(options.Top))
        {
            await stdout.WriteLineAsync($"{p.Pid,7}  {Format.Percent(p.CpuPercent),6}  {Format.Bytes(p.WorkingSet),10}  {(p.DiskPerSec is { } d ? Format.Rate(d) : "-"),12}  {p.Name}");
        }
    }
}
