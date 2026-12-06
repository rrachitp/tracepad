using Avalonia;
using Avalonia.Controls;

namespace Tracepad.App.Kit;

public sealed class AdaptiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 240;

    public int MaxColumns { get; set; } = 4;

    public double Spacing { get; set; } = 16;

    private int Columns(double width)
    {
        if (double.IsInfinity(width) || width <= 0)
        {
            return MaxColumns;
        }

        var columns = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
        columns = Math.Clamp(columns, 1, MaxColumns);
        if (MaxColumns % columns != 0 && columns > 1)
        {
            while (columns > 1 && MaxColumns % columns != 0)
            {
                columns--;
            }
        }

        return columns;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        var columns = Columns(availableSize.Width);
        var width = double.IsInfinity(availableSize.Width) ? MinItemWidth : (availableSize.Width - Spacing * (columns - 1)) / columns;
        double total = 0;
        for (var i = 0; i < visible.Count; i += columns)
        {
            double rowHeight = 0;
            foreach (var child in visible.Skip(i).Take(columns))
            {
                child.Measure(new Size(width, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            total += rowHeight + (i > 0 ? Spacing : 0);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? width * columns : availableSize.Width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        var columns = Columns(finalSize.Width);
        var width = (finalSize.Width - Spacing * (columns - 1)) / columns;
        double y = 0;
        for (var i = 0; i < visible.Count; i += columns)
        {
            var row = visible.Skip(i).Take(columns).ToList();
            var rowHeight = row.Max(c => c.DesiredSize.Height);
            for (var j = 0; j < row.Count; j++)
            {
                row[j].Arrange(new Rect(j * (width + Spacing), y, width, rowHeight));
            }

            y += rowHeight + Spacing;
        }

        return finalSize;
    }
}
