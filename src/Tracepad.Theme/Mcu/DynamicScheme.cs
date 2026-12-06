// Ported from Material Color Utilities (https://github.com/material-foundation/material-color-utilities)
// Copyright 2022 Google LLC. Licensed under the Apache License, Version 2.0.

namespace Tracepad.Theme.Mcu;

public enum Variant
{
    Monochrome,
    Neutral,
    TonalSpot,
    Vibrant,
    Expressive,
    Fidelity,
}

public sealed class DynamicScheme
{
    public DynamicScheme(Hct sourceColorHct, Variant variant, bool isDark, double contrastLevel)
    {
        SourceColorHct = sourceColorHct;
        Variant = variant;
        IsDark = isDark;
        ContrastLevel = contrastLevel;
        var hue = sourceColorHct.Hue;
        var chroma = sourceColorHct.Chroma;
        (PrimaryPalette, SecondaryPalette, TertiaryPalette, NeutralPalette, NeutralVariantPalette) = variant switch
        {
            Variant.Monochrome => (P(hue, 0), P(hue, 0), P(hue, 0), P(hue, 0), P(hue, 0)),
            Variant.Neutral => (P(hue, 12), P(hue, 8), P(hue, 16), P(hue, 2), P(hue, 2)),
            Variant.TonalSpot => (P(hue, 36), P(hue, 16), P(MathUtils.SanitizeDegreesDouble(hue + 60), 24), P(hue, 6), P(hue, 8)),
            Variant.Vibrant => (
                P(hue, 200),
                P(RotatedHue(sourceColorHct, [0, 41, 61, 101, 131, 181, 251, 301, 360], [18, 15, 10, 12, 15, 18, 15, 12, 12]), 24),
                P(RotatedHue(sourceColorHct, [0, 41, 61, 101, 131, 181, 251, 301, 360], [35, 30, 20, 25, 30, 35, 30, 25, 25]), 32),
                P(hue, 10),
                P(hue, 12)),
            Variant.Expressive => (
                P(MathUtils.SanitizeDegreesDouble(hue + 240), 40),
                P(RotatedHue(sourceColorHct, [0, 21, 51, 121, 151, 191, 271, 321, 360], [45, 95, 45, 20, 45, 90, 45, 45, 45]), 24),
                P(RotatedHue(sourceColorHct, [0, 21, 51, 121, 151, 191, 271, 321, 360], [120, 120, 20, 45, 20, 15, 20, 120, 120]), 32),
                P(MathUtils.SanitizeDegreesDouble(hue + 15), 8),
                P(MathUtils.SanitizeDegreesDouble(hue + 15), 12)),
            Variant.Fidelity => (
                P(hue, chroma),
                P(hue, Math.Max(chroma - 32.0, chroma * 0.5)),
                TonalPalette.FromHct(DislikeAnalyzer.FixIfDisliked(new TemperatureCache(sourceColorHct).Complement)),
                P(hue, chroma / 8.0),
                P(hue, chroma / 8.0 + 4.0)),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };
        ErrorPalette = P(25.0, 84.0);
    }

    public Hct SourceColorHct { get; }
    public Variant Variant { get; }
    public bool IsDark { get; }
    public double ContrastLevel { get; }
    public TonalPalette PrimaryPalette { get; }
    public TonalPalette SecondaryPalette { get; }
    public TonalPalette TertiaryPalette { get; }
    public TonalPalette NeutralPalette { get; }
    public TonalPalette NeutralVariantPalette { get; }
    public TonalPalette ErrorPalette { get; }

    public uint GetArgb(DynamicColor color) => color.GetArgb(this);

    private static TonalPalette P(double hue, double chroma) => TonalPalette.FromHueAndChroma(hue, chroma);

    private static double RotatedHue(Hct source, double[] breakpoints, double[] rotations)
    {
        var size = Math.Min(breakpoints.Length - 1, rotations.Length);
        var rotation = 0.0;
        var found = false;
        for (var i = 0; i < size; i++)
        {
            if (source.Hue >= breakpoints[i] && source.Hue < breakpoints[i + 1])
            {
                rotation = MathUtils.SanitizeDegreesDouble(rotations[i]);
                found = true;
                break;
            }
        }

        if (!found)
        {
            rotation = source.Hue;
        }

        return MathUtils.SanitizeDegreesDouble(source.Hue + rotation);
    }
}
