using Tracepad.Theme;
using Tracepad.Theme.Mcu;

namespace Tracepad.Tests.Theme;

public sealed class ThemeEngineTests
{
    [Fact]
    public void SystemModeFollowsTheOs()
    {
        var prefs = new AppearancePrefs { Mode = ThemeMode.System };
        Assert.True(ThemeResolver.Resolve(prefs, new OsSignals(PrefersDark: true)).IsDark);
        Assert.False(ThemeResolver.Resolve(prefs, new OsSignals(PrefersDark: false)).IsDark);
        Assert.False(ThemeResolver.Resolve(prefs with { Mode = ThemeMode.Light }, new OsSignals(PrefersDark: true)).IsDark);
    }

    [Fact]
    public void WindowsAccentIsUsedOnlyWhenAvailable()
    {
        var prefs = new AppearancePrefs { SeedSource = SeedSource.WindowsAccent, Seed = "#DC2626" };
        Assert.Equal(0xFF0078D4u, ThemeResolver.Resolve(prefs, new OsSignals(AccentArgb: 0x0078D4)).SeedArgb);
        Assert.Equal(0xFFDC2626u, ThemeResolver.Resolve(prefs, new OsSignals()).SeedArgb);
    }

    [Fact]
    public void ReducedTransparencyAndHighContrastForceSolidSurfaces()
    {
        var prefs = new AppearancePrefs { Surface = SurfaceStyle.Mica };
        var os = new OsSignals(MicaSupported: true);
        Assert.Equal(SurfaceStyle.Mica, ThemeResolver.Resolve(prefs, os).Surface);
        Assert.Equal(SurfaceStyle.Solid, ThemeResolver.Resolve(prefs, os with { ReducedTransparency = true }).Surface);
        Assert.Equal(SurfaceStyle.Solid, ThemeResolver.Resolve(prefs with { Contrast = ContrastPref.High }, os).Surface);
        var unsupported = ThemeResolver.Resolve(prefs, new OsSignals());
        Assert.Equal(SurfaceStyle.Solid, unsupported.Surface);
        Assert.NotNull(unsupported.SurfaceNote);
    }

    [Fact]
    public void OsHighContrastRaisesContrastAndBoldsFocus()
    {
        var theme = ThemeResolver.Resolve(new AppearancePrefs(), new OsSignals(HighContrast: true));
        Assert.Equal(1.0, theme.ContrastLevel);
        Assert.True(theme.BoldFocus);
        var explicitStandard = ThemeResolver.Resolve(new AppearancePrefs { Contrast = ContrastPref.Standard }, new OsSignals(HighContrast: true));
        Assert.Equal(0.0, explicitStandard.ContrastLevel);
    }

    [Fact]
    public void MotionFollowsTheOsUnlessOverridden()
    {
        Assert.Equal(EffectiveMotion.Reduced, ThemeResolver.Resolve(new AppearancePrefs(), new OsSignals(ReducedMotion: true)).Motion);
        var none = ThemeResolver.Resolve(new AppearancePrefs { Motion = MotionPref.None }, new OsSignals());
        Assert.Equal(TimeSpan.Zero, ThemeTokens.Generate(none).FastDuration);
    }

    [Fact]
    public void SanitizeRepairsBadValues()
    {
        var bad = new AppearancePrefs { Seed = "not a colour", TextScale = 9, Mode = (ThemeMode)42, Version = 0 };
        var clean = bad.Sanitized();
        Assert.Equal(AppearancePrefs.DefaultSeed, clean.Seed);
        Assert.Equal(1.5, clean.TextScale);
        Assert.Equal(ThemeMode.System, clean.Mode);
        Assert.Equal(AppearancePrefs.CurrentVersion, clean.Version);
        Assert.Equal("#AABBCC", (bad with { Seed = "abc" }).Sanitized().Seed);
    }

    public static TheoryData<string> Seeds => ["#2563EB", "#FFFF00", "#0000FF", "#808080", "#7F8082", "#0D9488", "#DB2777", "#000000", "#FFFFFF", "#65A30D", "#D97706", "#64748B"];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ContentPairsMeetWcagAaForEverySeedModeAndContrast(string seed)
    {
        string[][] pairs =
        [
            ["primary", "on-primary"], ["primary-container", "on-primary-container"],
            ["secondary-container", "on-secondary-container"], ["tertiary-container", "on-tertiary-container"],
            ["error", "on-error"], ["error-container", "on-error-container"], ["surface", "on-surface"],
            ["surface-container-low", "on-surface"], ["surface-container-high", "on-surface"],
            ["surface-container-highest", "on-surface"], ["inverse-surface", "inverse-on-surface"],
        ];
        foreach (var style in Enum.GetValues<PaletteStyle>())
        {
            foreach (var dark in new[] { false, true })
            {
                foreach (var contrast in new[] { ContrastPref.Standard, ContrastPref.Medium, ContrastPref.High })
                {
                    var prefs = new AppearancePrefs { Seed = seed, Style = style, Mode = dark ? ThemeMode.Dark : ThemeMode.Light, Contrast = contrast };
                    var tokens = ThemeTokens.Generate(ThemeResolver.Resolve(prefs, new OsSignals()));
                    foreach (var pair in pairs)
                    {
                        var ratio = Contrast.RatioOfArgb(tokens[pair[0]], tokens[pair[1]]);
                        Assert.True(ratio >= 4.5, $"{seed} {style} dark={dark} {contrast}: {pair[0]}/{pair[1]} = {ratio:F2}");
                    }

                    foreach (var status in new[] { tokens.Success, tokens.Warning, tokens.Danger })
                    {
                        Assert.True(Contrast.RatioOfArgb(status.Color, status.OnColor) >= 4.5);
                        Assert.True(Contrast.RatioOfArgb(status.Container, status.OnContainer) >= 4.5);
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(ColorVision.Default)]
    [InlineData(ColorVision.Protan)]
    [InlineData(ColorVision.Tritan)]
    public void ChartSeriesStayReadableOnCards(ColorVision vision)
    {
        foreach (var dark in new[] { false, true })
        {
            var prefs = new AppearancePrefs { Mode = dark ? ThemeMode.Dark : ThemeMode.Light, ColorVision = vision };
            var tokens = ThemeTokens.Generate(ThemeResolver.Resolve(prefs, new OsSignals()));
            Assert.Equal(5, tokens.Series.Count);
            Assert.Equal(5, tokens.Series.Distinct().Count());
            foreach (var color in tokens.Series)
            {
                Assert.True(Contrast.RatioOfArgb(color, tokens["surface-container-low"]) >= 3.0);
            }
        }
    }
}
