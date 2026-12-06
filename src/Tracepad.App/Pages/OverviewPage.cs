using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tracepad.App.Kit;
using Tracepad.App.Platform;
using Tracepad.Core;
using Tracepad.Core.Analysis;
using Tracepad.Core.Model;

namespace Tracepad.App.Pages;

public interface IPage
{
    string Key { get; }

    Control View { get; }

    void OnTick(Snapshot snapshot);

    void OnShown();
}

public sealed class OverviewPage : IPage
{
    private readonly AppState _state;
    private readonly StatTile _cpu;
    private readonly StatTile _memory;
    private readonly StatTile _disk;
    private readonly StatTile _network;
    private readonly StatTile _gpu;
    private readonly LineChart _cpuChart;
    private readonly LineChart _memChart;
    private readonly LineChart _diskChart;
    private readonly LineChart _netChart;
    private readonly LineChart _gpuChart;
    private readonly bool _hasGpu;
    private readonly StackPanel _topList = new() { Spacing = 10 };
    private readonly StackPanel _eventList = new() { Spacing = 8 };
    private readonly TextBlock _subtitle = Ui.Wrap("", "muted");
    private readonly Button _pause;

    public OverviewPage(AppState state, Action<string> navigate)
    {
        _state = state;
        _cpu = new StatTile("CPU", IconData.Cpu, "c.series0");
        _memory = new StatTile("Memory", IconData.Memory, "c.series1");
        _disk = new StatTile("Disk", IconData.Disk, "c.series2");
        _network = new StatTile("Network", IconData.Network, "c.series3");
        _gpu = new StatTile("GPU", IconData.Gpu, "c.series4");
        _hasGpu = state.Monitor.Source.Features.HasFlag(SourceFeatures.Gpu);

        _cpuChart = Chart(100, v => $"{v:0}%");
        _memChart = Chart(100, v => $"{v:0}%");
        _diskChart = Chart(null, v => Format.Rate(v));
        _netChart = Chart(null, v => Format.Rate(v));
        _gpuChart = Chart(100, v => $"{v:0}%");

        _pause = Ui.Button("Pause", IconData.Pause, "tonal", TogglePause);
        var title = new StackPanel { Spacing = 4 };
        title.Children.Add(Ui.Text("Overview", "title"));
        title.Children.Add(_subtitle);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 20) };
        header.Children.Add(title);
        Grid.SetColumn(_pause, 1);
        _pause.VerticalAlignment = VerticalAlignment.Bottom;
        header.Children.Add(_pause);

        var tiles = new AdaptiveGrid { MinItemWidth = 200, MaxColumns = _hasGpu ? 5 : 4, Balance = _hasGpu };
        tiles.Children.Add(_cpu);
        tiles.Children.Add(_memory);
        if (_hasGpu)
        {
            tiles.Children.Add(_gpu);
        }

        tiles.Children.Add(_disk);
        tiles.Children.Add(_network);

        var charts = new AdaptiveGrid { MinItemWidth = 420, MaxColumns = 2, Balance = _hasGpu };
        charts.Children.Add(Ui.Card(_cpuChart, "CPU usage", Legend(("Total", "b.series0"))));
        charts.Children.Add(Ui.Card(_memChart, "Memory in use", Legend(("Used", "b.series1"))));
        charts.Children.Add(Ui.Card(_diskChart, "Disk throughput", Legend(("Read", "b.series2"), ("Write", "b.series0"))));
        charts.Children.Add(Ui.Card(_netChart, "Network throughput", Legend(("Receive", "b.series3"), ("Send", "b.series1"))));
        if (_hasGpu)
        {
            charts.Children.Add(Ui.Card(_gpuChart, "GPU usage", Legend(("Busiest engine", "b.series4"))));
        }

        var bottom = new AdaptiveGrid { MinItemWidth = 420, MaxColumns = 2 };
        bottom.Children.Add(Ui.Card(_topList, "Top processes", Ui.Button("All processes", IconData.ChevronRight, "outlined", () => navigate("processes"))));
        bottom.Children.Add(Ui.Card(_eventList, "Recent slowdowns", Ui.Button("Timeline", IconData.ChevronRight, "outlined", () => navigate("timeline"))));

        var page = Ui.VStack(16, header);
        foreach (var banner in Banners())
        {
            page.Children.Add(banner);
        }

        state.PauseChanged += (_, _) => ShowPauseState();
        page.Children.Add(tiles);
        page.Children.Add(charts);
        page.Children.Add(bottom);
        View = Ui.Page(page);
    }

    public string Key => "overview";

    public Control View { get; }

    private static LineChart Chart(double? max, Func<double, string> format) => new()
    {
        Height = 180,
        FixedMax = max,
        Format = format,
        Capacity = 120,
    };

    private static StackPanel Legend(params (string Label, string Brush)[] items)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        foreach (var (label, brush) in items)
        {
            var dot = new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5) }.Res(Border.BackgroundProperty, brush);
            panel.Children.Add(Ui.HStack(6, dot, Ui.Text(label, "caption")));
        }

        return panel;
    }

    private IEnumerable<Control> Banners()
    {
        if (_state.Demo)
        {
            yield return Banner(IconData.Info, "Demo mode: the numbers on every page are simulated. Nothing on this PC is changed.", null);
        }

        foreach (var note in _state.Monitor.Source.Notes)
        {
            if (_state.Demo)
            {
                continue;
            }

            Control? action = null;
            if (note.Contains("administrator", StringComparison.OrdinalIgnoreCase) && OperatingSystem.IsWindows() && !Shell.IsElevated)
            {
                action = Ui.Button("Restart as administrator", IconData.Shield, "outlined", () =>
                {
                    if (Shell.RestartElevated(Environment.GetCommandLineArgs().Skip(1)))
                    {
                        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
                    }
                    else
                    {
                        _state.Toasts?.Show("Restart was cancelled.", ToastKind.Info);
                    }
                });
            }

            yield return Banner(IconData.Info, note, action);
        }
    }

    private static Border Banner(string icon, string text, Control? action)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var glyph = Ui.Icon(icon, 18);
        glyph.Margin = new Thickness(0, 0, 12, 0);
        glyph.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(glyph);
        var message = Ui.Wrap(text);
        message.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(message, 1);
        grid.Children.Add(message);
        if (action is not null)
        {
            action.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(action, 2);
            grid.Children.Add(action);
        }

        return new Border { Child = grid }.Cls("banner");
    }

    private void TogglePause()
    {
        _state.SetPaused(!_state.Monitor.IsPaused);
        _state.Toasts?.Show(_state.Monitor.IsPaused ? "Sampling paused." : "Sampling resumed.");
    }

    private void ShowPauseState() =>
        _pause.Content = Ui.HStack(8, Ui.Icon(_state.Monitor.IsPaused ? IconData.Play : IconData.Pause, 18),
            new TextBlock { Text = _state.Monitor.IsPaused ? "Resume" : "Pause", VerticalAlignment = VerticalAlignment.Center });

    public void OnShown() => OnTick(_state.Monitor.Latest);

    public void OnTick(Snapshot snapshot)
    {
        var history = _state.Monitor.History();
        var s = snapshot.System;
        _subtitle.Text = $"{_state.Monitor.Source.Name} · {s.ProcessCount} processes · {s.ThreadCount:N0} threads · " +
                         $"{Format.Bytes(s.MemoryTotal)} memory · sampling every {_state.Monitor.IntervalMs / 1000.0:0.#} s";

        var cpu = history.Select(h => h.CpuPercent).ToArray();
        var mem = history.Select(h => h.MemoryPercent).ToArray();
        var read = history.Select(h => h.DiskReadPerSec).ToArray();
        var write = history.Select(h => h.DiskWritePerSec).ToArray();
        var recv = history.Select(h => h.NetReceivePerSec).ToArray();
        var send = history.Select(h => h.NetSendPerSec).ToArray();

        _cpu.Update(Format.Percent(s.CpuPercent), $"{s.ThreadCount:N0} threads", cpu, 100);
        _memory.Update(Format.Percent(s.MemoryPercent), $"{Format.Bytes(s.MemoryUsed)} of {Format.Bytes(s.MemoryTotal)}", mem, 100);
        _disk.Update(Format.Rate(s.DiskPerSec), s.DiskActivePercent is { } a ? $"Active {a:0}% of the time" : $"Read {Format.Rate(s.DiskReadPerSec)}",
            history.Select(h => h.DiskPerSec).ToArray(), null);
        _network.Update(Format.Rate(s.NetPerSec), $"↓ {Format.Rate(s.NetReceivePerSec)}   ↑ {Format.Rate(s.NetSendPerSec)}",
            history.Select(h => h.NetPerSec).ToArray(), null);
        var gpu = history.Select(h => h.GpuPercent ?? 0).ToArray();
        if (_hasGpu)
        {
            var top = snapshot.Processes.Where(p => p.GpuPercent > 0.5).MaxBy(p => p.GpuPercent);
            _gpu.Update(s.GpuPercent is { } g ? Format.Percent(g) : "–", top is null ? "Idle" : $"Most: {top.Name}", gpu, 100);
        }

        var timeLabel = TimeLabels(history);
        _cpuChart.TimeLabel = timeLabel;
        _memChart.TimeLabel = timeLabel;
        _diskChart.TimeLabel = timeLabel;
        _netChart.TimeLabel = timeLabel;
        _gpuChart.TimeLabel = timeLabel;
        _cpuChart.SetData([new ChartSeries("CPU", "c.series0", cpu)], Bands(history, EventKind.HighCpu));
        _memChart.SetData([new ChartSeries("Used", "c.series1", mem)]);
        _diskChart.SetData([new ChartSeries("Read", "c.series2", read), new ChartSeries("Write", "c.series0", write)]);
        _netChart.SetData([new ChartSeries("Receive", "c.series3", recv), new ChartSeries("Send", "c.series1", send)]);
        if (_hasGpu)
        {
            _gpuChart.SetData([new ChartSeries("GPU", "c.series4", gpu)], Bands(history, EventKind.HighGpu));
        }

        UpdateTop(snapshot);
        UpdateEvents(snapshot.System.Timestamp);
    }

    private static Func<int, string> TimeLabels(SystemStats[] history) =>
        i => i >= 0 && i < history.Length ? history[i].Timestamp.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";

    private List<ChartBand> Bands(SystemStats[] history, EventKind kind)
    {
        if (history.Length == 0)
        {
            return [];
        }

        var bands = new List<ChartBand>();
        foreach (var e in _state.Monitor.Detector.Events.Where(e => e.Kind == kind))
        {
            var from = Array.FindIndex(history, h => h.Timestamp >= e.Start);
            if (from < 0)
            {
                continue;
            }

            var to = e.End is { } end ? Array.FindLastIndex(history, h => h.Timestamp <= end) : history.Length - 1;
            if (to >= from)
            {
                bands.Add(new ChartBand(from, to, "c.warning"));
            }
        }

        return bands;
    }

    private void UpdateTop(Snapshot snapshot)
    {
        var top = snapshot.Processes.Where(p => p.Pid > 4).OrderByDescending(p => p.CpuPercent).ThenByDescending(p => p.WorkingSet).Take(6).ToList();
        while (_topList.Children.Count < top.Count)
        {
            _topList.Children.Add(new TopRow());
        }

        for (var i = 0; i < _topList.Children.Count; i++)
        {
            var row = (TopRow)_topList.Children[i];
            row.IsVisible = i < top.Count;
            if (i < top.Count)
            {
                row.Set(top[i]);
            }
        }
    }

    private void UpdateEvents(DateTimeOffset now)
    {
        var events = _state.Monitor.Detector.Events
            .Where(e => e.Severity != EventSeverity.Info)
            .Reverse().Take(4).ToList();
        _eventList.Children.Clear();
        if (events.Count == 0)
        {
            _eventList.Children.Add(Ui.EmptyState(IconData.Success, "No slowdowns", "Sustained CPU, memory or disk pressure will show up here."));
            return;
        }

        foreach (var e in events)
        {
            _eventList.Children.Add(TimelinePage.EventRow(e, now, compact: true));
        }
    }

    private sealed class StatTile : Border
    {
        private readonly TextBlock _value = Ui.Text("–", "display", "num");
        private readonly TextBlock _detail = Ui.Text("", "caption");
        private readonly Sparkline _spark;

        protected override Type StyleKeyOverride => typeof(Border);

        public StatTile(string label, string icon, string colorKey)
        {
            Classes.Add("card");
            _spark = new Sparkline { ColorKey = colorKey, Capacity = 60, Margin = new Thickness(0, 10, 0, 0) };
            var glyph = Ui.Icon(icon, 18).Res(PathIcon.ForegroundProperty, colorKey.Replace("c.", "b.", StringComparison.Ordinal));
            var head = Ui.HStack(8, glyph, Ui.Text(label, "label", "muted"));
            Child = Ui.VStack(4, head, _value, _detail, _spark);
        }

        public void Update(string value, string detail, double[] values, double? max)
        {
            _value.Text = value;
            _detail.Text = detail;
            _spark.FixedMax = max;
            _spark.SetValues(values);
        }
    }

    private sealed class TopRow : Grid
    {
        private readonly TextBlock _name = Ui.Text("");
        private readonly TextBlock _pid = Ui.Text("", "caption", "num");
        private readonly TextBlock _cpu = Ui.Text("", "num");
        private readonly TextBlock _mem = Ui.Text("", "caption", "num");
        private readonly UsageBar _bar = new() { ColorKey = "c.series0", Margin = new Thickness(0, 6, 0, 0) };

        public TopRow()
        {
            ColumnDefinitions = new ColumnDefinitions("*,90,80");
            var left = Ui.VStack(0, Ui.HStack(8, _name, _pid), _bar);
            Children.Add(left);
            _cpu.HorizontalAlignment = HorizontalAlignment.Right;
            _mem.HorizontalAlignment = HorizontalAlignment.Right;
            SetColumn(_mem, 1);
            SetColumn(_cpu, 2);
            Children.Add(_mem);
            Children.Add(_cpu);
        }

        public void Set(ProcessStats p)
        {
            _name.Text = p.Name;
            _pid.Text = $"PID {p.Pid}";
            _cpu.Text = Format.Percent(p.CpuPercent);
            _mem.Text = Format.Bytes(p.WorkingSet);
            _bar.Fraction = p.CpuPercent / 100;
        }
    }
}
