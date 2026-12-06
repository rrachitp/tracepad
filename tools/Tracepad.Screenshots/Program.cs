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
using var state = new AppState(app, new DemoSource(), store: null, demo: true, autoStart: false);
for (var i = 0; i < 76; i++)
{
    state.Monitor.SampleOnce();
}

var window = new MainWindow(state) { Width = size.Item1, Height = size.Item2 };
window.Show();
Pump();

string[] pages = args.Length > 3 ? args[3].Split(',') : ["overview", "processes", "startup", "timeline", "settings"];
foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
{
    state.Update(s => s with { Appearance = s.Appearance with { Mode = mode, Motion = MotionPref.None } });
    foreach (var page in pages)
    {
        window.Navigate(page);
        if (page == "processes")
        {
            var list = window.GetLogicalDescendantsOfType<Avalonia.Controls.ListBox>().First();
            list.SelectedIndex = Math.Min(14, list.ItemCount - 1);
        }

        state.Monitor.SampleOnce();
        Pump();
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

internal static class LogicalExtensions
{
    public static IEnumerable<T> GetLogicalDescendantsOfType<T>(this Avalonia.LogicalTree.ILogical root) =>
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(root).OfType<T>();
}
