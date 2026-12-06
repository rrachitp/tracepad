using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Tracepad.App.Kit;

public sealed record ChartSeries(string Label, string ColorKey, double[] Values);

public sealed record ChartBand(int From, int To, string ColorKey);

public class LineChart : Control
{
    private static readonly Typeface Face = new(FontFamily.Default);
    private IReadOnlyList<ChartSeries> _series = [];
    private IReadOnlyList<ChartBand> _bands = [];
    private Point? _hover;

    public LineChart()
    {
        ClipToBounds = true;
        MinHeight = 120;
        Focusable = false;
    }

    public double? FixedMax { get; set; }

    public int Capacity { get; set; } = 120;

    public Func<double, string> Format { get; set; } = v => v.ToString("0", CultureInfo.InvariantCulture);

    public Func<int, string>? TimeLabel { get; set; }

    public bool ShowArea { get; set; } = true;

    public bool ShowAxis { get; set; } = true;

    public void SetData(IReadOnlyList<ChartSeries> series, IReadOnlyList<ChartBand>? bands = null)
    {
        _series = series;
        _bands = bands ?? [];
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _hover = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = null;
        InvalidateVisual();
    }

    private Color C(string key, Color fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is Color c ? c : fallback;

    private double FontSize(string key, double fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is double d ? d : fallback;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = Bounds;
        if (bounds.Width < 40 || bounds.Height < 40)
        {
            return;
        }

        var outline = C("c.outline-variant", Colors.Gray);
        var muted = C("c.on-surface-variant", Colors.Gray);
        var small = FontSize("f.xs", 12);
        var max = FixedMax ?? NiceMax(_series.SelectMany(s => s.Values).DefaultIfEmpty(0).Max());
        var axisWidth = ShowAxis ? Math.Max(36, Enumerable.Range(0, 5).Max(i => Text(Format(max * i / 4), small, muted).Width) + 14) : 0;
        var plot = new Rect(axisWidth, 6, bounds.Width - axisWidth - 2, bounds.Height - (TimeLabel is null ? 8 : 26));
        var gridPen = new Pen(new SolidColorBrush(outline, 0.7), 1, DashStyle.Dash);
        for (var i = 0; i <= 4; i++)
        {
            var y = Math.Round(plot.Bottom - plot.Height * i / 4) + 0.5;
            context.DrawLine(i == 0 ? new Pen(new SolidColorBrush(outline), 1) : gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            if (ShowAxis)
            {
                var label = Text(Format(max * i / 4), small, muted);
                context.DrawText(label, new Point(axisWidth - 8 - label.Width, y - label.Height / 2));
            }
        }

        var step = plot.Width / Math.Max(1, Capacity - 1);
        double X(int index, int count) => plot.Right - (count - 1 - index) * step;
        double Y(double v) => plot.Bottom - Math.Clamp(v / max, 0, 1) * plot.Height;

        var count = _series.Count == 0 ? 0 : _series.Max(s => s.Values.Length);
        foreach (var band in _bands)
        {
            var x1 = Math.Max(plot.Left, X(band.From, count) - step / 2);
            var x2 = Math.Min(plot.Right, X(band.To, count) + step / 2);
            if (x2 > x1)
            {
                context.FillRectangle(new SolidColorBrush(C(band.ColorKey, Colors.Orange), 0.16), new Rect(x1, plot.Top, x2 - x1, plot.Height));
            }
        }

        if (TimeLabel is not null && count > 1)
        {
            foreach (var idx in new[] { Math.Max(0, count - Capacity), count - 1 })
            {
                var label = Text(TimeLabel(idx), small, muted);
                var x = Math.Clamp(X(idx, count) - label.Width / 2, plot.Left, plot.Right - label.Width);
                context.DrawText(label, new Point(x, plot.Bottom + 6));
            }
        }

        using (context.PushClip(plot.Inflate(new Thickness(0, 2, 0, 0))))
        {
            for (var si = _series.Count - 1; si >= 0; si--)
            {
                var s = _series[si];
                var values = s.Values;
                var start = Math.Max(0, values.Length - Capacity);
                if (values.Length - start < 2)
                {
                    continue;
                }

                var color = C(s.ColorKey, Colors.DodgerBlue);
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(new Point(X(start, values.Length), Y(values[start])), false);
                    for (var i = start + 1; i < values.Length; i++)
                    {
                        g.LineTo(new Point(X(i, values.Length), Y(values[i])));
                    }

                    g.EndFigure(false);
                }

                if (ShowArea && si == 0)
                {
                    var area = new StreamGeometry();
                    using (var g = area.Open())
                    {
                        g.BeginFigure(new Point(X(start, values.Length), plot.Bottom), true);
                        for (var i = start; i < values.Length; i++)
                        {
                            g.LineTo(new Point(X(i, values.Length), Y(values[i])));
                        }

                        g.LineTo(new Point(X(values.Length - 1, values.Length), plot.Bottom));
                        g.EndFigure(true);
                    }

                    context.DrawGeometry(new SolidColorBrush(color, 0.14), null, area);
                }

                context.DrawGeometry(null, new Pen(new SolidColorBrush(color), 2, lineJoin: PenLineJoin.Round, lineCap: PenLineCap.Round), line);
            }
        }

        if (_hover is { } hover && plot.Contains(hover) && count > 1)
        {
            DrawHover(context, plot, hover, count, step, Y, small);
        }
    }

    private void DrawHover(DrawingContext context, Rect plot, Point hover, int count, double step, Func<double, double> y, double small)
    {
        var fromRight = (int)Math.Round((plot.Right - hover.X) / step);
        var index = count - 1 - fromRight;
        if (index < 0 || index < count - Capacity)
        {
            return;
        }

        var x = plot.Right - fromRight * step;
        var onSurface = C("c.on-surface", Colors.Black);
        context.DrawLine(new Pen(new SolidColorBrush(onSurface, 0.5), 1), new Point(x, plot.Top), new Point(x, plot.Bottom));
        var lines = new List<(string Text, Color Color)>();
        if (TimeLabel is not null)
        {
            lines.Add((TimeLabel(index), C("c.inverse-on-surface", Colors.White)));
        }

        foreach (var s in _series)
        {
            var offset = s.Values.Length - count;
            var i = index + offset;
            if (i < 0 || i >= s.Values.Length)
            {
                continue;
            }

            var color = C(s.ColorKey, Colors.DodgerBlue);
            context.DrawEllipse(new SolidColorBrush(color), new Pen(new SolidColorBrush(C("c.surface", Colors.White)), 2), new Point(x, y(s.Values[i])), 4.5, 4.5);
            lines.Add(($"{s.Label}  {Format(s.Values[i])}", C("c.inverse-on-surface", Colors.White)));
        }

        var texts = lines.Select(l => Text(l.Text, small + 1, l.Color)).ToList();
        var width = texts.Max(t => t.Width) + 20;
        var height = texts.Sum(t => t.Height + 2) + 14;
        var boxX = x + 12 + width > plot.Right ? x - 12 - width : x + 12;
        var box = new Rect(boxX, plot.Top + 4, width, height);
        context.DrawRectangle(new SolidColorBrush(C("c.inverse-surface", Colors.Black)), null, box, 8, 8);
        var ty = box.Top + 7;
        foreach (var t in texts)
        {
            context.DrawText(t, new Point(box.Left + 10, ty));
            ty += t.Height + 2;
        }
    }

    private static FormattedText Text(string text, double size, Color color) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, new SolidColorBrush(color));

    public static double NiceMax(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            return 1;
        }

        var exponent = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var m in new[] { 1, 2, 2.5, 5, 10 })
        {
            if (value <= m * exponent)
            {
                return m * exponent;
            }
        }

        return 10 * exponent;
    }
}

public sealed class Sparkline : Control
{
    private double[] _values = [];

    public Sparkline()
    {
        Height = 36;
        IsHitTestVisible = false;
    }

    public string ColorKey { get; set; } = "c.primary";

    public double? FixedMax { get; set; }

    public int Capacity { get; set; } = 60;

    public void SetValues(double[] values)
    {
        _values = values;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var values = _values.Length > Capacity ? _values[^Capacity..] : _values;
        if (values.Length < 2 || Bounds.Width < 4)
        {
            return;
        }

        var color = this.TryFindResource(ColorKey, ActualThemeVariant, out var v) && v is Color c ? c : Colors.DodgerBlue;
        var max = FixedMax ?? LineChart.NiceMax(values.Max());
        var step = Bounds.Width / (Capacity - 1);
        var h = Bounds.Height - 2;
        Point P(int i) => new(Bounds.Width - (values.Length - 1 - i) * step, 1 + h - Math.Clamp(values[i] / max, 0, 1) * h);
        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(P(0), false);
            for (var i = 1; i < values.Length; i++)
            {
                g.LineTo(P(i));
            }

            g.EndFigure(false);
        }

        using (var g = area.Open())
        {
            g.BeginFigure(new Point(P(0).X, Bounds.Height), true);
            for (var i = 0; i < values.Length; i++)
            {
                g.LineTo(P(i));
            }

            g.LineTo(new Point(Bounds.Width, Bounds.Height));
            g.EndFigure(true);
        }

        context.DrawGeometry(new SolidColorBrush(color, 0.16), null, area);
        context.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.75, lineJoin: PenLineJoin.Round), line);
    }
}

public sealed class UsageBar : Control
{
    private double _fraction;

    public UsageBar()
    {
        Height = 6;
        IsHitTestVisible = false;
    }

    public string ColorKey { get; set; } = "c.primary";

    public double Fraction
    {
        get => _fraction;
        set
        {
            _fraction = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        var track = this.TryFindResource("c.surface-container-highest", ActualThemeVariant, out var t) && t is Color tc ? tc : Colors.LightGray;
        var fill = this.TryFindResource(ColorKey, ActualThemeVariant, out var f) && f is Color fc ? fc : Colors.DodgerBlue;
        var r = Bounds.Height / 2;
        context.DrawRectangle(new SolidColorBrush(track), null, new Rect(Bounds.Size), r, r);
        if (_fraction > 0)
        {
            context.DrawRectangle(new SolidColorBrush(fill), null, new Rect(0, 0, Math.Max(Bounds.Height, Bounds.Width * _fraction), Bounds.Height), r, r);
        }
    }
}
