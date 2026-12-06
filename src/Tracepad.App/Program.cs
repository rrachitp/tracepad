using Avalonia;

namespace Tracepad.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.Options = StartupOptions.Parse(args);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .With(new Win32PlatformOptions { CompositionMode = [Win32CompositionMode.WinUIComposition, Win32CompositionMode.RedirectionSurface] })
        .LogToTrace();
}
