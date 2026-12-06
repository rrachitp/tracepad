using System.Globalization;
using System.Text.Json.Serialization;

namespace Tracepad.Theme;

public enum ThemeMode { System, Light, Dark }

public enum SeedSource { Preset, Custom, WindowsAccent }

public enum PaletteStyle { Tonal, Vibrant, Neutral, Expressive, Fidelity, Monochrome }

public enum ContrastPref { System, Standard, Medium, High }

public enum SurfaceStyle { Solid, Mica }

public enum Density { Compact, Comfortable, Spacious }

public enum MotionPref { System, Full, Reduced, None }

public enum TransparencyPref { System, Full, Reduced }

public enum ColorVision { Default, Protan, Deutan, Tritan }

public sealed record AccentPreset(string Name, string Hex);

public sealed record AppearancePrefs
{
    public const int CurrentVersion = 1;
    public const string DefaultSeed = "#2563EB";

    public static IReadOnlyList<AccentPreset> Presets { get; } =
    [
        new("Ocean", "#2563EB"), new("Sky", "#0EA5E9"), new("Teal", "#0D9488"), new("Forest", "#16A34A"),
        new("Lime", "#65A30D"), new("Amber", "#D97706"), new("Coral", "#EA580C"), new("Crimson", "#DC2626"),
        new("Rose", "#DB2777"), new("Violet", "#7C3AED"), new("Indigo", "#4F46E5"), new("Graphite", "#64748B"),
    ];

    public int Version { get; init; } = CurrentVersion;
    public ThemeMode Mode { get; init; } = ThemeMode.System;
    public SeedSource SeedSource { get; init; } = SeedSource.Preset;
    public string Seed { get; init; } = DefaultSeed;
    public PaletteStyle Style { get; init; } = PaletteStyle.Tonal;
    public ContrastPref Contrast { get; init; } = ContrastPref.System;
    public SurfaceStyle Surface { get; init; } = SurfaceStyle.Solid;
    public Density Density { get; init; } = Density.Comfortable;
    public double TextScale { get; init; } = 1.0;
    public MotionPref Motion { get; init; } = MotionPref.System;
    public TransparencyPref Transparency { get; init; } = TransparencyPref.System;
    public bool BoldFocus { get; init; }
    public ColorVision ColorVision { get; init; } = ColorVision.Default;

    [JsonIgnore]
    public uint SeedArgb => TryParseHex(Seed, out var argb) ? argb : 0xFF2563EB;

    public AppearancePrefs Sanitized() => this with
    {
        Version = CurrentVersion,
        Mode = Defined(Mode, ThemeMode.System),
        SeedSource = Defined(SeedSource, SeedSource.Preset),
        Seed = TryParseHex(Seed, out var argb) ? ToHex(argb) : DefaultSeed,
        Style = Defined(Style, PaletteStyle.Tonal),
        Contrast = Defined(Contrast, ContrastPref.System),
        Surface = Defined(Surface, SurfaceStyle.Solid),
        Density = Defined(Density, Density.Comfortable),
        TextScale = double.IsFinite(TextScale) ? Math.Clamp(Math.Round(TextScale, 3), 0.875, 1.5) : 1.0,
        Motion = Defined(Motion, MotionPref.System),
        Transparency = Defined(Transparency, TransparencyPref.System),
        ColorVision = Defined(ColorVision, ColorVision.Default),
    };

    private static T Defined<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    public static bool TryParseHex(string? text, out uint argb)
    {
        argb = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().TrimStart('#');
        if (s.Length == 3)
        {
            s = string.Concat(s.Select(c => $"{c}{c}"));
        }

        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return false;
        }

        argb = 0xFF000000u | rgb;
        return true;
    }

    public static string ToHex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
}
