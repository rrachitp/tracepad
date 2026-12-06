using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tracepad.Core.Settings;
using Tracepad.Core.Sources;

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
            var state = new AppState(this, SourceFactory.Create(Options.Demo), store, Options.Demo);
            desktop.MainWindow = new MainWindow(state);
        }

        base.OnFrameworkInitializationCompleted();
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
