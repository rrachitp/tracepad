using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Tracepad.App;
using Tracepad.App.Platform;
using Tracepad.Core.Analysis;
using Tracepad.Core.Sources;

namespace Tracepad.Tests.Ui;

internal sealed class FakeTray : ITrayIcon
{
    public List<(string Title, string Message)> Notifications { get; } = [];

    public string Tooltip { get; private set; } = "";

    public bool Paused { get; private set; }

    public event EventHandler? OpenRequested;

    public event EventHandler? PauseToggled;

    public event EventHandler? QuitRequested;

    public event EventHandler? NotificationClicked;

    public bool SupportsNotifications => true;

    public void SetTooltip(string text) => Tooltip = text;

    public void SetPaused(bool paused) => Paused = paused;

    public bool Notify(string title, string message, bool warning)
    {
        Notifications.Add((title, message));
        return true;
    }

    public void RaiseOpen() => OpenRequested?.Invoke(this, EventArgs.Empty);

    public void RaisePause() => PauseToggled?.Invoke(this, EventArgs.Empty);

    public void RaiseQuit() => QuitRequested?.Invoke(this, EventArgs.Empty);

    public void RaiseClick() => NotificationClicked?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
    }
}

public sealed class TrayTests
{
    [AvaloniaFact]
    public void AlertsGoToTheTrayWhenTheWindowIsHiddenAndToToastsOtherwise()
    {
        using var state = new AppState(Application.Current!, new DemoSource(), null, demo: true, autoStart: false);
        var tray = new FakeTray();
        state.Tray = tray;
        var active = false;
        state.IsWindowActive = () => active;
        var e = MakeEvent();
        state.OnAlert(new Alert(new AlertRule(), e, "High CPU usage", "Detail"));
        Assert.Single(tray.Notifications);

        active = true;
        state.OnAlert(new Alert(new AlertRule(), e, "High CPU usage", "Detail"));
        Assert.Single(tray.Notifications);

        active = false;
        state.Update(s => s with { NotificationsEnabled = false });
        state.OnAlert(new Alert(new AlertRule(), e, "High CPU usage", "Detail"));
        Assert.Single(tray.Notifications);
    }

    [AvaloniaFact]
    public void PauseAndTooltipFollowTheMonitor()
    {
        using var state = new AppState(Application.Current!, new DemoSource(), null, demo: true, autoStart: false);
        var tray = new FakeTray();
        state.Tray = tray;
        state.SetPaused(true);
        Assert.True(tray.Paused);
        Assert.True(state.Monitor.IsPaused);
        state.SetPaused(false);
        for (var i = 0; i < 5; i++)
        {
            state.Monitor.SampleOnce();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.StartsWith("tracepad · CPU", tray.Tooltip, StringComparison.Ordinal);
        Assert.True(tray.Tooltip.Length < 128);
    }

    [AvaloniaFact]
    public void BackgroundModeSlowsSamplingAndRestoresIt()
    {
        using var state = new AppState(Application.Current!, new DemoSource(), null, demo: true, autoStart: false);
        state.SetBackground(true);
        Assert.Equal(2000, state.Monitor.IntervalMs);
        state.SetBackground(false);
        Assert.Equal(state.Settings.SampleIntervalMs, state.Monitor.IntervalMs);
    }

    [AvaloniaFact]
    public void ClosingToTrayHidesTheWindowAndOpenShowsIt()
    {
        var state = new AppState(Application.Current!, new DemoSource(), null, demo: true, autoStart: false);
        var tray = new FakeTray();
        state.Tray = tray;
        state.Update(s => s with { CloseToTray = true });
        var window = new MainWindow(state) { DisposeStateOnClose = false };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsVisible);
        Assert.True(state.InBackground);
        Assert.Single(tray.Notifications);

        window.ShowFromTray("timeline");
        Assert.True(window.IsVisible);
        Assert.Equal("timeline", window.CurrentPage.Key);
        Assert.False(state.InBackground);

        window.AllowClose();
        window.Close();
        state.Dispose();
    }

    [Fact]
    public void NotifyIconDataMatchesTheWindowsLayout()
    {
#pragma warning disable CA1416
        Assert.Equal(Environment.Is64BitProcess ? 976 : 956, WindowsTrayIcon.DataSize);
#pragma warning restore CA1416
    }

    private static TimelineEvent MakeEvent()
    {
        var detector = new SlowdownDetector();
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 10; i++)
        {
            detector.Observe(new Tracepad.Core.Model.Snapshot(
                new Tracepad.Core.Model.SystemStats(t0.AddSeconds(i), 99, 100, 40, 0, 0, null, 0, 0, 0, 0), [], [], []));
        }

        return detector.Events[0];
    }
}
