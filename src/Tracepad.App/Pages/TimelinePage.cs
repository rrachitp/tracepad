using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tracepad.App.Kit;
using Tracepad.Core;
using Tracepad.Core.Analysis;
using Tracepad.Core.Export;
using Tracepad.Core.Model;
using Tracepad.Core.Storage;

namespace Tracepad.App.Pages;

public sealed class TimelinePage : IPage
{
    private enum Filter { Slowdowns, All, Lifecycle }

    private enum Range { Session, Day, Week }

    private readonly AppState _state;
    private readonly LineChart _chart = new() { Height = 200, FixedMax = 100, Capacity = 600, Format = v => $"{v:0}%" };
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _summary = Ui.Wrap("", "muted");
    private readonly Border _chartCard;
    private Filter _filter = Filter.Slowdowns;
    private Range _range = Range.Session;
    private string _renderedKey = "";
    private HistoryData? _stored;
    private DateTimeOffset _storedAt;
    private List<TimelineEvent> _shown = [];

    public TimelinePage(AppState state)
    {
        _state = state;
        var export = Ui.Button("Export CSV", IconData.Download, "outlined", () => _ = ExportAsync());
        var title = Ui.VStack(4, Ui.Text("Slowdown timeline", "title"), _summary);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 16), ColumnSpacing = 16 };
        header.Children.Add(title);
        Grid.SetColumn(export, 1);
        export.VerticalAlignment = VerticalAlignment.Bottom;
        header.Children.Add(export);

        var legend = Ui.HStack(14,
            Ui.HStack(6, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5) }.Res(Border.BackgroundProperty, "b.series0"), Ui.Text("CPU", "caption")),
            Ui.HStack(6, new Border { Width = 14, Height = 10, CornerRadius = new CornerRadius(2), Opacity = 0.5 }.Res(Border.BackgroundProperty, "b.warning"), Ui.Text("High CPU period", "caption")),
            Ui.HStack(6, new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5) }.Res(Border.BackgroundProperty, "b.series1"), Ui.Text("Memory", "caption")));
        _chartCard = Ui.Card(_chart, "CPU and memory history", legend);
        var range = Ui.Segmented<Range>([(Range.Session, "This session"), (Range.Day, "Last 24 hours"), (Range.Week, "Last 7 days")], _range, r =>
        {
            _range = r;
            _stored = null;
            _renderedKey = "";
            OnTick(_state.Monitor.Latest);
        }, "Time range");
        range.Margin = new Thickness(0, 0, 0, 16);
        range.IsVisible = state.History is not null;
        var filters = Ui.Segmented<Filter>([(Filter.Slowdowns, "Slowdowns"), (Filter.All, "Everything"), (Filter.Lifecycle, "Starts and exits")], _filter, f =>
        {
            _filter = f;
            _renderedKey = "";
            Render();
        }, "Event filter");
        filters.Margin = new Thickness(0, 20, 0, 12);
        View = Ui.Page(Ui.VStack(0, header, range, _chartCard, filters, _list));
    }

    public string Key => "timeline";

    public Control View { get; }

    public void OnShown()
    {
        _renderedKey = "";
        _stored = null;
        OnTick(_state.Monitor.Latest);
    }

    private DateTimeOffset Now => _state.Monitor.Latest.System.Timestamp == DateTimeOffset.MinValue
        ? DateTimeOffset.UtcNow
        : _state.Monitor.Latest.System.Timestamp;

    public void OnTick(Snapshot snapshot)
    {
        if (_range == Range.Session || _state.History is null)
        {
            ShowSessionChart();
        }
        else
        {
            if (_stored is null || Now - _storedAt > TimeSpan.FromMinutes(1))
            {
                _storedAt = Now;
                _stored = _state.History.Store.Load(Now - (_range == Range.Day ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7)), Now);
                _renderedKey = "";
            }

            ShowStoredChart(_stored);
        }

        Render();
    }

    private void ShowSessionChart()
    {
        var history = _state.Monitor.History();
        _chart.Capacity = 600;
        _chart.TimeLabel = i => i >= 0 && i < history.Length
            ? history[i].Timestamp.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            : "";
        var bands = new List<ChartBand>();
        foreach (var e in _state.Monitor.Detector.Events.Where(e => e.Severity != EventSeverity.Info && e.Kind == EventKind.HighCpu))
        {
            var from = Array.FindIndex(history, h => h.Timestamp >= e.Start);
            var to = e.End is { } end ? Array.FindLastIndex(history, h => h.Timestamp <= end) : history.Length - 1;
            if (from >= 0 && to >= from)
            {
                bands.Add(new ChartBand(from, to, "c.warning"));
            }
        }

        _chart.SetData([new ChartSeries("CPU", "c.series0", history.Select(h => h.CpuPercent).ToArray()),
            new ChartSeries("Memory", "c.series1", history.Select(h => h.MemoryPercent).ToArray())], bands);
    }

    private void ShowStoredChart(HistoryData data)
    {
        const int maxPoints = 600;
        var minutes = data.Minutes;
        var per = Math.Max(1, (int)Math.Ceiling(minutes.Count / (double)maxPoints));
        var buckets = minutes.Chunk(per).ToList();
        var times = buckets.Select(b => b[0].At).ToArray();
        var cpu = buckets.Select(b => b.Max(m => m.CpuAvg)).ToArray();
        var memory = buckets.Select(b => b.Average(m => m.MemoryAvg)).ToArray();
        _chart.Capacity = Math.Max(2, times.Length);
        var format = _range == Range.Day ? "HH:mm" : "ddd HH:mm";
        _chart.TimeLabel = i => i >= 0 && i < times.Length
            ? times[i].ToLocalTime().ToString(format, System.Globalization.CultureInfo.InvariantCulture)
            : "";
        var bands = new List<ChartBand>();
        foreach (var e in data.Events.Where(e => e.Kind == EventKind.HighCpu))
        {
            var from = Array.FindLastIndex(times, t => t <= e.Start);
            var to = Array.FindLastIndex(times, t => t <= e.End);
            if (from >= 0 && to >= from)
            {
                bands.Add(new ChartBand(from, to, "c.warning"));
            }
        }

        _chart.SetData([new ChartSeries("CPU", "c.series0", cpu), new ChartSeries("Memory", "c.series1", memory)], bands);
    }

    private List<TimelineEvent> CurrentEvents()
    {
        var session = _state.Monitor.Detector.Events;
        if (_range == Range.Session || _stored is null)
        {
            return [.. session];
        }

        var id = -1L;
        var stored = _stored.Events
            .Select(e => TimelineEvent.Restore(id--, e.Kind, e.Severity, e.Start, e.End, e.Title, e.Detail, e.Peak, e.Culprits))
            .ToList();
        var seen = stored.Select(e => (e.Kind, e.Start, e.Title)).ToHashSet();
        var from = Now - (_range == Range.Day ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7));
        stored.AddRange(session.Where(e => e.Severity != EventSeverity.Info && (e.End ?? Now) >= from && !seen.Contains((e.Kind, e.Start, e.Title))));
        return stored.OrderBy(e => e.Start).ToList();
    }

    private void Render()
    {
        var all = CurrentEvents();
        var warnings = all.Count(e => e.Severity != EventSeverity.Info);
        var period = _range switch
        {
            Range.Day => "in the last 24 hours",
            Range.Week => "in the last 7 days",
            _ => "since tracepad started",
        };
        _summary.Text = warnings == 0
            ? $"Nothing has slowed this PC down {period}. Sustained pressure and runaway processes appear here."
            : $"{warnings} slowdown{(warnings == 1 ? "" : "s")} {period}. Each one names the processes that were busiest at the time.";
        var ongoing = all.Any(e => e.IsOngoing);
        var key = $"{_range}|{_filter}|{all.Count}|{(all.Count == 0 ? 0 : all[^1].Id)}";
        if (key == _renderedKey && !ongoing)
        {
            return;
        }

        _renderedKey = key;
        _shown = all.Where(e => _filter switch
        {
            Filter.Slowdowns => e.Severity != EventSeverity.Info,
            Filter.Lifecycle => e.Kind is EventKind.ProcessStarted or EventKind.ProcessExited,
            _ => true,
        }).ToList();
        var selected = Enumerable.Reverse(_shown).Take(200).ToList();
        _list.Children.Clear();
        if (selected.Count == 0)
        {
            var hint = _filter == Filter.Lifecycle && _range != Range.Session
                ? "Process starts and exits are only kept for the current session."
                : _filter == Filter.Slowdowns ? "No sustained slowdowns in this period. That's good news." : "No events match this filter yet.";
            _list.Children.Add(Ui.Card(Ui.EmptyState(IconData.Success, "Nothing to show", hint)));
            return;
        }

        var now = Now;
        foreach (var e in selected)
        {
            _list.Children.Add(new Border { Child = EventRow(e, now, compact: false), Padding = new Thickness(16, 12) }.Cls("card"));
        }
    }

    public static Control EventRow(TimelineEvent e, DateTimeOffset now, bool compact)
    {
        var (icon, word, cls) = e.Severity switch
        {
            EventSeverity.Critical => (IconData.Error, "Critical", "danger"),
            EventSeverity.Warning => (IconData.Warning, "Warning", "warning"),
            _ => (e.Kind == EventKind.ProcessExited ? IconData.Dismiss : IconData.Play, e.Kind == EventKind.ProcessExited ? "Exited" : "Started", "info"),
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var chip = Ui.Chip(word, cls, icon);
        chip.VerticalAlignment = VerticalAlignment.Top;
        chip.Margin = new Thickness(0, 1, 12, 0);
        chip.MinWidth = 86;
        grid.Children.Add(chip);

        var texts = new StackPanel { Spacing = 3 };
        texts.Children.Add(Ui.Text(e.Title, compact ? "label" : "heading"));
        if (!compact)
        {
            texts.Children.Add(Ui.Wrap(e.Detail, "muted"));
        }

        if (e.Culprits.Count > 0)
        {
            var culprits = new WrapPanel { Orientation = Orientation.Horizontal };
            culprits.Children.Add(new TextBlock { Text = compact ? "Busiest: " : "Busiest processes: ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }.Cls("caption"));
            foreach (var c in e.Culprits)
            {
                var label = e.Kind == EventKind.MemoryPressure || e.Kind == EventKind.MemoryGrowth
                    ? $"{c.Name} · {Format.Bytes(c.Value)}"
                    : e.Kind == EventKind.DiskBusy ? $"{c.Name} · {Format.Rate(c.Value)}" : $"{c.Name} · {Format.Percent(c.Value)}";
                var culprit = Ui.Chip(label);
                culprit.Margin = new Thickness(0, 2, 6, 2);
                culprits.Children.Add(culprit);
            }

            texts.Children.Add(culprits);
        }

        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var local = e.Start.ToLocalTime();
        var when = local.Date == now.ToLocalTime().Date
            ? local.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
            : local.ToString("ddd d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var duration = e.Kind is EventKind.ProcessStarted or EventKind.ProcessExited
            ? ""
            : e.IsOngoing ? $"ongoing · {Format.Duration(e.Duration(now))}" : Format.Duration(e.Duration(now));
        var time = Ui.VStack(2, new TextBlock { Text = when, HorizontalAlignment = HorizontalAlignment.Right }.Cls("num", "label"),
            new TextBlock { Text = duration, HorizontalAlignment = HorizontalAlignment.Right }.Cls("caption"));
        time.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(time, 2);
        grid.Children.Add(time);
        return grid;
    }

    private async Task ExportAsync()
    {
        var csv = CsvExport.Timeline(_shown);
        if (await FileSaver.SaveTextAsync(View, "tracepad-timeline.csv", csv))
        {
            _state.Toasts?.Show("Timeline exported.", ToastKind.Success);
        }
    }
}
