using System.Text.Json;
using System.Text.Json.Serialization;
using Tracepad.Core.Analysis;
using Tracepad.Core.Sampling;
using Tracepad.Theme;

namespace Tracepad.Core.Settings;

public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;
    public AppearancePrefs Appearance { get; init; } = new();
    public int SampleIntervalMs { get; init; } = 1000;
    public int HistoryMinutes { get; init; } = 10;
    public bool ConfirmEndTask { get; init; } = true;
    public bool TreeView { get; init; } = true;
    public bool ShowLifecycleEvents { get; init; } = true;
    public double CpuAlertPercent { get; init; } = 85;
    public double MemoryAlertPercent { get; init; } = 90;
    public string LastPage { get; init; } = "overview";

    public AppSettings Sanitized() => this with
    {
        Version = CurrentVersion,
        Appearance = (Appearance ?? new AppearancePrefs()).Sanitized(),
        SampleIntervalMs = Math.Clamp(SampleIntervalMs, SystemMonitor.MinIntervalMs, SystemMonitor.MaxIntervalMs),
        HistoryMinutes = Math.Clamp(HistoryMinutes, 1, 60),
        CpuAlertPercent = double.IsFinite(CpuAlertPercent) ? Math.Clamp(CpuAlertPercent, 50, 100) : 85,
        MemoryAlertPercent = double.IsFinite(MemoryAlertPercent) ? Math.Clamp(MemoryAlertPercent, 50, 100) : 90,
        LastPage = LastPage is "overview" or "processes" or "startup" or "timeline" or "settings" ? LastPage : "overview",
    };

    public DetectorOptions ToDetectorOptions() => new()
    {
        CpuHighPercent = CpuAlertPercent,
        CpuClearPercent = CpuAlertPercent - 15,
        MemoryHighPercent = MemoryAlertPercent,
        MemoryClearPercent = MemoryAlertPercent - 5,
        RecordProcessLifecycle = ShowLifecycleEvents,
    };
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public sealed class SettingsStore(string path)
{
    public const long MaxFileBytes = 64 * 1024;

    public string Path { get; } = path;

    public static string DefaultPath()
    {
        var root = OperatingSystem.IsWindows()
            ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
                ? xdg
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return System.IO.Path.Combine(root, "tracepad", "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists || info.Length > MaxFileBytes)
            {
                return new AppSettings();
            }

            using var stream = info.OpenRead();
            var loaded = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings);
            return (loaded ?? new AppSettings()).Sanitized();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var temp = Path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings.Sanitized(), SettingsJsonContext.Default.AppSettings));
            File.Move(temp, Path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
