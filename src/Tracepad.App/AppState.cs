using Avalonia;
using Avalonia.Platform;
using Avalonia.Threading;
using Tracepad.App.Kit;
using Tracepad.App.Platform;
using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Settings;
using Tracepad.Theme;

namespace Tracepad.App;

public sealed class AppState : IDisposable
{
    private readonly SettingsStore? _store;
    private IDisposable? _saveTimer;
    private int _tickQueued;

    public AppState(Application app, ISystemSource source, SettingsStore? store, bool demo, bool autoStart = true)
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

    public event EventHandler<Snapshot>? Ticked;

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
            Monitor.IntervalMs = Settings.SampleIntervalMs;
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
        Monitor.Dispose();
    }
}
