using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Tracepad.App.Kit;
using Tracepad.Core.Analysis;

namespace Tracepad.App.Pages;

/// <summary>The "Notifications and background" card on the Settings page.</summary>
internal sealed class NotificationSettings
{
    private static readonly (EventKind Kind, string Label)[] Kinds =
    [
        (EventKind.HighCpu, "CPU stays high"),
        (EventKind.MemoryPressure, "Memory is nearly full"),
        (EventKind.HighGpu, "GPU stays busy"),
        (EventKind.DiskBusy, "Disk stays busy"),
        (EventKind.ProcessHog, "One process uses a lot of CPU"),
        (EventKind.MemoryGrowth, "A process's memory keeps growing"),
        (EventKind.ProcessStarted, "A process starts"),
        (EventKind.ProcessExited, "A process exits"),
    ];

    private static readonly (int Seconds, string Label)[] Durations =
        [(0, "right away"), (10, "for 10 seconds"), (30, "for 30 seconds"), (60, "for 1 minute"), (300, "for 5 minutes")];

    private static readonly (int Minutes, string Label)[] Cooldowns =
        [(5, "at most every 5 min"), (15, "at most every 15 min"), (60, "at most every hour")];

    private readonly AppState _state;
    private readonly StackPanel _rules = new() { Spacing = 8 };
    private readonly ComboBox _kind = Combo(Kinds.Select(k => k.Label), 0, "Alert when");
    private readonly ComboBox _duration = Combo(Durations.Select(d => d.Label), 3, "For how long");
    private readonly ComboBox _cooldown = Combo(Cooldowns.Select(c => c.Label), 1, "How often");
    private readonly TextBox _process = new() { PlaceholderText = "Any process", Width = 180, MaxLength = AlertRule.MaxProcessFilterLength };
    private readonly ToggleSwitch _startHidden;

    public NotificationSettings(AppState state)
    {
        _state = state;
        Avalonia.Automation.AutomationProperties.SetName(_process, "Only for processes whose name contains");
        var s = state.Settings;
        var hasTray = state.Tray is not null;

        var enabled = Ui.Switch(s.NotificationsEnabled, on => _state.Update(x => x with { NotificationsEnabled = on }), "Notify me about slowdowns");
        var test = Ui.Button("Send a test", IconData.Alert, "outlined", () => _state.SendTestNotification());
        var closeToTray = Ui.Switch(s.CloseToTray, on =>
        {
            _state.Update(x => x with { CloseToTray = on, StartMinimized = on && x.StartMinimized });
            SyncStartHidden();
        }, "Keep running in the notification area");
        closeToTray.IsEnabled = hasTray;
        _startHidden = Ui.Switch(s.StartMinimized, on => _state.Update(x => x with { StartMinimized = on }), "Start hidden in the notification area");

        var add = Ui.Button("Add rule", IconData.Add, "tonal", AddRule);
        var form = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        form.Children.Add(Ui.Text("When", "label"));
        form.Children.Add(_kind);
        form.Children.Add(_duration);
        form.Children.Add(Ui.Text("process", "label"));
        form.Children.Add(_process);
        form.Children.Add(_cooldown);
        form.Children.Add(add);
        foreach (var label in form.Children.OfType<TextBlock>())
        {
            label.VerticalAlignment = VerticalAlignment.Center;
        }

        _kind.SelectionChanged += (_, _) => _duration.IsEnabled = !IsInstant(SelectedKind());

        var trayHint = hasTray
            ? "Closing the window keeps tracepad recording. Quit from the icon's menu."
            : "Only available on Windows.";
        View = Ui.VStack(14,
            Ui.Row("Notify me about slowdowns", Ui.HStack(12, test, enabled),
                hasTray ? "Shown as Windows notifications while tracepad isn't in front, and inside the app otherwise." : "Shown inside tracepad."),
            Ui.Labeled("Alert rules", _rules),
            Ui.Labeled("Add a rule", form, "Process filters match any part of the name, for example \"chrome\"."),
            Ui.Divider(),
            Ui.Row("Keep running in the notification area", closeToTray, trayHint),
            Ui.Row("Start hidden in the notification area", _startHidden, "Useful together with a startup entry, so recording starts with Windows."));
        SyncStartHidden();
        RenderRules();
    }

    public Control View { get; }

    private static ComboBox Combo(IEnumerable<string> items, int selected, string name)
    {
        var combo = new ComboBox { ItemsSource = items.ToArray(), SelectedIndex = selected, MinWidth = 150 };
        Avalonia.Automation.AutomationProperties.SetName(combo, name);
        return combo;
    }

    private static bool IsInstant(EventKind kind) => kind is EventKind.ProcessStarted or EventKind.ProcessExited or EventKind.MemoryGrowth;

    private EventKind SelectedKind() => Kinds[Math.Max(0, _kind.SelectedIndex)].Kind;

    private void SyncStartHidden() => _startHidden.IsEnabled = _state.Tray is not null && _state.Settings.CloseToTray;

    private void AddRule()
    {
        if (_state.Settings.AlertRules.Count >= AlertRule.MaxRules)
        {
            _state.Toasts?.Show($"You can have up to {AlertRule.MaxRules} rules.", ToastKind.Warning);
            return;
        }

        var kind = SelectedKind();
        var rule = new AlertRule
        {
            Kind = kind,
            MinDurationSeconds = IsInstant(kind) ? 0 : Durations[Math.Max(0, _duration.SelectedIndex)].Seconds,
            ProcessFilter = _process.Text ?? "",
            CooldownMinutes = Cooldowns[Math.Max(0, _cooldown.SelectedIndex)].Minutes,
        }.Sanitized();
        if (kind is EventKind.ProcessStarted or EventKind.ProcessExited && rule.ProcessFilter.Length == 0)
        {
            _state.Toasts?.Show("Name a process for start and exit alerts, or every process would trigger one.", ToastKind.Warning);
            return;
        }

        _state.Update(s => s with { AlertRules = [.. s.AlertRules, rule] });
        _process.Text = "";
        RenderRules();
    }

    private void RenderRules()
    {
        _rules.Children.Clear();
        var rules = _state.Settings.AlertRules;
        if (rules.Count == 0)
        {
            _rules.Children.Add(Ui.Wrap("No rules yet, so tracepad won't notify you. Add one below.", "muted"));
            return;
        }

        foreach (var rule in rules)
        {
            var id = rule.Id;
            var toggle = Ui.Switch(rule.Enabled, on => Change(id, r => r with { Enabled = on }), "Enable rule: " + rule.Describe());
            var text = Ui.Wrap($"{rule.Describe()} · at most every {Every(rule.CooldownMinutes)}");
            text.VerticalAlignment = VerticalAlignment.Center;
            var remove = Ui.Button(null, IconData.Delete, null, () =>
            {
                _state.Update(s => s with { AlertRules = s.AlertRules.Where(r => r.Id != id).ToList() });
                RenderRules();
            }, "Delete rule");
            Avalonia.Automation.AutomationProperties.SetName(remove, "Delete rule: " + rule.Describe());
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
            row.Children.Add(toggle);
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            Grid.SetColumn(remove, 2);
            row.Children.Add(remove);
            _rules.Children.Add(new Border { Child = row, Padding = new Thickness(12, 6) }.Cls("row"));
        }
    }

    private static string Every(int minutes) => minutes % 60 == 0
        ? (minutes == 60 ? "hour" : $"{minutes / 60} hours")
        : $"{minutes} min";

    private void Change(string id, Func<AlertRule, AlertRule> change) =>
        _state.Update(s => s with { AlertRules = s.AlertRules.Select(r => r.Id == id ? change(r) : r).ToList() });
}
