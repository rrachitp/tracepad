using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Tracepad.Theme;

namespace Tracepad.App.Kit;

public sealed class ThemeService
{
    private readonly Application _app;
    private readonly FluentTheme? _fluent;
    private OsSignals _os;

    public ThemeService(Application app, AppearancePrefs prefs, OsSignals os)
    {
        _app = app;
        _fluent = app.Styles.OfType<FluentTheme>().FirstOrDefault();
        Prefs = prefs.Sanitized();
        _os = os;
        Effective = ThemeResolver.Resolve(Prefs, os);
        Tokens = ThemeTokens.Generate(Effective);
        Apply();
    }

    public AppearancePrefs Prefs { get; private set; }

    public EffectiveTheme Effective { get; private set; }

    public ThemeTokens Tokens { get; private set; }

    public OsSignals Os => _os;

    public event EventHandler? Changed;

    public void Update(AppearancePrefs prefs)
    {
        Prefs = prefs.Sanitized();
        Regenerate();
    }

    public void UpdateOs(OsSignals os)
    {
        _os = os;
        Regenerate();
    }

    public void ToggleMode()
    {
        var next = Effective.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        Update(Prefs with { Mode = next });
    }

    private void Regenerate()
    {
        Effective = ThemeResolver.Resolve(Prefs, _os);
        Tokens = ThemeTokens.Generate(Effective);
        Apply();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static Color ToColor(uint argb) => Color.FromUInt32(argb);

    public Color this[string role] => ToColor(Tokens[role]);

    private static Color Overlay(Color baseColor, Color layer, double alpha) => Color.FromRgb(
        (byte)Math.Round(baseColor.R + (layer.R - baseColor.R) * alpha),
        (byte)Math.Round(baseColor.G + (layer.G - baseColor.G) * alpha),
        (byte)Math.Round(baseColor.B + (layer.B - baseColor.B) * alpha));

    private static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B);

    private void Apply()
    {
        var r = _app.Resources;
        var t = Tokens;
        foreach (var (role, argb) in t.Colors)
        {
            Set(r, role, ToColor(argb));
        }

        void Status(string name, StatusColor s)
        {
            Set(r, name, ToColor(s.Color));
            Set(r, "on-" + name, ToColor(s.OnColor));
            Set(r, name + "-container", ToColor(s.Container));
            Set(r, "on-" + name + "-container", ToColor(s.OnContainer));
        }

        Status("success", t.Success);
        Status("warning", t.Warning);
        Status("danger", t.Danger);
        for (var i = 0; i < t.Series.Count; i++)
        {
            Set(r, "series" + i, ToColor(t.Series[i]));
        }

        var onSurface = this["on-surface"];
        Set(r, "primary-hover", Overlay(this["primary"], this["on-primary"], 0.08));
        Set(r, "secondary-container-hover", Overlay(this["secondary-container"], this["on-secondary-container"], 0.08));
        Set(r, "danger-hover", Overlay(ToColor(t.Danger.Color), ToColor(t.Danger.OnColor), 0.08));
        Set(r, "primary-hover-layer", WithAlpha(this["primary"], 0.08));
        Set(r, "hover-layer", WithAlpha(onSurface, 0.08));
        Set(r, "pressed-layer", WithAlpha(onSurface, 0.12));
        Set(r, "disabled-container", WithAlpha(onSurface, 0.12));
        Set(r, "disabled-content", WithAlpha(onSurface, 0.38));
        Set(r, "focus", this["primary"]);
        Set(r, "scrim-layer", WithAlpha(this["scrim"], 0.4));
        var mica = Effective.Surface == SurfaceStyle.Mica;
        Set(r, "window", mica ? WithAlpha(this["surface"], Effective.IsDark ? 0.55 : 0.62) : this["surface"]);
        Set(r, "rail", mica ? Colors.Transparent : this["surface-container"]);

        var scale = Effective.TextScale;
        r["f.xs"] = 12 * scale;
        r["f.sm"] = 13 * scale;
        r["f.body"] = 14 * scale;
        r["f.lg"] = 16 * scale;
        r["f.xl"] = 20 * scale;
        r["f.2xl"] = 24 * scale;
        r["f.display"] = 30 * scale;
        r["f.family"] = new FontFamily(OperatingSystem.IsWindows()
            ? "Segoe UI Variable Text, Segoe UI"
            : "fonts:Inter#Inter, $Default");
        r["f.mono"] = new FontFamily(OperatingSystem.IsWindows() ? "Cascadia Mono, Consolas" : "monospace");

        var d = t.DensityFactor;
        r["s.control"] = t.ControlHeight;
        r["s.row"] = t.RowHeight;
        r["s.focus"] = new Thickness(t.FocusWidth);
        r["p.card"] = new Thickness(Math.Round(20 * d));
        r["r.sm"] = new CornerRadius(6);
        r["r.md"] = new CornerRadius(10);
        r["r.lg"] = new CornerRadius(16);
        r["r.xl"] = new CornerRadius(28);
        r["r.full"] = new CornerRadius(999);
        r["d.fast"] = t.FastDuration;
        r["d.base"] = t.BaseDuration;

        _app.RequestedThemeVariant = Effective.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        if (_fluent is not null)
        {
            var variant = Effective.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            if (!_fluent.Palettes.TryGetValue(variant, out var palette))
            {
                palette = new ColorPaletteResources();
                _fluent.Palettes[variant] = palette;
            }

            palette.Accent = this["primary"];
            palette.RegionColor = this["surface"];
            palette.ErrorText = ToColor(t.Danger.Color);
            palette.BaseHigh = onSurface;
            palette.AltHigh = this["surface-container-lowest"];
            palette.ChromeMediumLow = this["surface-container-high"];
            palette.ChromeLow = this["surface-container"];
        }
    }

    private void Set(IResourceDictionary r, string role, Color color)
    {
        r["c." + role] = color;
        if (r.TryGetResource("b." + role, null, out var existing) && existing is SolidColorBrush brush)
        {
            brush.Transitions = Tokens.FastDuration > TimeSpan.Zero
                ? [new ColorTransition { Property = SolidColorBrush.ColorProperty, Duration = Tokens.FastDuration }]
                : null;
            brush.Color = color;
        }
        else
        {
            r["b." + role] = new SolidColorBrush(color);
        }
    }
}
