using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Tracepad.Core.Analysis;

namespace Tracepad.Core.Storage;

public sealed record TopProcess(string Name, double Cpu);

/// <summary>One minute of system activity: averages and peaks, plus the three busiest processes.</summary>
public sealed record MinuteRecord(
    DateTimeOffset At,
    double CpuAvg,
    double CpuMax,
    double MemoryAvg,
    double MemoryMax,
    double? GpuAvg,
    double? GpuMax,
    double DiskAvg,
    double NetAvg,
    IReadOnlyList<TopProcess> Top);

public sealed record StoredEvent(
    EventKind Kind,
    EventSeverity Severity,
    DateTimeOffset Start,
    DateTimeOffset End,
    string Title,
    string Detail,
    double Peak,
    IReadOnlyList<Culprit> Culprits);

public sealed record HistoryLine(string Type, MinuteRecord? Minute = null, StoredEvent? Event = null);

public sealed record HistoryData(IReadOnlyList<MinuteRecord> Minutes, IReadOnlyList<StoredEvent> Events, int SkippedLines);

[JsonSourceGenerationOptions(UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HistoryLine))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext;

/// <summary>
/// Saved history: one JSON Lines file per UTC day in a folder of its own. Files are append-only and size-capped,
/// unreadable lines are skipped, and only files named like <c>2026-12-06.jsonl</c> are ever read or deleted.
/// </summary>
public sealed partial class HistoryStore
{
    public const long MaxFileBytes = 8L * 1024 * 1024;
    public const int MaxLineChars = 64 * 1024;
    private const string Extension = ".jsonl";
    private readonly Lock _gate = new();

    public HistoryStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
    }

    public string Directory { get; }

    public static string DefaultDirectory()
    {
        var root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
                ? xdg
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(root, "tracepad", "history");
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\.jsonl$", RegexOptions.CultureInvariant)]
    private static partial Regex DayFile();

    private string PathFor(DateOnly day) => Path.Combine(Directory, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension);

    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);

    public bool Append(MinuteRecord minute) => Write(Day(minute.At), new HistoryLine("minute", Minute: minute));

    public bool Append(StoredEvent stored) => Write(Day(stored.End), new HistoryLine("event", Event: stored));

    private bool Write(DateOnly day, HistoryLine line)
    {
        var json = JsonSerializer.Serialize(line, HistoryJsonContext.Default.HistoryLine);
        if (json.Length > MaxLineChars)
        {
            return false;
        }

        lock (_gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Directory);
                var path = PathFor(day);
                var info = new FileInfo(path);
                if (info.Exists && info.Length + json.Length + 1 > MaxFileBytes)
                {
                    return false;
                }

                File.AppendAllText(path, json + "\n", Encoding.UTF8);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public HistoryData Load(DateTimeOffset from, DateTimeOffset to)
    {
        var minutes = new List<MinuteRecord>();
        var events = new List<StoredEvent>();
        var skipped = 0;
        lock (_gate)
        {
            for (var day = Day(from); day <= Day(to); day = day.AddDays(1))
            {
                var path = PathFor(day);
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    foreach (var text in File.ReadLines(path, Encoding.UTF8))
                    {
                        var line = Parse(text);
                        if (line?.Minute is { } m && m.At >= from && m.At <= to)
                        {
                            minutes.Add(m);
                        }
                        else if (line?.Event is { } e && e.End >= from && e.Start <= to)
                        {
                            events.Add(e);
                        }
                        else if (line is null && text.Length > 0)
                        {
                            skipped++;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }
        }

        return new HistoryData(minutes.OrderBy(m => m.At).ToList(), events.OrderBy(e => e.Start).ToList(), skipped);
    }

    private static HistoryLine? Parse(string text)
    {
        if (text.Length == 0 || text.Length > MaxLineChars)
        {
            return null;
        }

        try
        {
            var line = JsonSerializer.Deserialize(text, HistoryJsonContext.Default.HistoryLine);
            return line switch
            {
                { Type: "minute", Minute: { } m } when Valid(m) => line,
                { Type: "event", Event: { } e } when Valid(e) => line,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Valid(MinuteRecord m) =>
        double.IsFinite(m.CpuAvg) && double.IsFinite(m.CpuMax) && double.IsFinite(m.MemoryAvg) && double.IsFinite(m.MemoryMax) && m.Top is not null;

    private static bool Valid(StoredEvent e) =>
        Enum.IsDefined(e.Kind) && e.End >= e.Start && e.Title is { Length: > 0 and <= 300 } && e.Detail is not null && e.Culprits is not null;

    private IEnumerable<FileInfo> Files()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        return new DirectoryInfo(Directory).EnumerateFiles("*" + Extension).Where(f => DayFile().IsMatch(f.Name));
    }

    /// <summary>
    /// Deletes day files older than <paramref name="keepDays"/> days and returns how many were removed. The day that
    /// contains the cut-off is kept so a "last N days" view is always complete; 0 deletes everything.
    /// </summary>
    public int Prune(int keepDays, DateTimeOffset now)
    {
        var oldest = keepDays <= 0 ? DateOnly.MaxValue : Day(now).AddDays(-keepDays);
        var removed = 0;
        lock (_gate)
        {
            foreach (var file in Files().ToList())
            {
                if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day) && day < oldest)
                {
                    try
                    {
                        file.Delete();
                        removed++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }

        return removed;
    }

    public long SizeBytes()
    {
        lock (_gate)
        {
            try
            {
                return Files().Sum(f => f.Length);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }

    public void Clear() => Prune(0, DateTimeOffset.UtcNow);
}
