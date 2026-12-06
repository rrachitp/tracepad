// Ported from Material Color Utilities (https://github.com/material-foundation/material-color-utilities)
// Copyright 2022 Google LLC. Licensed under the Apache License, Version 2.0.

namespace Tracepad.Theme.Mcu;

public static class MaterialDynamicColors
{
    private static bool IsFidelity(DynamicScheme s) => s.Variant == Variant.Fidelity;

    private static bool IsMonochrome(DynamicScheme s) => s.Variant == Variant.Monochrome;

    private static DynamicColor HighestSurface(DynamicScheme s) => s.IsDark ? SurfaceBright : SurfaceDim;

    private static double FindDesiredChromaByTone(double hue, double chroma, double tone, bool byDecreasingTone)
    {
        var answer = tone;
        var closest = Hct.From(hue, chroma, tone);
        if (closest.Chroma < chroma)
        {
            var chromaPeak = closest.Chroma;
            while (closest.Chroma < chroma)
            {
                answer += byDecreasingTone ? -1.0 : 1.0;
                var potential = Hct.From(hue, chroma, answer);
                if (chromaPeak > potential.Chroma || Math.Abs(potential.Chroma - chroma) < 0.4)
                {
                    break;
                }

                if (Math.Abs(potential.Chroma - chroma) < Math.Abs(closest.Chroma - chroma))
                {
                    closest = potential;
                }

                chromaPeak = Math.Max(chromaPeak, potential.Chroma);
            }
        }

        return answer;
    }

    public static DynamicColor Background => field ??= new("background", s => s.NeutralPalette, s => s.IsDark ? 6 : 98, isBackground: true);

    public static DynamicColor OnBackground => field ??= new("on_background", s => s.NeutralPalette, s => s.IsDark ? 90 : 10,
        background: _ => Background, contrastCurve: new ContrastCurve(3, 3, 4.5, 7));

    public static DynamicColor Surface => field ??= new("surface", s => s.NeutralPalette, s => s.IsDark ? 6 : 98, isBackground: true);

    public static DynamicColor SurfaceDim => field ??= new("surface_dim", s => s.NeutralPalette,
        s => s.IsDark ? 6 : new ContrastCurve(87, 87, 80, 75).Get(s.ContrastLevel), isBackground: true);

    public static DynamicColor SurfaceBright => field ??= new("surface_bright", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(24, 24, 29, 34).Get(s.ContrastLevel) : 98, isBackground: true);

    public static DynamicColor SurfaceContainerLowest => field ??= new("surface_container_lowest", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(4, 4, 2, 0).Get(s.ContrastLevel) : 100, isBackground: true);

    public static DynamicColor SurfaceContainerLow => field ??= new("surface_container_low", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(10, 10, 11, 12).Get(s.ContrastLevel) : new ContrastCurve(96, 96, 96, 95).Get(s.ContrastLevel),
        isBackground: true);

    public static DynamicColor SurfaceContainer => field ??= new("surface_container", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(12, 12, 16, 20).Get(s.ContrastLevel) : new ContrastCurve(94, 94, 92, 90).Get(s.ContrastLevel),
        isBackground: true);

    public static DynamicColor SurfaceContainerHigh => field ??= new("surface_container_high", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(17, 17, 21, 25).Get(s.ContrastLevel) : new ContrastCurve(92, 92, 88, 85).Get(s.ContrastLevel),
        isBackground: true);

    public static DynamicColor SurfaceContainerHighest => field ??= new("surface_container_highest", s => s.NeutralPalette,
        s => s.IsDark ? new ContrastCurve(22, 22, 26, 30).Get(s.ContrastLevel) : new ContrastCurve(90, 90, 84, 80).Get(s.ContrastLevel),
        isBackground: true);

    public static DynamicColor OnSurface => field ??= new("on_surface", s => s.NeutralPalette, s => s.IsDark ? 90 : 10,
        background: HighestSurface, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor SurfaceVariant => field ??= new("surface_variant", s => s.NeutralVariantPalette, s => s.IsDark ? 30 : 90,
        isBackground: true);

    public static DynamicColor OnSurfaceVariant => field ??= new("on_surface_variant", s => s.NeutralVariantPalette,
        s => s.IsDark ? 80 : 30, background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static DynamicColor InverseSurface => field ??= new("inverse_surface", s => s.NeutralPalette, s => s.IsDark ? 90 : 20,
        isBackground: true);

    public static DynamicColor InverseOnSurface => field ??= new("inverse_on_surface", s => s.NeutralPalette, s => s.IsDark ? 20 : 95,
        background: _ => InverseSurface, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor Outline => field ??= new("outline", s => s.NeutralVariantPalette, s => s.IsDark ? 60 : 50,
        background: HighestSurface, contrastCurve: new ContrastCurve(1.5, 3, 4.5, 7));

    public static DynamicColor OutlineVariant => field ??= new("outline_variant", s => s.NeutralVariantPalette, s => s.IsDark ? 30 : 80,
        background: HighestSurface, contrastCurve: new ContrastCurve(1, 1, 3, 4.5));

    public static DynamicColor Shadow => field ??= new("shadow", s => s.NeutralPalette, _ => 0);

    public static DynamicColor Scrim => field ??= new("scrim", s => s.NeutralPalette, _ => 0);

    public static DynamicColor SurfaceTint => field ??= new("surface_tint", s => s.PrimaryPalette, s => s.IsDark ? 80 : 40, isBackground: true);

    public static DynamicColor Primary => field ??= new("primary", s => s.PrimaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 100 : 0) : (s.IsDark ? 80 : 40), isBackground: true,
        background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 7),
        toneDeltaPair: _ => new ToneDeltaPair(PrimaryContainer, Primary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnPrimary => field ??= new("on_primary", s => s.PrimaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 10 : 90) : (s.IsDark ? 20 : 100),
        background: _ => Primary, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor PrimaryContainer => field ??= new("primary_container", s => s.PrimaryPalette,
        s => IsFidelity(s) ? s.SourceColorHct.Tone : IsMonochrome(s) ? (s.IsDark ? 85 : 25) : (s.IsDark ? 30 : 90),
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(1, 1, 3, 4.5),
        toneDeltaPair: _ => new ToneDeltaPair(PrimaryContainer, Primary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnPrimaryContainer => field ??= new("on_primary_container", s => s.PrimaryPalette,
        s => IsFidelity(s) ? DynamicColor.ForegroundTone(PrimaryContainer.Tone(s), 4.5)
            : IsMonochrome(s) ? (s.IsDark ? 0 : 100) : (s.IsDark ? 90 : 30),
        background: _ => PrimaryContainer, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static DynamicColor InversePrimary => field ??= new("inverse_primary", s => s.PrimaryPalette, s => s.IsDark ? 40 : 80,
        background: _ => InverseSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 7));

    public static DynamicColor Secondary => field ??= new("secondary", s => s.SecondaryPalette, s => s.IsDark ? 80 : 40,
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 7),
        toneDeltaPair: _ => new ToneDeltaPair(SecondaryContainer, Secondary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnSecondary => field ??= new("on_secondary", s => s.SecondaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 10 : 100) : (s.IsDark ? 20 : 100),
        background: _ => Secondary, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor SecondaryContainer => field ??= new("secondary_container", s => s.SecondaryPalette,
        s =>
        {
            var initial = s.IsDark ? 30.0 : 90.0;
            if (IsMonochrome(s))
            {
                return s.IsDark ? 30 : 85;
            }

            return !IsFidelity(s)
                ? initial
                : FindDesiredChromaByTone(s.SecondaryPalette.Hue, s.SecondaryPalette.Chroma, initial, !s.IsDark);
        },
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(1, 1, 3, 4.5),
        toneDeltaPair: _ => new ToneDeltaPair(SecondaryContainer, Secondary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnSecondaryContainer => field ??= new("on_secondary_container", s => s.SecondaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 90 : 10)
            : !IsFidelity(s) ? (s.IsDark ? 90 : 30) : DynamicColor.ForegroundTone(SecondaryContainer.Tone(s), 4.5),
        background: _ => SecondaryContainer, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static DynamicColor Tertiary => field ??= new("tertiary", s => s.TertiaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 90 : 25) : (s.IsDark ? 80 : 40),
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 7),
        toneDeltaPair: _ => new ToneDeltaPair(TertiaryContainer, Tertiary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnTertiary => field ??= new("on_tertiary", s => s.TertiaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 10 : 90) : (s.IsDark ? 20 : 100),
        background: _ => Tertiary, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor TertiaryContainer => field ??= new("tertiary_container", s => s.TertiaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 60 : 49)
            : !IsFidelity(s) ? (s.IsDark ? 30 : 90)
            : DislikeAnalyzer.FixIfDisliked(s.TertiaryPalette.GetHct(s.SourceColorHct.Tone)).Tone,
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(1, 1, 3, 4.5),
        toneDeltaPair: _ => new ToneDeltaPair(TertiaryContainer, Tertiary, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnTertiaryContainer => field ??= new("on_tertiary_container", s => s.TertiaryPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 0 : 100)
            : !IsFidelity(s) ? (s.IsDark ? 90 : 30) : DynamicColor.ForegroundTone(TertiaryContainer.Tone(s), 4.5),
        background: _ => TertiaryContainer, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static DynamicColor Error => field ??= new("error", s => s.ErrorPalette, s => s.IsDark ? 80 : 40,
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(3, 4.5, 7, 7),
        toneDeltaPair: _ => new ToneDeltaPair(ErrorContainer, Error, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnError => field ??= new("on_error", s => s.ErrorPalette, s => s.IsDark ? 20 : 100,
        background: _ => Error, contrastCurve: new ContrastCurve(4.5, 7, 11, 21));

    public static DynamicColor ErrorContainer => field ??= new("error_container", s => s.ErrorPalette, s => s.IsDark ? 30 : 90,
        isBackground: true, background: HighestSurface, contrastCurve: new ContrastCurve(1, 1, 3, 4.5),
        toneDeltaPair: _ => new ToneDeltaPair(ErrorContainer, Error, 10, TonePolarity.Nearer, false));

    public static DynamicColor OnErrorContainer => field ??= new("on_error_container", s => s.ErrorPalette,
        s => IsMonochrome(s) ? (s.IsDark ? 90 : 10) : (s.IsDark ? 90 : 30),
        background: _ => ErrorContainer, contrastCurve: new ContrastCurve(3, 4.5, 7, 11));

    public static IReadOnlyList<DynamicColor> All => field ??=
    [
        Background, OnBackground, Surface, SurfaceDim, SurfaceBright, SurfaceContainerLowest, SurfaceContainerLow,
        SurfaceContainer, SurfaceContainerHigh, SurfaceContainerHighest, OnSurface, SurfaceVariant, OnSurfaceVariant,
        InverseSurface, InverseOnSurface, Outline, OutlineVariant, Shadow, Scrim, SurfaceTint, Primary, OnPrimary,
        PrimaryContainer, OnPrimaryContainer, InversePrimary, Secondary, OnSecondary, SecondaryContainer,
        OnSecondaryContainer, Tertiary, OnTertiary, TertiaryContainer, OnTertiaryContainer, Error, OnError,
        ErrorContainer, OnErrorContainer,
    ];
}
