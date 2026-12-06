using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tracepad.App.Kit;
using Tracepad.Core.Model;
using Tracepad.Core.Settings;
using Tracepad.Theme;

namespace Tracepad.App.Pages;

public sealed class SettingsPage : IPage
{
    private readonly AppState _state;
    private readonly StackPanel _mode;
    private readonly TextBlock _modeNote = Ui.Text("", "caption");
    private readonly WrapPanel _swatches = new() { Orientation = Orientation.Horizontal };
    private readonly TextBox _hex = new() { Width = 120, PlaceholderText = "#2563EB" };
    private readonly CheckBox _windowsAccent = new() { Content = "Use my Windows accent colour" };
    private readonly WrapPanel _preview = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel _seriesPreview = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly TextBlock _surfaceNote = Ui.Wrap("", "caption");
    private readonly TextBlock _textScaleValue = Ui.Text("", "num");
    private readonly TextBlock _historySize = Ui.Text("", "num");
    private bool _syncing;

    public SettingsPage(AppState state)
    {
        _state = state;
        var a = state.Settings.Appearance;

        _mode = Ui.Segmented<ThemeMode>([(ThemeMode.Light, "Light"), (ThemeMode.Dark, "Dark"), (ThemeMode.System, "Auto")], a.Mode,
            v => SetAppearance(p => p with { Mode = v }), "Theme");
        foreach (var preset in AppearancePrefs.Presets)
        {
            _swatches.Children.Add(Swatch(preset));
        }

        _hex.Text = a.SeedSource == SeedSource.Custom ? a.Seed : "";
        _hex.TextChanged += (_, _) =>
        {
            if (!_syncing && AppearancePrefs.TryParseHex(_hex.Text, out var argb) && (_hex.Text?.Trim().TrimStart('#').Length ?? 0) == 6)
            {
                SetAppearance(p => p with { Seed = AppearancePrefs.ToHex(argb), SeedSource = SeedSource.Custom });
            }
        };
        Avalonia.Automation.AutomationProperties.SetName(_hex, "Custom colour as hex");
        _windowsAccent.IsCheckedChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            SetAppearance(p => p with { SeedSource = _windowsAccent.IsChecked == true ? SeedSource.WindowsAccent : SeedSource.Preset });
        };

        var style = Ui.Segmented<PaletteStyle>(
            [(PaletteStyle.Tonal, "Tonal"), (PaletteStyle.Vibrant, "Vibrant"), (PaletteStyle.Neutral, "Muted"), (PaletteStyle.Expressive, "Expressive"),
             (PaletteStyle.Fidelity, "Faithful"), (PaletteStyle.Monochrome, "Mono")],
            a.Style, v => SetAppearance(p => p with { Style = v }), "Palette style");
        var surface = Ui.Segmented<SurfaceStyle>([(SurfaceStyle.Solid, "Solid"), (SurfaceStyle.Mica, "Mica")], a.Surface,
            v => SetAppearance(p => p with { Surface = v }), "Window background");

        var custom = Ui.HStack(12, Ui.Text("Custom", "label"), _hex);
        var appearance = Ui.VStack(18,
            Ui.Labeled("Theme", Ui.VStack(6, _mode, _modeNote)),
            Ui.Labeled("Accent colour", Ui.VStack(10, _swatches, custom, _windowsAccent)),
            Ui.Labeled("Palette style", style, "Every colour in the app is generated from the accent with Material You's colour science."),
            Ui.Labeled("Generated palette", _preview),
            Ui.Labeled("Chart colours", _seriesPreview),
            Ui.Labeled("Window background", Ui.VStack(6, surface, _surfaceNote)));

        var contrast = Ui.Segmented<ContrastPref>([(ContrastPref.System, "Auto"), (ContrastPref.Standard, "Standard"), (ContrastPref.Medium, "Medium"), (ContrastPref.High, "High")],
            a.Contrast, v => SetAppearance(p => p with { Contrast = v }), "Contrast");
        var motion = Ui.Segmented<MotionPref>([(MotionPref.System, "Auto"), (MotionPref.Full, "Full"), (MotionPref.Reduced, "Reduced"), (MotionPref.None, "Off")],
            a.Motion, v => SetAppearance(p => p with { Motion = v }), "Motion");
        var density = Ui.Segmented<Density>([(Density.Compact, "Compact"), (Density.Comfortable, "Comfortable"), (Density.Spacious, "Spacious")],
            a.Density, v => SetAppearance(p => p with { Density = v }), "Density");
        var vision = new ComboBox
        {
            ItemsSource = new[] { "Default colours", "Red-weak (protan)", "Green-weak (deutan)", "Blue-weak (tritan)" },
            SelectedIndex = (int)a.ColorVision,
            Width = 220,
        };
        Avalonia.Automation.AutomationProperties.SetName(vision, "Colour vision");
        vision.SelectionChanged += (_, _) => SetAppearance(p => p with { ColorVision = (ColorVision)Math.Max(0, vision.SelectedIndex) });
        var textScale = new Slider { Minimum = 0.875, Maximum = 1.5, Value = a.TextScale, Width = 220, TickFrequency = 0.125, IsSnapToTickEnabled = true };
        Avalonia.Automation.AutomationProperties.SetName(textScale, "Text size");
        textScale.ValueChanged += (_, e) => SetAppearance(p => p with { TextScale = e.NewValue });
        _textScaleValue.Text = $"{a.TextScale:P0}";
        _textScaleValue.MinWidth = 48;
        var transparency = Ui.Switch(a.Transparency == TransparencyPref.Reduced, on => SetAppearance(p => p with { Transparency = on ? TransparencyPref.Reduced : TransparencyPref.System }), "Reduce transparency");
        var focus = Ui.Switch(a.BoldFocus, on => SetAppearance(p => p with { BoldFocus = on }), "Bold focus ring");

        var accessibility = Ui.VStack(14,
            Ui.Labeled("Contrast", contrast, "Auto follows Windows high-contrast settings."),
            Ui.Labeled("Motion", motion, "Auto follows Windows animation settings."),
            Ui.Labeled("Density", density),
            Ui.Row("Text size", Ui.HStack(10, textScale, _textScaleValue)),
            Ui.Row("Colour vision", vision, "Changes status and chart colours. Statuses also always show an icon and a word."),
            Ui.Row("Reduce transparency", transparency, "Always use a solid window background."),
            Ui.Row("Bold focus ring", focus, "A thicker outline around the focused control."));

        var s = state.Settings;
        var interval = Ui.Segmented<int>([(500, "0.5 s"), (1000, "1 s"), (2000, "2 s"), (5000, "5 s")], s.SampleIntervalMs,
            v => _state.Update(x => x with { SampleIntervalMs = v }), "Sampling interval");
        var history = Ui.Segmented<int>([(5, "5 min"), (10, "10 min"), (30, "30 min"), (60, "60 min")], s.HistoryMinutes,
            v => _state.Update(x => x with { HistoryMinutes = v }), "History length");
        var cpuAlert = Ui.Segmented<double>([(75.0, "75%"), (85.0, "85%"), (95.0, "95%")], s.CpuAlertPercent,
            v => _state.Update(x => x with { CpuAlertPercent = v }), "High CPU threshold");
        var memAlert = Ui.Segmented<double>([(80.0, "80%"), (90.0, "90%"), (95.0, "95%")], s.MemoryAlertPercent,
            v => _state.Update(x => x with { MemoryAlertPercent = v }), "High memory threshold");
        var lifecycle = Ui.Switch(s.ShowLifecycleEvents, on => _state.Update(x => x with { ShowLifecycleEvents = on }), "Record process starts and exits");
        var confirm = Ui.Switch(s.ConfirmEndTask, on => _state.Update(x => x with { ConfirmEndTask = on }), "Confirm before ending a task");
        var savedDays = Ui.Segmented<int>([(0, "Off"), (1, "1 day"), (7, "7 days"), (30, "30 days")], s.HistoryDays,
            v => _state.Update(x => x with { HistoryDays = v }), "Save history for");
        var clearHistory = Ui.Button("Clear", IconData.Delete, "outlined", () => _ = ClearHistoryAsync());
        var monitoring = Ui.VStack(14,
            Ui.Row("Sample every", interval),
            Ui.Row("Show live history for", history),
            Ui.Row("Save history for", savedDays, "Minute summaries and slowdowns are kept on this PC so the timeline survives restarts."),
            Ui.Row("Saved history", Ui.HStack(12, _historySize, clearHistory)),
            Ui.Row("High CPU alert at", cpuAlert, "A slowdown is recorded when overall CPU stays above this for 5 seconds."),
            Ui.Row("High memory alert at", memAlert),
            Ui.Row("Record process starts and exits", lifecycle),
            Ui.Row("Confirm before ending a task", confirm));

        var reset = Ui.Button("Reset appearance", IconData.Reset, "outlined", () =>
        {
            _state.Update(x => x with { Appearance = new AppearancePrefs() });
            _state.Toasts?.Show("Appearance reset. Reopen Settings to see the defaults selected.", ToastKind.Info);
        });
        var about = Ui.VStack(10,
            Ui.Wrap($"tracepad {typeof(SettingsPage).Assembly.GetName().Version?.ToString(3)} · MIT licence · © 2026 rrachitp"),
            Ui.Wrap("Everything stays on this PC. tracepad never connects to the network.", "muted"),
            Ui.Wrap("Shortcuts: Ctrl+1–5 switch pages · Ctrl+T toggles light and dark · Ctrl+F searches processes · Delete ends the selected process · F5 refreshes startup apps.", "caption"),
            reset);

        var content = Ui.VStack(16,
            Ui.PageHeader("Settings", "Changes apply right away and are saved automatically."),
            Ui.Card(appearance, "Appearance", Ui.Icon(IconData.Color, 20).Res(PathIcon.ForegroundProperty, "b.on-surface-variant")),
            Ui.Card(accessibility, "Accessibility", Ui.Icon(IconData.Accessibility, 20).Res(PathIcon.ForegroundProperty, "b.on-surface-variant")),
            Ui.Card(monitoring, "Monitoring", Ui.Icon(IconData.Pulse, 20).Res(PathIcon.ForegroundProperty, "b.on-surface-variant")),
            Ui.Card(new NotificationSettings(state).View, "Notifications and background",
                Ui.Icon(IconData.Alert, 20).Res(PathIcon.ForegroundProperty, "b.on-surface-variant")),
            Ui.Card(about, "About", Ui.Icon(IconData.Info, 20).Res(PathIcon.ForegroundProperty, "b.on-surface-variant")));
        content.MaxWidth = 920;
        content.HorizontalAlignment = HorizontalAlignment.Left;
        View = Ui.Page(content);
        _state.Theme.Changed += (_, _) => Sync();
        Sync();
    }

    public string Key => "settings";

    public Control View { get; }

    public void OnTick(Snapshot snapshot)
    {
    }

    public void OnShown()
    {
        Sync();
        RefreshHistorySize();
    }

    private void RefreshHistorySize()
    {
        var store = _state.History?.Store;
        _historySize.Text = store is null ? "Not available" : Core.Format.Bytes(store.SizeBytes());
        _historySize.VerticalAlignment = VerticalAlignment.Center;
    }

    private async Task ClearHistoryAsync()
    {
        if (_state.History is not { } recorder || _state.Dialogs is not { } dialogs)
        {
            return;
        }

        if (await dialogs.ConfirmAsync("Clear saved history?", "Minute summaries and slowdowns saved on this PC will be deleted. " +
                "The current session stays on screen.", "Clear history", destructive: true))
        {
            recorder.Store.Clear();
            RefreshHistorySize();
            _state.Toasts?.Show("Saved history cleared.", ToastKind.Success);
        }
    }

    private void SetAppearance(Func<AppearancePrefs, AppearancePrefs> change)
    {
        if (_syncing)
        {
            return;
        }

        _state.Update(s => s with { Appearance = change(s.Appearance) });
    }

    private Button Swatch(AccentPreset preset)
    {
        _ = AppearancePrefs.TryParseHex(preset.Hex, out var argb);
        var check = Ui.Icon("M9 16.2 4.8 12l-1.4 1.4L9 19 21 7l-1.4-1.4z", 16);
        check.Foreground = Brushes.White;
        var dot = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromUInt32(argb)), Child = check };
        var ring = new Border { Padding = new Thickness(3), CornerRadius = new CornerRadius(19), BorderThickness = new Thickness(2), Child = dot };
        var button = new Button { Content = ring, Padding = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 6, 6), Tag = preset.Hex, CornerRadius = new CornerRadius(20) };
        ToolTip.SetTip(button, preset.Name);
        Avalonia.Automation.AutomationProperties.SetName(button, preset.Name + " accent");
        button.Click += (_, _) => SetAppearance(p => p with { Seed = preset.Hex, SeedSource = SeedSource.Preset });
        return button;
    }

    private void Sync()
    {
        _syncing = true;
        try
        {
            var prefs = _state.Settings.Appearance;
            var effective = _state.Theme.Effective;
            Ui.SelectSegment(_mode, prefs.Mode);
            _modeNote.Text = $"Following your system: {(effective.IsDark ? "dark" : "light")}.";
            _modeNote.IsVisible = prefs.Mode == ThemeMode.System;
            foreach (var button in _swatches.Children.OfType<Button>())
            {
                var selected = prefs.SeedSource == SeedSource.Preset && string.Equals((string?)button.Tag, prefs.Seed, StringComparison.OrdinalIgnoreCase);
                var ring = (Border)button.Content!;
                ring.BorderBrush = selected ? new SolidColorBrush(_state.Theme["on-surface"]) : Brushes.Transparent;
                ((Border)ring.Child!).Child!.IsVisible = selected;
            }

            var osAccent = _state.Theme.Os.AccentArgb;
            _windowsAccent.IsEnabled = osAccent is not null;
            _windowsAccent.IsChecked = prefs.SeedSource == SeedSource.WindowsAccent;
            ToolTip.SetTip(_windowsAccent, osAccent is null ? "No system accent colour is available." : null);
            _surfaceNote.Text = effective.SurfaceNote ?? "Mica lets your desktop wallpaper tint the window on Windows 11.";
            _textScaleValue.Text = $"{prefs.TextScale:P0}";
            BuildPreview();
        }
        finally
        {
            _syncing = false;
        }
    }

    private void BuildPreview()
    {
        _preview.Children.Clear();
        (string Label, string Bg, string Fg)[] roles =
        [
            ("Primary", "b.primary", "b.on-primary"), ("Container", "b.primary-container", "b.on-primary-container"),
            ("Secondary", "b.secondary-container", "b.on-secondary-container"), ("Tertiary", "b.tertiary-container", "b.on-tertiary-container"),
            ("Surface", "b.surface-container-highest", "b.on-surface"), ("Error", "b.danger", "b.on-danger"),
            ("Success", "b.success", "b.on-success"), ("Warning", "b.warning", "b.on-warning"),
        ];
        foreach (var (label, bg, fg) in roles)
        {
            var text = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                .Cls("caption").Res(TextBlock.ForegroundProperty, fg);
            var chip = new Border { Width = 92, Height = 44, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 8, 8), Child = text }
                .Res(Border.BackgroundProperty, bg);
            _preview.Children.Add(chip);
        }

        _seriesPreview.Children.Clear();
        string[] names = ["CPU", "Memory", "Disk", "Network", "GPU"];
        for (var i = 0; i < names.Length; i++)
        {
            var dot = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7) }.Res(Border.BackgroundProperty, "b.series" + i);
            _seriesPreview.Children.Add(Ui.HStack(6, dot, Ui.Text(names[i], "caption")));
        }
    }
}
