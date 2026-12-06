// Ported from Material Color Utilities (https://github.com/material-foundation/material-color-utilities)
// Copyright 2021 Google LLC. Licensed under the Apache License, Version 2.0.

namespace Tracepad.Theme.Mcu;

public sealed class TemperatureCache(Hct input)
{
    private List<Hct>? _hctsByHue;
    private List<Hct>? _hctsByTemp;
    private Dictionary<Hct, double>? _tempsByHct;
    private double _inputRelativeTemperature = -1.0;
    private Hct? _complement;

    private List<Hct> HctsByHue
    {
        get
        {
            if (_hctsByHue is not null)
            {
                return _hctsByHue;
            }

            var list = new List<Hct>(361);
            for (var hue = 0.0; hue <= 360.0; hue += 1.0)
            {
                list.Add(Hct.From(hue, input.Chroma, input.Tone));
            }

            _hctsByHue = list;
            return list;
        }
    }

    private Dictionary<Hct, double> TempsByHct
    {
        get
        {
            if (_tempsByHct is not null)
            {
                return _tempsByHct;
            }

            var map = new Dictionary<Hct, double>(ReferenceEqualityComparer.Instance);
            foreach (var e in HctsByHue.Append(input))
            {
                map[e] = RawTemperature(e);
            }

            _tempsByHct = map;
            return map;
        }
    }

    private List<Hct> HctsByTemp
    {
        get
        {
            if (_hctsByTemp is not null)
            {
                return _hctsByTemp;
            }

            var temps = TempsByHct;
            _hctsByTemp = [.. HctsByHue.Append(input).OrderBy(h => temps[h])];
            return _hctsByTemp;
        }
    }

    private Hct Warmest => HctsByTemp[^1];

    private Hct Coldest => HctsByTemp[0];

    public Hct Complement
    {
        get
        {
            if (_complement is not null)
            {
                return _complement;
            }

            var coldestHue = Coldest.Hue;
            var coldestTemp = TempsByHct[Coldest];
            var warmestHue = Warmest.Hue;
            var warmestTemp = TempsByHct[Warmest];
            var range = warmestTemp - coldestTemp;
            var startIsColdestToWarmest = IsBetween(input.Hue, coldestHue, warmestHue);
            var startHue = startIsColdestToWarmest ? warmestHue : coldestHue;
            var endHue = startIsColdestToWarmest ? coldestHue : warmestHue;
            var smallestError = 1000.0;
            var answer = HctsByHue[(int)MathUtils.JsRound(input.Hue)];
            var complementRelativeTemp = 1.0 - InputRelativeTemperature;
            for (var addend = 0.0; addend <= 360.0; addend += 1.0)
            {
                var hue = MathUtils.SanitizeDegreesDouble(startHue + addend);
                if (!IsBetween(hue, startHue, endHue))
                {
                    continue;
                }

                var possible = HctsByHue[(int)MathUtils.JsRound(hue)];
                var relativeTemp = (TempsByHct[possible] - coldestTemp) / range;
                var error = Math.Abs(complementRelativeTemp - relativeTemp);
                if (error < smallestError)
                {
                    smallestError = error;
                    answer = possible;
                }
            }

            _complement = answer;
            return answer;
        }
    }

    private double InputRelativeTemperature
    {
        get
        {
            if (_inputRelativeTemperature >= 0.0)
            {
                return _inputRelativeTemperature;
            }

            _inputRelativeTemperature = RelativeTemperature(input);
            return _inputRelativeTemperature;
        }
    }

    private double RelativeTemperature(Hct hct)
    {
        var range = TempsByHct[Warmest] - TempsByHct[Coldest];
        var diff = TempsByHct[hct] - TempsByHct[Coldest];
        return range == 0.0 ? 0.5 : diff / range;
    }

    private static bool IsBetween(double angle, double a, double b) =>
        a < b ? a <= angle && angle <= b : a <= angle || angle <= b;

    public static double RawTemperature(Hct color)
    {
        var lab = ColorUtils.LabFromArgb(color.ToInt());
        var hue = MathUtils.SanitizeDegreesDouble(Math.Atan2(lab[2], lab[1]) * 180.0 / Math.PI);
        var chroma = Math.Sqrt(lab[1] * lab[1] + lab[2] * lab[2]);
        return -0.5 + 0.02 * Math.Pow(chroma, 1.07) * Math.Cos(MathUtils.SanitizeDegreesDouble(hue - 50.0) * Math.PI / 180.0);
    }
}
