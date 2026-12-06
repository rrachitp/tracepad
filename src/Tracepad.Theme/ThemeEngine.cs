using Tracepad.Theme.Mcu;

namespace Tracepad.Theme;

public sealed record OsSignals(
    bool PrefersDark = false,
    uint? AccentArgb = null,
    bool HighContrast = false,
    bool ReducedMotion = false,
    bool ReducedTransparency = false,
    bool MicaSupported = false);

public enum EffectiveMotion { Full, Reduced, None }

public sealed record EffectiveTheme(
    bool IsDark,
    uint SeedArgb,
    Variant Variant,
    double ContrastLevel,
    SurfaceStyle Surface,
    EffectiveMotion Motion,
    Density Density,
    double TextScale,
    bool BoldFocus,
    ColorVision ColorVision,
    string? SurfaceNote);

public static class ThemeResolver
{
    public static EffectiveTheme Resolve(AppearancePrefs prefs, OsSignals os)
    {
        prefs = prefs.Sanitized();
        var isDark = prefs.Mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => os.PrefersDark,
        };

        var seed = prefs.SeedSource == SeedSource.WindowsAccent && os.AccentArgb is { } accent
            ? 0xFF000000u | accent
            : prefs.SeedArgb;

        var contrastLevel = prefs.Contrast switch
        {
            ContrastPref.Standard => 0.0,
            ContrastPref.Medium => 0.5,
            ContrastPref.High => 1.0,
            _ => os.HighContrast ? 1.0 : 0.0,
        };

        var motion = prefs.Motion switch
        {
            MotionPref.Full => EffectiveMotion.Full,
            MotionPref.Reduced => EffectiveMotion.Reduced,
            MotionPref.None => EffectiveMotion.None,
            _ => os.ReducedMotion ? EffectiveMotion.Reduced : EffectiveMotion.Full,
        };

        var reducedTransparency = prefs.Transparency == TransparencyPref.Reduced
            || (prefs.Transparency == TransparencyPref.System && os.ReducedTransparency);
        var highContrast = contrastLevel >= 1.0;
        var surface = prefs.Surface;
        string? note = null;
        if (surface == SurfaceStyle.Mica)
        {
            if (!os.MicaSupported)
            {
                (surface, note) = (SurfaceStyle.Solid, "Mica needs Windows 11, so a solid background is used.");
            }
            else if (reducedTransparency)
            {
                (surface, note) = (SurfaceStyle.Solid, "Transparency is reduced, so a solid background is used.");
            }
            else if (highContrast)
            {
                (surface, note) = (SurfaceStyle.Solid, "High contrast uses a solid background.");
            }
        }

        var variant = prefs.Style switch
        {
            PaletteStyle.Vibrant => Variant.Vibrant,
            PaletteStyle.Neutral => Variant.Neutral,
            PaletteStyle.Expressive => Variant.Expressive,
            PaletteStyle.Fidelity => Variant.Fidelity,
            PaletteStyle.Monochrome => Variant.Monochrome,
            _ => Variant.TonalSpot,
        };

        return new EffectiveTheme(isDark, seed, variant, contrastLevel, surface, motion, prefs.Density,
            prefs.TextScale, prefs.BoldFocus || highContrast, prefs.ColorVision, note);
    }
}

public sealed record StatusColor(uint Color, uint OnColor, uint Container, uint OnContainer);

public sealed class ThemeTokens
{
    private ThemeTokens(EffectiveTheme theme, IReadOnlyDictionary<string, uint> colors, StatusColor success,
        StatusColor warning, StatusColor danger, IReadOnlyList<uint> series)
    {
        Theme = theme;
        Colors = colors;
        Success = success;
        Warning = warning;
        Danger = danger;
        Series = series;
    }

    public EffectiveTheme Theme { get; }
    public IReadOnlyDictionary<string, uint> Colors { get; }
    public StatusColor Success { get; }
    public StatusColor Warning { get; }
    public StatusColor Danger { get; }
    public IReadOnlyList<uint> Series { get; }

    public uint this[string role] => Colors[role];

    public double DensityFactor => Theme.Density switch
    {
        Density.Compact => 0.8,
        Density.Spacious => 1.2,
        _ => 1.0,
    };

    public double ControlHeight => Math.Max(32, Math.Round(36 * DensityFactor * Math.Max(1.0, Theme.TextScale)));

    public double RowHeight => Math.Max(28, Math.Round(34 * DensityFactor * Math.Max(1.0, Theme.TextScale)));

    public TimeSpan FastDuration => Theme.Motion switch
    {
        EffectiveMotion.None => TimeSpan.Zero,
        EffectiveMotion.Reduced => TimeSpan.FromMilliseconds(100),
        _ => TimeSpan.FromMilliseconds(150),
    };

    public TimeSpan BaseDuration => Theme.Motion switch
    {
        EffectiveMotion.None => TimeSpan.Zero,
        EffectiveMotion.Reduced => TimeSpan.FromMilliseconds(150),
        _ => TimeSpan.FromMilliseconds(250),
    };

    public double FocusWidth => Theme.BoldFocus ? 3 : 2;

    public static ThemeTokens Generate(EffectiveTheme theme)
    {
        var source = Hct.FromInt(theme.SeedArgb);
        var scheme = new DynamicScheme(source, theme.Variant, theme.IsDark, theme.ContrastLevel);
        var colors = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var role in MaterialDynamicColors.All)
        {
            colors[role.Name.Replace('_', '-')] = role.GetArgb(scheme);
        }

        var (successBase, warningBase, harmonize) = theme.ColorVision switch
        {
            ColorVision.Protan or ColorVision.Deutan => (0xFF0072B2u, 0xFFE69F00u, false),
            ColorVision.Tritan => (0xFF009E73u, 0xFFCC79A7u, false),
            _ => (0xFF16A34Au, 0xFFD97706u, true),
        };
        var success = Status(harmonize ? Blend.Harmonize(successBase, theme.SeedArgb) : successBase, theme.IsDark);
        var warning = Status(harmonize ? Blend.Harmonize(warningBase, theme.SeedArgb) : warningBase, theme.IsDark);
        var danger = theme.ColorVision is ColorVision.Protan or ColorVision.Deutan
            ? Status(0xFFD55E00, theme.IsDark)
            : new StatusColor(colors["error"], colors["on-error"], colors["error-container"], colors["on-error-container"]);

        uint[] seriesBase = theme.ColorVision == ColorVision.Default
            ? [colors["primary"], colors["tertiary"], Blend.Harmonize(0xFFD97706, theme.SeedArgb), Blend.Harmonize(0xFF0D9488, theme.SeedArgb),
                Blend.Harmonize(0xFF65A30D, theme.SeedArgb)]
            : [0xFF0072B2, 0xFFE69F00, 0xFF56B4E9, 0xFFD55E00, 0xFFCC79A7];
        var seriesTone = theme.IsDark ? 72.0 : 46.0;
        var series = seriesBase.Select((c, i) =>
        {
            var hct = Hct.FromInt(c);
            var chroma = theme.Variant == Variant.Monochrome && i < 2 ? hct.Chroma : Math.Max(hct.Chroma, 40);
            return Hct.From(hct.Hue, chroma, seriesTone).ToInt();
        }).ToArray();

        return new ThemeTokens(theme, colors, success, warning, danger, series);
    }

    private static StatusColor Status(uint baseColor, bool dark)
    {
        var palette = TonalPalette.FromInt(baseColor);
        return dark
            ? new StatusColor(palette.Tone(80), palette.Tone(20), palette.Tone(30), palette.Tone(90))
            : new StatusColor(palette.Tone(40), palette.Tone(100), palette.Tone(90), palette.Tone(10));
    }
}
