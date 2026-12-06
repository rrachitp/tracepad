// Ported from Material Color Utilities (https://github.com/material-foundation/material-color-utilities)
// Copyright 2021 Google LLC. Licensed under the Apache License, Version 2.0.

namespace Tracepad.Theme.Mcu;

public sealed class Hct
{
    private Hct(uint argb)
    {
        Argb = argb;
        var cam = Cam16.FromInt(argb);
        Hue = cam.Hue;
        Chroma = cam.Chroma;
        Tone = ColorUtils.LstarFromArgb(argb);
    }

    public uint Argb { get; }
    public double Hue { get; }
    public double Chroma { get; }
    public double Tone { get; }

    public static Hct From(double hue, double chroma, double tone) => new(HctSolver.SolveToInt(hue, chroma, tone));

    public static Hct FromInt(uint argb) => new(argb);

    public uint ToInt() => Argb;

    public static bool IsYellow(double hue) => hue is >= 105 and < 125;

    public override string ToString() => $"HCT({Hue:F0}, {Chroma:F0}, {Tone:F0})";
}

public sealed class TonalPalette
{
    private readonly Dictionary<double, uint> _cache = [];

    private TonalPalette(double hue, double chroma, Hct keyColor)
    {
        Hue = hue;
        Chroma = chroma;
        KeyColor = keyColor;
    }

    public double Hue { get; }
    public double Chroma { get; }
    public Hct KeyColor { get; }

    public static TonalPalette FromInt(uint argb) => FromHct(Hct.FromInt(argb));

    public static TonalPalette FromHct(Hct hct) => new(hct.Hue, hct.Chroma, hct);

    public static TonalPalette FromHueAndChroma(double hue, double chroma) =>
        new(hue, chroma, new KeyColorFinder(hue, chroma).Create());

    public uint Tone(double tone)
    {
        lock (_cache)
        {
            if (_cache.TryGetValue(tone, out var cached))
            {
                return cached;
            }
        }

        var argb = tone == 99 && Hct.IsYellow(Hue)
            ? AverageArgb(Tone(98), Tone(100))
            : Hct.From(Hue, Chroma, tone).ToInt();
        lock (_cache)
        {
            _cache[tone] = argb;
        }

        return argb;
    }

    public Hct GetHct(double tone) => Hct.FromInt(Tone(tone));

    private static uint AverageArgb(uint a, uint b)
    {
        var red = (int)MathUtils.JsRound((ColorUtils.RedFromArgb(a) + ColorUtils.RedFromArgb(b)) / 2.0);
        var green = (int)MathUtils.JsRound((ColorUtils.GreenFromArgb(a) + ColorUtils.GreenFromArgb(b)) / 2.0);
        var blue = (int)MathUtils.JsRound((ColorUtils.BlueFromArgb(a) + ColorUtils.BlueFromArgb(b)) / 2.0);
        return ColorUtils.ArgbFromRgb(red, green, blue);
    }

    private sealed class KeyColorFinder(double hue, double requestedChroma)
    {
        private const double MaxChromaValue = 200.0;
        private readonly Dictionary<int, double> _chromaCache = [];

        public Hct Create()
        {
            const int pivotTone = 50;
            const int toneStepSize = 1;
            const double epsilon = 0.01;
            var lowerTone = 0;
            var upperTone = 100;
            while (lowerTone < upperTone)
            {
                var midTone = (lowerTone + upperTone) / 2;
                var isAscending = MaxChroma(midTone) < MaxChroma(midTone + toneStepSize);
                var sufficientChroma = MaxChroma(midTone) >= requestedChroma - epsilon;
                if (sufficientChroma)
                {
                    if (Math.Abs(lowerTone - pivotTone) < Math.Abs(upperTone - pivotTone))
                    {
                        upperTone = midTone;
                    }
                    else
                    {
                        if (lowerTone == midTone)
                        {
                            return Hct.From(hue, requestedChroma, lowerTone);
                        }

                        lowerTone = midTone;
                    }
                }
                else if (isAscending)
                {
                    lowerTone = midTone + toneStepSize;
                }
                else
                {
                    upperTone = midTone;
                }
            }

            return Hct.From(hue, requestedChroma, lowerTone);
        }

        private double MaxChroma(int tone)
        {
            if (_chromaCache.TryGetValue(tone, out var cached))
            {
                return cached;
            }

            var chroma = Hct.From(hue, MaxChromaValue, tone).Chroma;
            _chromaCache[tone] = chroma;
            return chroma;
        }
    }
}

public static class Contrast
{
    public static double RatioOfTones(double toneA, double toneB) =>
        RatioOfYs(ColorUtils.YFromLstar(MathUtils.ClampDouble(0.0, 100.0, toneA)),
            ColorUtils.YFromLstar(MathUtils.ClampDouble(0.0, 100.0, toneB)));

    public static double RatioOfYs(double y1, double y2)
    {
        var lighter = y1 > y2 ? y1 : y2;
        var darker = lighter == y2 ? y1 : y2;
        return (lighter + 5.0) / (darker + 5.0);
    }

    public static double Lighter(double tone, double ratio)
    {
        if (tone is < 0.0 or > 100.0)
        {
            return -1.0;
        }

        var darkY = ColorUtils.YFromLstar(tone);
        var lightY = ratio * (darkY + 5.0) - 5.0;
        var realContrast = RatioOfYs(lightY, darkY);
        var delta = Math.Abs(realContrast - ratio);
        if (realContrast < ratio && delta > 0.04)
        {
            return -1;
        }

        var value = ColorUtils.LstarFromY(lightY) + 0.4;
        return value is < 0 or > 100 ? -1 : value;
    }

    public static double Darker(double tone, double ratio)
    {
        if (tone is < 0.0 or > 100.0)
        {
            return -1.0;
        }

        var lightY = ColorUtils.YFromLstar(tone);
        var darkY = (lightY + 5.0) / ratio - 5.0;
        var realContrast = RatioOfYs(lightY, darkY);
        var delta = Math.Abs(realContrast - ratio);
        if (realContrast < ratio && delta > 0.04)
        {
            return -1;
        }

        var value = ColorUtils.LstarFromY(darkY) - 0.4;
        return value is < 0 or > 100 ? -1 : value;
    }

    public static double LighterUnsafe(double tone, double ratio)
    {
        var safe = Lighter(tone, ratio);
        return safe < 0.0 ? 100.0 : safe;
    }

    public static double DarkerUnsafe(double tone, double ratio)
    {
        var safe = Darker(tone, ratio);
        return safe < 0.0 ? 0.0 : safe;
    }

    public static double RatioOfArgb(uint a, uint b) =>
        RatioOfYs(ColorUtils.XyzFromArgb(a)[1], ColorUtils.XyzFromArgb(b)[1]);
}

public static class DislikeAnalyzer
{
    public static bool IsDisliked(Hct hct)
    {
        var huePasses = MathUtils.JsRound(hct.Hue) is >= 90.0 and <= 111.0;
        var chromaPasses = MathUtils.JsRound(hct.Chroma) > 16.0;
        var tonePasses = MathUtils.JsRound(hct.Tone) < 65.0;
        return huePasses && chromaPasses && tonePasses;
    }

    public static Hct FixIfDisliked(Hct hct) => IsDisliked(hct) ? Hct.From(hct.Hue, hct.Chroma, 70.0) : hct;
}

public static class Blend
{
    public static uint Harmonize(uint designColor, uint sourceColor)
    {
        var from = Hct.FromInt(designColor);
        var to = Hct.FromInt(sourceColor);
        var rotation = Math.Min(MathUtils.DifferenceDegrees(from.Hue, to.Hue) * 0.5, 15.0);
        var hue = MathUtils.SanitizeDegreesDouble(from.Hue + rotation * MathUtils.RotationDirection(from.Hue, to.Hue));
        return Hct.From(hue, from.Chroma, from.Tone).ToInt();
    }
}
