using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tracepad.App.Platform;
using Tracepad.Core.Settings;
using Tracepad.Core.Sources;
using Tracepad.Core.Storage;

namespace Tracepad.App;

public sealed partial class App : Application
{
    public static StartupOptions Options { get; set; } = new();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = Options.SettingsPath is { } path ? new SettingsStore(path) : new SettingsStore(SettingsStore.DefaultPath());
            var state = new AppState(this, SourceFactory.Create(Options.Demo), store, Options.Demo, history: CreateHistory(Options.Demo));
            var window = new MainWindow(state);
            var tray = TrayIconFactory.TryCreate();
            if (tray is null)
            {
                desktop.MainWindow = window;
            }
            else
            {
                Connect(desktop, state, window, tray);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Real history lives in local app data; demo mode gets a seeded copy in a temporary folder.</summary>
    internal static HistoryStore? CreateHistory(bool demo)
    {
        try
        {
            if (!demo)
            {
                return new HistoryStore(HistoryStore.DefaultDirectory());
            }

            var dir = Path.Combine(Path.GetTempPath(), "tracepad-demo-history", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var store = new HistoryStore(dir);
            store.Clear();
            DemoHistory.Seed(store);
            return store;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Connect(IClassicDesktopStyleApplicationLifetime desktop, AppState state, MainWindow window, ITrayIcon tray)
    {
        state.Tray = tray;
        window.DisposeStateOnClose = false;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        tray.OpenRequested += (_, _) => window.ShowFromTray();
        tray.NotificationClicked += (_, _) => window.ShowFromTray("timeline");
        tray.PauseToggled += (_, _) => state.SetPaused(!state.Monitor.IsPaused);
        tray.QuitRequested += (_, _) =>
        {
            window.AllowClose();
            desktop.Shutdown();
        };
        window.Closed += (_, _) => desktop.Shutdown();
        desktop.Exit += (_, _) =>
        {
            tray.Dispose();
            state.Dispose();
        };

        if (state.Settings.CloseToTray && state.Settings.StartMinimized)
        {
            state.SetBackground(true);
        }
        else
        {
            desktop.MainWindow = window;
        }
    }
}

public sealed record StartupOptions(bool Demo = false, string? SettingsPath = null)
{
    public static StartupOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var demo = false;
        string? settings = null;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--demo":
                    demo = true;
                    break;
                case "--settings" when i + 1 < args.Count:
                    settings = args[++i];
                    break;
            }
        }

        return new StartupOptions(demo, settings);
    }
}
