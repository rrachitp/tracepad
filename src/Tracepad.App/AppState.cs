using Avalonia;
using Avalonia.Platform;
using Avalonia.Threading;
using Tracepad.App.Kit;
using Tracepad.App.Platform;
using Tracepad.Core;
using Tracepad.Core.Analysis;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Settings;
using Tracepad.Core.Storage;
using Tracepad.Theme;

namespace Tracepad.App;

public sealed class AppState : IDisposable
{
    private readonly SettingsStore? _store;
    private IDisposable? _saveTimer;
    private int _tickQueued;
    private DateTimeOffset _lastTooltip;
    private bool _background;

    public AppState(Application app, ISystemSource source, SettingsStore? store, bool demo, bool autoStart = true, HistoryStore? history = null)
    {
        _store = store;
        Settings = (store?.Load() ?? new AppSettings()).Sanitized();
        Demo = demo;
        Monitor = new SystemMonitor(source, Settings.SampleIntervalMs, Settings.HistoryMinutes * 60, Settings.ToDetectorOptions());
        Theme = new ThemeService(app, Settings.Appearance, OsThemeSignals.Read(app));
        Monitor.Updated += (_, _) =>
        {
            if (Interlocked.Exchange(ref _tickQueued, 1) == 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    Interlocked.Exchange(ref _tickQueued, 0);
                    Ticked?.Invoke(this, Monitor.Latest);
                });
            }
        };
        if (history is not null)
        {
            History = new HistoryRecorder(Monitor, history, Settings.HistoryDays);
        }

        Monitor.SetAlertRules(Settings.AlertRules);
        Monitor.AlertRaised += (_, alert) => Dispatcher.UIThread.Post(() => OnAlert(alert));
        Ticked += (_, snapshot) => UpdateTooltip(snapshot);
        Monitor.SampleFailed += (_, ex) => Dispatcher.UIThread.Post(() => Toasts?.Show("Sampling failed: " + ex.Message, ToastKind.Error));
        if (app.PlatformSettings is { } platform)
        {
            platform.ColorValuesChanged += (_, _) => Dispatcher.UIThread.Post(() => Theme.UpdateOs(OsThemeSignals.Read(app)));
        }

        if (autoStart)
        {
            Monitor.Start();
        }
    }

    public SystemMonitor Monitor { get; }

    public ThemeService Theme { get; }

    public AppSettings Settings { get; private set; }

    public bool Demo { get; }

    public ToastHost? Toasts { get; set; }

    public DialogHost? Dialogs { get; set; }

    public ITrayIcon? Tray { get; set; }

    public HistoryRecorder? History { get; }

    public Func<bool>? IsWindowActive { get; set; }

    public bool InBackground => _background;

    public event EventHandler<Snapshot>? Ticked;

    public event EventHandler? PauseChanged;

    public event EventHandler<Alert>? AlertShown;

    public void SetPaused(bool paused)
    {
        Monitor.IsPaused = paused;
        Tray?.SetPaused(paused);
        PauseChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>While the window is hidden in the tray, sample at most every 2 seconds to save power.</summary>
    public void SetBackground(bool hidden)
    {
        _background = hidden;
        Monitor.IntervalMs = hidden ? Math.Max(Settings.SampleIntervalMs, 2000) : Settings.SampleIntervalMs;
    }

    /// <summary>Shows an alert as a Windows notification when the window isn't in front, otherwise as an in-app toast.</summary>
    public void OnAlert(Alert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        if (!Settings.NotificationsEnabled)
        {
            return;
        }

        AlertShown?.Invoke(this, alert);
        var active = IsWindowActive?.Invoke() ?? false;
        if (!active && Tray is { SupportsNotifications: true } tray && tray.Notify(alert.Title, alert.Message, alert.Event.Severity >= EventSeverity.Warning))
        {
            return;
        }

        Toasts?.Show($"{alert.Title}. {alert.Message}", ToastKind.Warning);
    }

    public bool SendTestNotification()
    {
        var shown = Tray is { SupportsNotifications: true } tray && tray.Notify("tracepad test notification", "Notifications are working. You'll see alerts like this when a rule matches.", false);
        if (!shown)
        {
            Toasts?.Show("This system can't show desktop notifications, so alerts appear inside tracepad instead.", ToastKind.Info);
        }

        return shown;
    }

    private void UpdateTooltip(Snapshot snapshot)
    {
        if (Tray is null || snapshot.System.Timestamp - _lastTooltip < TimeSpan.FromSeconds(2))
        {
            return;
        }

        _lastTooltip = snapshot.System.Timestamp;
        var s = snapshot.System;
        var gpu = s.GpuPercent is { } g ? $" · GPU {Format.Percent(g)}" : "";
        Tray.SetTooltip(Monitor.IsPaused ? "tracepad · paused" : $"tracepad · CPU {Format.Percent(s.CpuPercent)} · Memory {Format.Percent(s.MemoryPercent)}{gpu}");
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var before = Settings;
        Settings = change(Settings).Sanitized();
        if (Settings.Appearance != before.Appearance)
        {
            Theme.Update(Settings.Appearance);
        }

        if (Settings.SampleIntervalMs != before.SampleIntervalMs)
        {
            SetBackground(_background);
        }

        if (History is not null && Settings.HistoryDays != before.HistoryDays)
        {
            History.KeepDays = Settings.HistoryDays;
        }

        if (!Settings.AlertRules.SequenceEqual(before.AlertRules))
        {
            Monitor.SetAlertRules(Settings.AlertRules);
        }

        if (Settings.HistoryMinutes != before.HistoryMinutes || Settings.SampleIntervalMs != before.SampleIntervalMs)
        {
            Monitor.SetHistorySeconds(Settings.HistoryMinutes * 60);
        }

        Monitor.Detector.Options = Settings.ToDetectorOptions();
        ScheduleSave();
    }

    public void ToggleTheme() => Update(s => s with { Appearance = s.Appearance with { Mode = Theme.Effective.IsDark ? ThemeMode.Light : ThemeMode.Dark } });

    private void ScheduleSave()
    {
        if (_store is null)
        {
            return;
        }

        _saveTimer?.Dispose();
        _saveTimer = DispatcherTimer.RunOnce(Save, TimeSpan.FromMilliseconds(400));
    }

    public void Save()
    {
        if (_store is not null && !_store.Save(Settings))
        {
            Toasts?.Show("Settings could not be saved.", ToastKind.Warning);
        }
    }

    public void Dispose()
    {
        _saveTimer?.Dispose();
        Save();
        Monitor.Stop();
        History?.Dispose();
        Monitor.Dispose();
    }
}
