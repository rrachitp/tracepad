using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Tracepad.App;
using Tracepad.Core.Sources;
using Tracepad.Theme;

var output = args.Length > 0 ? args[0] : Path.Combine("docs", "screenshots");
var size = args.Length > 2 ? (int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)) : (1320, 860);
Directory.CreateDirectory(output);

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHarfBuzz()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var app = Application.Current!;
using var state = new AppState(app, new DemoSource(), store: null, demo: true, autoStart: false, history: App.CreateHistory(demo: true));
state.Tray = new PreviewTray();
for (var i = 0; i < 76; i++)
{
    state.Monitor.SampleOnce();
}

var window = new MainWindow(state) { Width = size.Item1, Height = size.Item2 };
window.Show();
Pump();

string[] pages = args.Length > 3 ? args[3].Split(',') : ["overview", "processes", "startup", "timeline-week", "settings"];
foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
{
    state.Update(s => s with { Appearance = s.Appearance with { Mode = mode, Motion = MotionPref.None } });
    foreach (var page in pages)
    {
        window.Navigate(page.Replace("-week", "", StringComparison.Ordinal).Replace("-end", "", StringComparison.Ordinal));
        if (page == "timeline-week")
        {
            window.GetLogicalDescendantsOfType<Avalonia.Controls.RadioButton>().Single(r => (string?)r.Content == "Last 7 days").IsChecked = true;
        }

        if (page == "processes")
        {
            var list = window.GetLogicalDescendantsOfType<Avalonia.Controls.ListBox>().First();
            list.SelectedIndex = Math.Min(14, list.ItemCount - 1);
        }

        state.Monitor.SampleOnce();
        Pump();
        if (page.EndsWith("-end", StringComparison.Ordinal))
        {
            var scroller = window.GetLogicalDescendantsOfType<Avalonia.Controls.ScrollViewer>().First(v => v.IsEffectivelyVisible);
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            Pump();
        }

        var frame = window.CaptureRenderedFrame();
        var file = Path.Combine(output, $"{page}-{mode.ToString().ToLowerInvariant()}.png");
#pragma warning disable CS0618
        frame?.Save(file);
#pragma warning restore CS0618
        Console.WriteLine(file);
    }
}

static void Pump()
{
    for (var i = 0; i < 6; i++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }
}

/// <summary>Stands in for the Windows notification-area icon so Settings shows what Windows users see.</summary>
internal sealed class PreviewTray : Tracepad.App.Platform.ITrayIcon
{
    public event EventHandler? OpenRequested { add { } remove { } }

    public event EventHandler? PauseToggled { add { } remove { } }

    public event EventHandler? QuitRequested { add { } remove { } }

    public event EventHandler? NotificationClicked { add { } remove { } }

    public bool SupportsNotifications => true;

    public void SetTooltip(string text)
    {
    }

    public void SetPaused(bool paused)
    {
    }

    public bool Notify(string title, string message, bool warning) => true;

    public void Dispose()
    {
    }
}

internal static class LogicalExtensions
{
    public static IEnumerable<T> GetLogicalDescendantsOfType<T>(this Avalonia.LogicalTree.ILogical root) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<T>();
}
