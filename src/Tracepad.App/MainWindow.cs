using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Tracepad.App.Kit;
using Tracepad.App.Pages;
using Tracepad.Theme;

namespace Tracepad.App;

public sealed class MainWindow : Window
{
    private static readonly string[] PageKeys = ["overview", "processes", "startup", "timeline", "settings"];
    private readonly AppState _state;
    private readonly Dictionary<string, IPage> _pages;
    private readonly ContentControl _host = new();
    private readonly NavRail _rail;
    private readonly Button _themeToggle;
    private readonly Grid _titleBar;
    private IPage _current;
    private bool _quitting;

    public MainWindow(AppState state)
    {
        _state = state;
        Title = state.Demo ? "tracepad (demo)" : "tracepad";
        Width = 1320;
        Height = 860;
        MinWidth = 900;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://tracepad/Assets/icon.png")));
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or InvalidOperationException)
        {
        }

        this.Res(BackgroundProperty, "b.window");

        var toasts = new ToastHost();
        var dialogs = new DialogHost();
        state.Toasts = toasts;
        state.Dialogs = dialogs;

        var pages = new IPage[]
        {
            new OverviewPage(state, Navigate),
            new ProcessesPage(state),
            new StartupPage(state),
            new TimelinePage(state),
            new SettingsPage(state),
        };
        _pages = pages.ToDictionary(p => p.Key);

        _themeToggle = Ui.Button(null, IconData.Moon, null, state.ToggleTheme, "Toggle light and dark (Ctrl+T)");
        _rail = new NavRail(
        [
            new NavEntry("overview", "Overview", IconData.Gauge, IconData.GaugeFilled),
            new NavEntry("processes", "Processes", IconData.AppsList, IconData.AppsListFilled),
            new NavEntry("startup", "Startup", IconData.Rocket, IconData.RocketFilled),
            new NavEntry("timeline", "Timeline", IconData.Timeline, IconData.TimelineFilled),
            new NavEntry("settings", "Settings", IconData.Settings, IconData.SettingsFilled),
        ], _themeToggle);
        _rail.Selected += (_, key) => Navigate(key);

        _titleBar = BuildTitleBar();
        var main = new DockPanel();
        DockPanel.SetDock(_titleBar, Dock.Top);
        main.Children.Add(_titleBar);
        var body = new DockPanel();
        DockPanel.SetDock(_rail, Dock.Left);
        body.Children.Add(_rail);
        var pageSurface = new Border { Child = _host, ClipToBounds = true };
        body.Children.Add(pageSurface);
        main.Children.Add(body);

        var root = new Panel();
        root.Children.Add(main);
        root.Children.Add(toasts);
        root.Children.Add(dialogs);
        Content = root;

        _current = _pages.GetValueOrDefault(state.Settings.LastPage) ?? pages[0];
        Navigate(_current.Key);
        state.Ticked += (_, snapshot) => _current.OnTick(snapshot);
        state.Theme.Changed += (_, _) => ApplyTheme();
        ApplyTheme();
        KeyDown += OnKeyDown;
        Closing += OnClosingWindow;
        state.IsWindowActive = () => IsVisible && IsActive && WindowState != WindowState.Minimized;
    }

    /// <summary>When false (the app manages the state's lifetime), closing the window doesn't dispose the state.</summary>
    public bool DisposeStateOnClose { get; set; } = true;

    /// <summary>Lets the window close for real instead of hiding to the tray.</summary>
    public void AllowClose() => _quitting = true;

    public void ShowFromTray(string? page = null)
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        _state.SetBackground(false);
        if (page is not null)
        {
            Navigate(page);
        }
    }

    private void OnClosingWindow(object? sender, WindowClosingEventArgs e)
    {
        _state.Update(s => s with { LastPage = _current.Key });
        if (_quitting || !_state.Settings.CloseToTray || _state.Tray is null)
        {
            return;
        }

        e.Cancel = true;
        Hide();
        _state.SetBackground(true);
        if (!_state.Settings.TrayHintShown)
        {
            _state.Tray.Notify("tracepad is still running", "It keeps recording in the notification area. Right-click the icon to quit.", false);
            _state.Update(s => s with { TrayHintShown = true });
        }
    }

    public IPage CurrentPage => _current;

    private Grid BuildTitleBar()
    {
        var bar = new Grid { Height = 36, ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), IsVisible = false };
        var icon = new Image { Width = 16, Height = 16, Margin = new Thickness(16, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        try
        {
            icon.Source = new Bitmap(AssetLoader.Open(new Uri("avares://tracepad/Assets/icon.png")));
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or InvalidOperationException)
        {
        }

        bar.Children.Add(icon);
        var title = Ui.Text(Title, "caption");
        Grid.SetColumn(title, 1);
        bar.Children.Add(title);
        bar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                if (e.ClickCount == 2)
                {
                    WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                }
                else
                {
                    BeginMoveDrag(e);
                }
            }
        };
        if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            bar.IsVisible = true;
        }

        return bar;
    }

    public void Navigate(string key)
    {
        if (!_pages.TryGetValue(key, out var page))
        {
            return;
        }

        _current = page;
        _host.Content = page.View;
        _rail.Select(key);
        page.OnShown();
    }

    private void ApplyTheme()
    {
        var effective = _state.Theme.Effective;
        _themeToggle.Content = Ui.Icon(effective.IsDark ? IconData.Sun : IconData.Moon, 20);
        _rail.SetMotion(_state.Theme.Tokens.BaseDuration);
        TransparencyLevelHint = effective.Surface == SurfaceStyle.Mica
            ? [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None]
            : [WindowTransparencyLevel.None];
        _current.OnShown();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.T)
        {
            _state.ToggleTheme();
            e.Handled = true;
        }
        else if (ctrl && e.Key is >= Key.D1 and <= Key.D5)
        {
            Navigate(PageKeys[e.Key - Key.D1]);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.F)
        {
            Navigate("processes");
            ((ProcessesPage)_pages["processes"]).FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.F5 && _current is StartupPage startup)
        {
            startup.Reload();
            e.Handled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (DisposeStateOnClose)
        {
            _state.Dispose();
        }
    }
}
