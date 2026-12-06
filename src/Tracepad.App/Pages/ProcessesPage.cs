using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tracepad.App.Kit;
using Tracepad.App.Platform;
using Tracepad.Core;
using Tracepad.Core.Analysis;
using Tracepad.Core.Export;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;

namespace Tracepad.App.Pages;

public enum SortColumn { Name, Pid, Cpu, Memory, Gpu, Disk, Network, Threads }

public sealed class ProcessesPage : IPage
{
    private const string ColumnsWithGpu = "*,72,84,100,72,100,100,72";
    private const string ColumnsWithoutGpu = "*,72,84,100,0,100,100,72";

    private readonly AppState _state;
    private readonly ObservableCollection<ProcessRow> _rows = [];
    private readonly Dictionary<ProcessKey, ProcessRow> _cache = [];
    private readonly HashSet<ProcessKey> _collapsed = [];
    private readonly ListBox _list;
    private readonly TextBox _search;
    private readonly Grid _header;
    private readonly Border _details;
    private readonly DetailsPanel _detailsPanel;
    private readonly TextBlock _count = Ui.Text("", "caption");
    private SortColumn _sort = SortColumn.Cpu;
    private bool _descending = true;
    private bool _tree;

    public ProcessesPage(AppState state)
    {
        _state = state;
        HasGpu = state.Monitor.Source.Features.HasFlag(SourceFeatures.Gpu);
        _tree = state.Settings.TreeView;
        _search = new TextBox { PlaceholderText = "Search by name, PID or path", Width = 300 };
        _search.InnerLeftContent = Ui.Icon(IconData.Search, 16);
        ((PathIcon)_search.InnerLeftContent).Margin = new Thickness(10, 0, 0, 0);
        _search.TextChanged += (_, _) => Refresh();
        Avalonia.Automation.AutomationProperties.SetName(_search, "Search processes");

        var mode = Ui.Segmented<bool>([(true, "Tree"), (false, "List")], _tree, v =>
        {
            _tree = v;
            _state.Update(s => s with { TreeView = v });
            Refresh();
        }, "View mode");
        var export = Ui.Button("Export CSV", IconData.Download, "outlined", () => _ = ExportAsync());
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        toolbar.Children.Add(_search);
        mode.Margin = new Thickness(12, 0, 0, 0);
        Grid.SetColumn(mode, 1);
        toolbar.Children.Add(mode);
        _count.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(_count, 2);
        toolbar.Children.Add(_count);
        Grid.SetColumn(export, 3);
        toolbar.Children.Add(export);

        _header = BuildHeader();
        _list = new ListBox
        {
            ItemsSource = _rows,
            SelectionMode = SelectionMode.Single,
            ItemTemplate = new FuncDataTemplate<ProcessRow>((_, _) => BuildRow(), supportsRecycling: true),
        }.Cls("rows");
        Avalonia.Automation.AutomationProperties.SetName(_list, "Processes");
        _list.SelectionChanged += (_, _) => UpdateDetails();
        _list.KeyDown += OnListKeyDown;

        var tableBody = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        tableBody.Children.Add(_header);
        tableBody.Children.Add(_list);
        var table = new Border { Child = tableBody, Padding = new Thickness(8, 8, 8, 8) }.Cls("card");

        _detailsPanel = new DetailsPanel(this);
        _details = new Border { Child = _detailsPanel, Width = 300, Margin = new Thickness(16, 0, 0, 0) }.Cls("card");

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        body.Children.Add(table);
        Grid.SetColumn(_details, 1);
        body.Children.Add(_details);

        var layout = new DockPanel { Margin = new Thickness(28, 24, 28, 28) };
        var header = Ui.PageHeader("Processes", "Everything running right now. Select a process for details; press Delete to end it.");
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(toolbar);
        layout.Children.Add(body);
        View = layout;
        View.SizeChanged += (_, e) => _details.IsVisible = e.NewSize.Width >= 980;
        _state.Theme.Changed += (_, _) =>
        {
            foreach (var row in _cache.Values)
            {
                row.RefreshAvatar(_state.Theme.Effective.IsDark);
            }
        };
    }

    public string Key => "processes";

    public Control View { get; }

    public void FocusSearch() => _search.Focus();

    public void OnShown() => Refresh();

    public void OnTick(Snapshot snapshot) => Refresh();

    private Grid BuildHeader()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(HasGpu ? ColumnsWithGpu : ColumnsWithoutGpu), Margin = new Thickness(0, 0, 0, 4), Height = 36 };
        (SortColumn Column, string Label)[] cols =
        [
            (SortColumn.Name, "Name"), (SortColumn.Pid, "PID"), (SortColumn.Cpu, "CPU"), (SortColumn.Memory, "Memory"),
            (SortColumn.Gpu, "GPU"), (SortColumn.Disk, "Disk"), (SortColumn.Network, "Network"), (SortColumn.Threads, "Threads"),
        ];
        for (var i = 0; i < cols.Length; i++)
        {
            var (column, label) = cols[i];
            var button = new Button
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(i == 0 ? 10 : 6, 0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                CornerRadius = new CornerRadius(6),
                MinHeight = 32,
                Tag = column,
            }.Cls("icon");
            button.Width = double.NaN;
            button.Height = double.NaN;
            button.Click += (_, _) => SetSort(column);
            button.IsVisible = column != SortColumn.Gpu || HasGpu;
            Avalonia.Automation.AutomationProperties.SetName(button, "Sort by " + label);
            Grid.SetColumn(button, i);
            grid.Children.Add(button);
        }

        UpdateHeaderLabels(grid);
        return grid;
    }

    private void UpdateHeaderLabels(Grid grid)
    {
        foreach (var button in grid.Children.OfType<Button>())
        {
            var column = (SortColumn)button.Tag!;
            var label = Ui.Text(column switch { SortColumn.Pid => "PID", SortColumn.Cpu => "CPU", SortColumn.Gpu => "GPU", _ => column.ToString() }, "label");
            var panel = Ui.HStack(4, label);
            if (column == _sort)
            {
                panel.Children.Add(Ui.Icon(_descending ? IconData.ArrowDown : IconData.ArrowUp, 12));
                label.Classes.Remove("muted");
            }
            else
            {
                label.Classes.Add("muted");
            }

            button.Content = panel;
        }
    }

    private void SetSort(SortColumn column)
    {
        if (_sort == column)
        {
            _descending = !_descending;
        }
        else
        {
            _sort = column;
            _descending = column is not (SortColumn.Name or SortColumn.Pid);
        }

        UpdateHeaderLabels(_header);
        Refresh();
    }

    private Grid BuildRow()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(HasGpu ? ColumnsWithGpu : ColumnsWithoutGpu) };
        grid.Bind(Layoutable.HeightProperty, grid.GetResourceObservable("s.row"));

        var chevron = new Button
        {
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false,
            CornerRadius = new CornerRadius(11),
        };
        var chevronIcon = Ui.Icon(IconData.ChevronRight, 12).Res(PathIcon.ForegroundProperty, "b.on-surface-variant");
        chevron.Content = chevronIcon;
        chevron.Bind(Visual.OpacityProperty, new Binding(nameof(ProcessRow.HasChildren)) { Converter = new FuncValueConverter<bool, double>(b => b ? 1 : 0) });
        chevron.Bind(InputElement.IsHitTestVisibleProperty, new Binding(nameof(ProcessRow.HasChildren)));
        chevronIcon.Bind(Visual.RenderTransformProperty, new Binding(nameof(ProcessRow.Expanded))
        {
            Converter = new FuncValueConverter<bool, ITransform>(e => new RotateTransform(e ? 90 : 0)),
        });
        chevron.Click += (s, _) =>
        {
            if ((s as Control)?.DataContext is ProcessRow row)
            {
                Toggle(row);
            }
        };

        var spacer = new Border();
        spacer.Bind(Layoutable.WidthProperty, new Binding(nameof(ProcessRow.Indent)));
        var initial = new TextBlock { FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        initial.Bind(TextBlock.TextProperty, new Binding(nameof(ProcessRow.Initial)));
        initial.Bind(TextBlock.ForegroundProperty, new Binding(nameof(ProcessRow.AvatarForeground)));
        var avatar = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Child = initial, Margin = new Thickness(2, 0, 8, 0) };
        avatar.Bind(Border.BackgroundProperty, new Binding(nameof(ProcessRow.AvatarBackground)));
        var name = Ui.Text("");
        name.Bind(TextBlock.TextProperty, new Binding(nameof(ProcessRow.Name)));
        var count = Ui.Chip("");
        ((TextBlock)((StackPanel)count.Child!).Children[0]).Bind(TextBlock.TextProperty, new Binding(nameof(ProcessRow.CountText)));
        count.Margin = new Thickness(8, 0, 0, 0);
        count.Bind(Visual.IsVisibleProperty, new Binding(nameof(ProcessRow.ShowCount)));
        var nameCell = new DockPanel { Margin = new Thickness(4, 0, 0, 0) };
        foreach (var c in new Control[] { spacer, chevron, avatar })
        {
            DockPanel.SetDock(c, Dock.Left);
            nameCell.Children.Add(c);
        }

        DockPanel.SetDock(count, Dock.Right);
        nameCell.Children.Add(count);
        nameCell.Children.Add(name);
        grid.Children.Add(nameCell);

        var heat = new Border { CornerRadius = new CornerRadius(6), Margin = new Thickness(2, 3) }.Res(Border.BackgroundProperty, "b.series0");
        heat.Bind(Visual.OpacityProperty, new Binding(nameof(ProcessRow.Heat)));
        Grid.SetColumn(heat, 2);
        grid.Children.Add(heat);

        string[] cells = [nameof(ProcessRow.PidText), nameof(ProcessRow.CpuText), nameof(ProcessRow.MemoryText), nameof(ProcessRow.GpuText), nameof(ProcessRow.DiskText),
            nameof(ProcessRow.NetworkText), nameof(ProcessRow.ThreadsText)];
        for (var i = 0; i < cells.Length; i++)
        {
            var text = Ui.Text("", "num");
            text.HorizontalAlignment = HorizontalAlignment.Right;
            text.Margin = new Thickness(0, 0, 8, 0);
            text.Bind(TextBlock.TextProperty, new Binding(cells[i]));
            if (i == 0)
            {
                text.Classes.Add("muted");
            }

            text.IsVisible = cells[i] != nameof(ProcessRow.GpuText) || HasGpu;
            Grid.SetColumn(text, i + 1);
            grid.Children.Add(text);
        }

        return grid;
    }

    private void Toggle(ProcessRow row)
    {
        if (!row.HasChildren)
        {
            return;
        }

        if (!_collapsed.Remove(row.Key))
        {
            _collapsed.Add(row.Key);
        }

        Refresh();
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (_list.SelectedItem is not ProcessRow row)
        {
            return;
        }

        switch (e.Key)
        {
            case Avalonia.Input.Key.Delete:
                _ = EndSelectedAsync();
                e.Handled = true;
                break;
            case Avalonia.Input.Key.Right when row.HasChildren && !row.Expanded:
            case Avalonia.Input.Key.Left when row.HasChildren && row.Expanded:
                Toggle(row);
                e.Handled = true;
                break;
        }
    }

    private Comparison<ProcessNode> NodeComparison()
    {
        Comparison<ProcessNode> cmp = _sort switch
        {
            SortColumn.Name => (a, b) => string.Compare(a.Stats.Name, b.Stats.Name, StringComparison.OrdinalIgnoreCase),
            SortColumn.Pid => (a, b) => a.Stats.Pid.CompareTo(b.Stats.Pid),
            SortColumn.Cpu => (a, b) => Cpu(a).CompareTo(Cpu(b)),
            SortColumn.Memory => (a, b) => Mem(a).CompareTo(Mem(b)),
            SortColumn.Gpu => (a, b) => (a.Stats.GpuPercent ?? 0).CompareTo(b.Stats.GpuPercent ?? 0),
            SortColumn.Disk => (a, b) => (a.Stats.DiskPerSec ?? 0).CompareTo(b.Stats.DiskPerSec ?? 0),
            SortColumn.Network => (a, b) => (a.Stats.NetPerSec ?? 0).CompareTo(b.Stats.NetPerSec ?? 0),
            _ => (a, b) => a.Stats.Threads.CompareTo(b.Stats.Threads),
        };
        return (a, b) =>
        {
            var r = _descending ? cmp(b, a) : cmp(a, b);
            return r != 0 ? r : a.Stats.Pid.CompareTo(b.Stats.Pid);
        };
    }

    private double Cpu(ProcessNode n) => _tree && n.Children.Count > 0 && _collapsed.Contains(n.Stats.Key) ? n.TotalCpu : n.Stats.CpuPercent;

    private long Mem(ProcessNode n) => _tree && n.Children.Count > 0 && _collapsed.Contains(n.Stats.Key) ? n.TotalWorkingSet : n.Stats.WorkingSet;

    public void Refresh()
    {
        var snapshot = _state.Monitor.Latest;
        var query = _search.Text?.Trim() ?? "";
        IEnumerable<ProcessStats> procs = snapshot.Processes;
        var searching = query.Length > 0;
        if (searching)
        {
            procs = procs.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                                     || p.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture) == query
                                     || (p.Path?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var list = procs.ToList();
        var roots = ProcessTree.Build(list);
        IReadOnlyList<TreeRow> flat;
        if (_tree && !searching)
        {
            flat = ProcessTree.Flatten(roots, n => !_collapsed.Contains(n.Stats.Key), NodeComparison());
        }
        else
        {
            var all = new List<ProcessNode>();
            var stack = new Stack<ProcessNode>(roots);
            while (stack.Count > 0)
            {
                var n = stack.Pop();
                all.Add(n);
                foreach (var c in n.Children)
                {
                    stack.Push(c);
                }
            }

            var leaves = all.Select(n => new ProcessNode(n.Stats)).ToList();
            flat = ProcessTree.Flatten(leaves, _ => false, NodeComparison());
        }

        var hasNetwork = _state.Monitor.Source.Features.HasFlag(SourceFeatures.ProcessNetwork);
        var dark = _state.Theme.Effective.IsDark;
        var wanted = new List<ProcessRow>(flat.Count);
        foreach (var r in flat)
        {
            var key = r.Node.Stats.Key;
            if (!_cache.TryGetValue(key, out var row))
            {
                row = _cache[key] = new ProcessRow(key);
            }

            var collapsedGroup = r.HasChildren && !r.Expanded;
            row.Update(r.Node.Stats, r.Depth, r.HasChildren, r.Expanded,
                collapsedGroup ? r.Node.TotalCpu : r.Node.Stats.CpuPercent,
                collapsedGroup ? r.Node.TotalWorkingSet : r.Node.Stats.WorkingSet,
                r.Node.Descendants, hasNetwork, HasGpu);
            if (row.AvatarBackground is null)
            {
                row.RefreshAvatar(dark);
            }

            wanted.Add(row);
        }

        var live = snapshot.Processes.Select(p => p.Key).ToHashSet();
        foreach (var stale in _cache.Keys.Where(k => !live.Contains(k)).ToList())
        {
            _cache.Remove(stale);
            _collapsed.Remove(stale);
        }

        Sync(wanted);
        _count.Text = searching ? $"{wanted.Count} of {snapshot.Processes.Count} processes" : $"{snapshot.Processes.Count} processes";
        UpdateDetails();
    }

    private void Sync(List<ProcessRow> wanted)
    {
        var selected = _list.SelectedItem;
        var keep = wanted.ToHashSet();
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(_rows[i]))
            {
                _rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < _rows.Count && ReferenceEquals(_rows[i], wanted[i]))
            {
                continue;
            }

            var existing = _rows.IndexOf(wanted[i]);
            if (existing >= 0)
            {
                _rows.Move(existing, i);
            }
            else
            {
                _rows.Insert(i, wanted[i]);
            }
        }

        if (selected is not null && !ReferenceEquals(_list.SelectedItem, selected) && _rows.Contains(selected))
        {
            _list.SelectedItem = selected;
        }
    }

    private void UpdateDetails() => _detailsPanel.Show(_list.SelectedItem as ProcessRow);

    internal async Task EndSelectedAsync()
    {
        if (_list.SelectedItem is not ProcessRow { Stats: { } stats } row)
        {
            return;
        }

        if (ProcessSafety.IsProtected(stats.Name, stats.Pid))
        {
            _state.Toasts?.Show($"{stats.Name} is a protected system process and can't be ended here.", ToastKind.Warning);
            return;
        }

        if (_state.Settings.ConfirmEndTask && _state.Dialogs is { } dialogs)
        {
            var detail = $"{stats.Name} (PID {stats.Pid})" + (stats.Path is { } p ? "\n" + p : "");
            var ok = await dialogs.ConfirmAsync("End this process?", "Unsaved work in this program will be lost.", "End task", destructive: true, detail);
            if (!ok)
            {
                return;
            }
        }

        var outcome = _state.Monitor.Source.Processes.Terminate(row.Key);
        var (message, kind) = outcome switch
        {
            EndProcessOutcome.Ended => ($"Ended {stats.Name}.", ToastKind.Success),
            EndProcessOutcome.NotFound => ($"{stats.Name} has already exited.", ToastKind.Info),
            EndProcessOutcome.Protected => ($"{stats.Name} is protected and was not ended.", ToastKind.Warning),
            EndProcessOutcome.AccessDenied => ($"Access denied. Restart tracepad as administrator to end {stats.Name}.", ToastKind.Warning),
            _ => ($"Could not end {stats.Name}.", ToastKind.Error),
        };
        _state.Toasts?.Show(message, kind);
    }

    internal void OpenLocation(string? path)
    {
        if (!Shell.OpenFileLocation(path))
        {
            _state.Toasts?.Show("The file location could not be opened.", ToastKind.Warning);
        }
    }

    internal async Task CopyAsync(string text)
    {
        if (TopLevel.GetTopLevel(View)?.Clipboard is { } clipboard)
        {
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
            _state.Toasts?.Show("Copied to clipboard.", ToastKind.Success);
        }
    }

    internal double[] CpuHistory(ProcessKey key) => _state.Monitor.ProcessCpuHistory(key);

    internal bool HasGpu { get; }

    internal bool HasNetwork => _state.Monitor.Source.Features.HasFlag(SourceFeatures.ProcessNetwork);

    private async Task ExportAsync()
    {
        var csv = CsvExport.Processes(_state.Monitor.Latest.Processes);
        if (await FileSaver.SaveTextAsync(View, "tracepad-processes.csv", csv))
        {
            _state.Toasts?.Show("Process list exported.", ToastKind.Success);
        }
    }

    private sealed class DetailsPanel : Panel
    {
        private readonly ProcessesPage _page;
        private readonly Control _empty;
        private readonly StackPanel _content = new() { Spacing = 14 };
        private readonly TextBlock _title = new TextBlock { TextWrapping = TextWrapping.Wrap }.Cls("heading");
        private readonly TextBlock _path = new TextBlock { TextWrapping = TextWrapping.Wrap }.Cls("mono", "muted");
        private readonly Sparkline _spark = new() { ColorKey = "c.series0", Height = 56, FixedMax = 100, Capacity = 90 };
        private readonly Grid _facts = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 8, ColumnSpacing = 16 };
        private readonly Button _end;
        private readonly Button _open;
        private readonly Button _copy;
        private ProcessRow? _row;

        public DetailsPanel(ProcessesPage page)
        {
            _page = page;
            _empty = Ui.EmptyState(IconData.AppsList, "No process selected", "Pick a row to see its path, history and actions.");
            _end = Ui.Button("End task", IconData.Stop, "danger", () => _ = _page.EndSelectedAsync());
            _open = Ui.Button("Open file location", IconData.FolderOpen, "outlined", () => _page.OpenLocation(_row?.Stats?.Path));
            _copy = Ui.Button(null, IconData.Copy, null, () => _ = _page.CopyAsync(_row?.Stats?.Path ?? ""), "Copy path");
            _end.HorizontalAlignment = HorizontalAlignment.Stretch;
            _open.HorizontalAlignment = HorizontalAlignment.Stretch;
            _end.HorizontalContentAlignment = HorizontalAlignment.Center;
            _open.HorizontalContentAlignment = HorizontalAlignment.Center;
            var pathRow = new DockPanel();
            DockPanel.SetDock(_copy, Dock.Right);
            pathRow.Children.Add(_copy);
            pathRow.Children.Add(_path);
            _content.Children.Add(_title);
            _content.Children.Add(pathRow);
            _content.Children.Add(Ui.VStack(6, Ui.Text("CPU, last 90 samples", "caption"), _spark));
            _content.Children.Add(_facts);
            _content.Children.Add(Ui.VStack(8, _end, _open));
            Children.Add(new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            Children.Add(_empty);
            Show(null);
        }

        public void Show(ProcessRow? row)
        {
            _row = row;
            var stats = row?.Stats;
            ((Control)_content.Parent!).IsVisible = stats is not null;
            _empty.IsVisible = stats is null;
            if (stats is null)
            {
                return;
            }

            _title.Text = stats.Name;
            _path.Text = stats.Path ?? "Path not available (protected or system process).";
            _copy.IsEnabled = stats.Path is not null;
            _open.IsEnabled = stats.Path is not null;
            _end.IsEnabled = !ProcessSafety.IsProtected(stats.Name, stats.Pid);
            ToolTip.SetTip(_end, _end.IsEnabled ? null : "Protected system process");
            _spark.SetValues(_page.CpuHistory(stats.Key));
            var facts = new List<(string, string)>
            {
                ("PID", stats.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("Parent PID", stats.ParentPid.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("CPU", Format.Percent(stats.CpuPercent)),
                ("Working set", Format.Bytes(stats.WorkingSet)),
                ("Private memory", Format.Bytes(stats.PrivateBytes)),
                ("Disk", stats.DiskPerSec is { } d ? Format.Rate(d) : "Not available"),
                ("GPU", _page.HasGpu && stats.GpuPercent is { } g ? Format.Percent(g) : "Not available"),
                ("GPU memory", _page.HasGpu && stats.GpuMemory is { } gm ? Format.Bytes(gm) : "Not available"),
                ("Network", _page.HasNetwork && stats.NetPerSec is { } n ? Format.Rate(n) : "Needs administrator"),
                ("Threads", stats.Threads.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ("Started", stats.StartTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) ?? "Unknown"),
            };
            if (_facts.Children.Count != facts.Count * 2)
            {
                _facts.Children.Clear();
                _facts.RowDefinitions.Clear();
                for (var i = 0; i < facts.Count; i++)
                {
                    _facts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var k = Ui.Text("", "caption");
                    var v = Ui.Text("", "num");
                    v.HorizontalAlignment = HorizontalAlignment.Right;
                    Grid.SetRow(k, i);
                    Grid.SetRow(v, i);
                    Grid.SetColumn(v, 1);
                    _facts.Children.Add(k);
                    _facts.Children.Add(v);
                }
            }

            for (var i = 0; i < facts.Count; i++)
            {
                ((TextBlock)_facts.Children[i * 2]).Text = facts[i].Item1;
                ((TextBlock)_facts.Children[i * 2 + 1]).Text = facts[i].Item2;
            }
        }
    }
}
