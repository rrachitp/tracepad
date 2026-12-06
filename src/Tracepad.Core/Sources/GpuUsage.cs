using System.Globalization;

namespace Tracepad.Core.Sources;

/// <summary>Per-process and total GPU use, aggregated from Windows "GPU Engine" counter instances.</summary>
public sealed record GpuUsage(double SystemPercent, IReadOnlyDictionary<int, double> PercentByPid, IReadOnlyDictionary<int, long> MemoryByPid)
{
    public static GpuUsage Empty { get; } = new(0, new Dictionary<int, double>(), new Dictionary<int, long>());

    /// <summary>
    /// Instances look like <c>pid_1234_luid_0x00000000_0x0000C3A1_phys_0_eng_3_engtype_3D</c>. Like Task Manager, a
    /// process's GPU use is its busiest engine, and the system total is the busiest engine across all processes.
    /// </summary>
    public static GpuUsage Aggregate(IEnumerable<KeyValuePair<string, double>> engines, IEnumerable<KeyValuePair<string, double>> memory)
    {
        ArgumentNullException.ThrowIfNull(engines);
        ArgumentNullException.ThrowIfNull(memory);
        var perEngine = new Dictionary<string, double>(StringComparer.Ordinal);
        var perProcessEngine = new Dictionary<(int Pid, string Engine), double>();
        foreach (var (instance, value) in engines)
        {
            if (!double.IsFinite(value) || value <= 0 || !TryParse(instance, out var pid, out var engine))
            {
                continue;
            }

            perEngine[engine] = perEngine.GetValueOrDefault(engine) + value;
            perProcessEngine[(pid, engine)] = perProcessEngine.GetValueOrDefault((pid, engine)) + value;
        }

        var byPid = new Dictionary<int, double>();
        foreach (var ((pid, _), value) in perProcessEngine)
        {
            byPid[pid] = Math.Min(100, Math.Max(byPid.GetValueOrDefault(pid), value));
        }

        var mem = new Dictionary<int, long>();
        foreach (var (instance, value) in memory)
        {
            if (double.IsFinite(value) && value > 0 && TryParsePid(instance, out var pid))
            {
                mem[pid] = mem.GetValueOrDefault(pid) + (long)value;
            }
        }

        var system = perEngine.Count == 0 ? 0 : Math.Min(100, perEngine.Values.Max());
        return new GpuUsage(system, byPid, mem);
    }

    public static bool TryParse(string instance, out int pid, out string engine)
    {
        engine = "";
        if (!TryParsePid(instance, out pid))
        {
            return false;
        }

        var luid = instance.IndexOf("_luid_", StringComparison.Ordinal);
        var type = instance.IndexOf("_engtype_", StringComparison.Ordinal);
        if (luid < 0 || type <= luid)
        {
            return false;
        }

        engine = instance[(luid + 1)..type];
        return engine.Contains("_eng_", StringComparison.Ordinal);
    }

    public static bool TryParsePid(string instance, out int pid)
    {
        pid = 0;
        if (string.IsNullOrEmpty(instance) || !instance.StartsWith("pid_", StringComparison.Ordinal))
        {
            return false;
        }

        var end = instance.IndexOf('_', 4);
        return end > 4 && int.TryParse(instance.AsSpan(4, end - 4), NumberStyles.None, CultureInfo.InvariantCulture, out pid) && pid > 0;
    }
}
