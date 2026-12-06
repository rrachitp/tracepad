// Ported from Material Color Utilities (https://github.com/material-foundation/material-color-utilities)
// Copyright 2022 Google LLC. Licensed under the Apache License, Version 2.0.

namespace Tracepad.Theme.Mcu;

public sealed class ContrastCurve(double low, double normal, double medium, double high)
{
    public double Get(double contrastLevel) => contrastLevel switch
    {
        <= -1.0 => low,
        < 0.0 => MathUtils.Lerp(low, normal, contrastLevel + 1),
        < 0.5 => MathUtils.Lerp(normal, medium, contrastLevel / 0.5),
        < 1.0 => MathUtils.Lerp(medium, high, (contrastLevel - 0.5) / 0.5),
        _ => high,
    };
}

public enum TonePolarity
{
    Darker,
    Lighter,
    Nearer,
    Farther,
}

public sealed record ToneDeltaPair(DynamicColor RoleA, DynamicColor RoleB, double Delta, TonePolarity Polarity, bool StayTogether);

public sealed class DynamicColor
{
    public DynamicColor(
        string name,
        Func<DynamicScheme, TonalPalette> palette,
        Func<DynamicScheme, double> tone,
        bool isBackground = false,
        Func<DynamicScheme, DynamicColor>? background = null,
        Func<DynamicScheme, DynamicColor>? secondBackground = null,
        ContrastCurve? contrastCurve = null,
        Func<DynamicScheme, ToneDeltaPair>? toneDeltaPair = null)
    {
        if (background is null && (secondBackground is not null || contrastCurve is not null))
        {
            throw new ArgumentException($"Color {name} needs a background for its contrast settings.");
        }

        if (background is not null && contrastCurve is null)
        {
            throw new ArgumentException($"Color {name} has a background but no contrast curve.");
        }

        Name = name;
        Palette = palette;
        Tone = tone;
        IsBackground = isBackground;
        Background = background;
        SecondBackground = secondBackground;
        ContrastCurve = contrastCurve;
        ToneDeltaPair = toneDeltaPair;
    }

    public string Name { get; }
    public Func<DynamicScheme, TonalPalette> Palette { get; }
    public Func<DynamicScheme, double> Tone { get; }
    public bool IsBackground { get; }
    public Func<DynamicScheme, DynamicColor>? Background { get; }
    public Func<DynamicScheme, DynamicColor>? SecondBackground { get; }
    public ContrastCurve? ContrastCurve { get; }
    public Func<DynamicScheme, ToneDeltaPair>? ToneDeltaPair { get; }

    public uint GetArgb(DynamicScheme scheme) => GetHct(scheme).ToInt();

    public Hct GetHct(DynamicScheme scheme) => Palette(scheme).GetHct(GetTone(scheme));

    public double GetTone(DynamicScheme scheme)
    {
        var decreasingContrast = scheme.ContrastLevel < 0;
        if (ToneDeltaPair is not null)
        {
            var pair = ToneDeltaPair(scheme);
            var aIsNearer = pair.Polarity == TonePolarity.Nearer
                || (pair.Polarity == TonePolarity.Lighter && !scheme.IsDark)
                || (pair.Polarity == TonePolarity.Darker && scheme.IsDark);
            var nearer = aIsNearer ? pair.RoleA : pair.RoleB;
            var farther = aIsNearer ? pair.RoleB : pair.RoleA;
            var amNearer = Name == nearer.Name;
            var expansionDir = scheme.IsDark ? 1 : -1;
            var delta = pair.Delta;
            var nTone = nearer.Tone(scheme);
            var fTone = farther.Tone(scheme);
            if (Background is not null && nearer.ContrastCurve is not null && farther.ContrastCurve is not null)
            {
                var bgTone = Background(scheme).GetTone(scheme);
                var nContrast = nearer.ContrastCurve.Get(scheme.ContrastLevel);
                var fContrast = farther.ContrastCurve.Get(scheme.ContrastLevel);
                if (Contrast.RatioOfTones(bgTone, nTone) < nContrast)
                {
                    nTone = ForegroundTone(bgTone, nContrast);
                }

                if (Contrast.RatioOfTones(bgTone, fTone) < fContrast)
                {
                    fTone = ForegroundTone(bgTone, fContrast);
                }

                if (decreasingContrast)
                {
                    nTone = ForegroundTone(bgTone, nContrast);
                    fTone = ForegroundTone(bgTone, fContrast);
                }
            }

            if ((fTone - nTone) * expansionDir < delta)
            {
                fTone = MathUtils.ClampDouble(0, 100, nTone + delta * expansionDir);
                if ((fTone - nTone) * expansionDir < delta)
                {
                    nTone = MathUtils.ClampDouble(0, 100, fTone - delta * expansionDir);
                }
            }

            if (nTone is >= 50 and < 60)
            {
                (nTone, fTone) = expansionDir > 0
                    ? (60, Math.Max(fTone, 60 + delta * expansionDir))
                    : (49, Math.Min(fTone, 49 + delta * expansionDir));
            }
            else if (fTone is >= 50 and < 60)
            {
                if (pair.StayTogether)
                {
                    (nTone, fTone) = expansionDir > 0
                        ? (60, Math.Max(fTone, 60 + delta * expansionDir))
                        : (49, Math.Min(fTone, 49 + delta * expansionDir));
                }
                else
                {
                    fTone = expansionDir > 0 ? 60 : 49;
                }
            }

            return amNearer ? nTone : fTone;
        }

        var answer = Tone(scheme);
        if (Background is null || ContrastCurve is null)
        {
            return answer;
        }

        var backgroundTone = Background(scheme).GetTone(scheme);
        var desiredRatio = ContrastCurve.Get(scheme.ContrastLevel);
        if (Contrast.RatioOfTones(backgroundTone, answer) < desiredRatio)
        {
            answer = ForegroundTone(backgroundTone, desiredRatio);
        }

        if (decreasingContrast)
        {
            answer = ForegroundTone(backgroundTone, desiredRatio);
        }

        if (IsBackground && answer is >= 50 and < 60)
        {
            answer = Contrast.RatioOfTones(49, backgroundTone) >= desiredRatio ? 49 : 60;
        }

        if (SecondBackground is null)
        {
            return answer;
        }

        var bgTone1 = Background(scheme).GetTone(scheme);
        var bgTone2 = SecondBackground(scheme).GetTone(scheme);
        var upper = Math.Max(bgTone1, bgTone2);
        var lower = Math.Min(bgTone1, bgTone2);
        if (Contrast.RatioOfTones(upper, answer) >= desiredRatio && Contrast.RatioOfTones(lower, answer) >= desiredRatio)
        {
            return answer;
        }

        var lightOption = Contrast.Lighter(upper, desiredRatio);
        var darkOption = Contrast.Darker(lower, desiredRatio);
        var available = 0;
        var only = 0.0;
        if (lightOption != -1)
        {
            available++;
            only = lightOption;
        }

        if (darkOption != -1)
        {
            available++;
            only = darkOption;
        }

        if (TonePrefersLightForeground(bgTone1) || TonePrefersLightForeground(bgTone2))
        {
            return lightOption < 0 ? 100 : lightOption;
        }

        if (available == 1)
        {
            return only;
        }

        return darkOption < 0 ? 0 : darkOption;
    }

    public static double ForegroundTone(double bgTone, double ratio)
    {
        var lighterTone = Contrast.LighterUnsafe(bgTone, ratio);
        var darkerTone = Contrast.DarkerUnsafe(bgTone, ratio);
        var lighterRatio = Contrast.RatioOfTones(lighterTone, bgTone);
        var darkerRatio = Contrast.RatioOfTones(darkerTone, bgTone);
        if (TonePrefersLightForeground(bgTone))
        {
            var negligible = Math.Abs(lighterRatio - darkerRatio) < 0.1 && lighterRatio < ratio && darkerRatio < ratio;
            return lighterRatio >= ratio || lighterRatio >= darkerRatio || negligible ? lighterTone : darkerTone;
        }

        return darkerRatio >= ratio || darkerRatio >= lighterRatio ? darkerTone : lighterTone;
    }

    public static bool TonePrefersLightForeground(double tone) => MathUtils.JsRound(tone) < 60.0;

    public override string ToString() => Name;
}
