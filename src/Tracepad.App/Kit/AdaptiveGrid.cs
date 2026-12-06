using Avalonia;
using Avalonia.Controls;

namespace Tracepad.App.Kit;

public sealed class AdaptiveGrid : Panel
{
    public double MinItemWidth { get; set; } = 240;

    public int MaxColumns { get; set; } = 4;

    public double Spacing { get; set; } = 16;

    /// <summary>
    /// When set, any number of items is spread over rows of near-equal length (5 items in 4 columns become 3 + 2) and
    /// each row stretches to the full width. Otherwise the column count divides <see cref="MaxColumns"/>.
    /// </summary>
    public bool Balance { get; set; }

    private int Columns(double width)
    {
        if (double.IsInfinity(width) || width <= 0)
        {
            return MaxColumns;
        }

        var columns = (int)Math.Floor((width + Spacing) / (MinItemWidth + Spacing));
        columns = Math.Clamp(columns, 1, MaxColumns);
        if (!Balance && MaxColumns % columns != 0 && columns > 1)
        {
            while (columns > 1 && MaxColumns % columns != 0)
            {
                columns--;
            }
        }

        return columns;
    }

    private List<List<Control>> Rows(double width)
    {
        var visible = Children.Where(c => c.IsVisible).ToList();
        var columns = Columns(width);
        var perRow = columns;
        if (Balance && visible.Count > 0)
        {
            var rows = (int)Math.Ceiling(visible.Count / (double)columns);
            perRow = (int)Math.Ceiling(visible.Count / (double)rows);
        }

        var result = new List<List<Control>>();
        for (var i = 0; i < visible.Count; i += perRow)
        {
            result.Add(visible.Skip(i).Take(perRow).ToList());
        }

        return result;
    }

    private double ItemWidth(double total, int count, int columns) =>
        (total - Spacing * ((Balance ? count : columns) - 1)) / (Balance ? count : columns);

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = double.IsInfinity(availableSize.Width);
        var columns = Columns(availableSize.Width);
        double total = 0;
        foreach (var row in Rows(availableSize.Width))
        {
            var width = infinite ? MinItemWidth : ItemWidth(availableSize.Width, row.Count, columns);
            double rowHeight = 0;
            foreach (var child in row)
            {
                child.Measure(new Size(width, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            total += rowHeight + (total > 0 ? Spacing : 0);
        }

        return new Size(infinite ? MinItemWidth * columns : availableSize.Width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        double y = 0;
        foreach (var row in Rows(finalSize.Width))
        {
            var width = ItemWidth(finalSize.Width, row.Count, columns);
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
