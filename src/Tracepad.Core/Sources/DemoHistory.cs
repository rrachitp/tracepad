using Tracepad.Core.Analysis;
using Tracepad.Core.Storage;

namespace Tracepad.Core.Sources;

/// <summary>Seven days of simulated history for demo mode, written every five minutes with a daily rhythm.</summary>
public static class DemoHistory
{
    public static DateTimeOffset Now { get; } = new DateTimeOffset(2026, 12, 6, 8, 42, 0, TimeSpan.Zero);

    public static void Seed(HistoryStore store, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        var end = now ?? Now;
        var rng = new Random(42);
        var start = end.AddDays(-7);
        start = start.AddTicks(-(start.UtcTicks % TimeSpan.FromMinutes(5).Ticks));
        for (var at = start; at < end; at = at.AddMinutes(5))
        {
            var local = at.ToOffset(TimeSpan.FromHours(5.5));
            var hour = local.Hour + local.Minute / 60.0;
            var working = hour is >= 9.5 and < 19 && local.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
            var evening = hour is >= 20 and < 23.5;
            var cpu = (working ? 22 : evening ? 14 : 3) + rng.NextDouble() * 8;
            var build = working && local.Minute < 10 && local.Hour % 3 == 0;
            var render = evening && local.DayOfWeek is DayOfWeek.Tuesday or DayOfWeek.Friday && local.Hour == 21;
            if (build)
            {
                cpu = 88 + rng.NextDouble() * 10;
            }

            var memory = 36 + (working ? 14 : 4) + rng.NextDouble() * 4 + (render ? 30 : 0);
            var gpu = render ? 90 + rng.NextDouble() * 8 : (working || evening ? 4 : 1) + rng.NextDouble() * 3;
            TopProcess[] top = build
                ? [new("MSBuild.exe", 52), new("VBCSCompiler.exe", 21), new("Code.exe", 4)]
                : render
                    ? [new("blender.exe", 14), new("chrome.exe", 3), new("dwm.exe", 1)]
                    : working
                        ? [new("chrome.exe", 7), new("Code.exe", 5), new("Teams.exe", 3)]
                        : [new("svchost.exe", 1), new("MsMpEng.exe", 0.8), new("explorer.exe", 0.5)];
            store.Append(new MinuteRecord(at, Math.Round(cpu, 1), Math.Round(Math.Min(100, cpu + 9), 1), Math.Round(memory, 1),
                Math.Round(memory + 2, 1), Math.Round(gpu, 1), Math.Round(Math.Min(100, gpu + 4), 1), 2_000_000 + rng.Next(8_000_000),
                600_000 + rng.Next(3_000_000), top));

            if (build && local.Minute == 0)
            {
                store.Append(new StoredEvent(EventKind.HighCpu, EventSeverity.Warning, at, at.AddMinutes(6), "High CPU usage",
                    "Overall CPU stayed above 85%.", 97, [new("MSBuild.exe", 7406, 61), new("VBCSCompiler.exe", 7460, 23)]));
            }

            if (render && local.Minute == 5)
            {
                store.Append(new StoredEvent(EventKind.HighGpu, EventSeverity.Warning, at, at.AddMinutes(48), "GPU is busy",
                    "GPU use stayed above 90%.", 98, [new("blender.exe", 9512, 96)]));
                store.Append(new StoredEvent(EventKind.MemoryPressure, EventSeverity.Warning, at.AddMinutes(10), at.AddMinutes(31),
                    "Memory is nearly full", "Memory use stayed above 90%.", 93,
                    [new("blender.exe", 9512, 9.8e9), new("chrome.exe", 5016, 2.1e9), new("Code.exe", 4120, 1.2e9)]));
            }

            if (local.Hour == 3 && local.Minute == 0 && local.DayOfWeek == DayOfWeek.Sunday)
            {
                store.Append(new StoredEvent(EventKind.DiskBusy, EventSeverity.Warning, at, at.AddMinutes(14), "Disk is busy",
                    "The disk was busy for a sustained period.", 99, [new("OneDrive.exe", 9104, 140e6), new("MsMpEng.exe", 2012, 40e6)]));
            }
        }
    }
}
