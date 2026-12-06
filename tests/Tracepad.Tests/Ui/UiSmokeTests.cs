using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Tracepad.App;
using Tracepad.App.Pages;
using Tracepad.Core.Settings;
using Tracepad.Core.Sources;
using Tracepad.Theme;

[assembly: AvaloniaTestApplication(typeof(Tracepad.Tests.Ui.TestApp))]

namespace Tracepad.Tests.Ui;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Tracepad.App.App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public sealed class UiSmokeTests
{
    private static (AppState State, MainWindow Window) Open(SettingsStore? store = null)
    {
        var state = new AppState(Application.Current!, new DemoSource(), store, demo: true, autoStart: false);
        state.Monitor.SampleOnce();
        state.Monitor.SampleOnce();
        var window = new MainWindow(state);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (state, window);
    }

    [AvaloniaFact]
    public void EveryPageOpensAndUpdatesWithoutErrors()
    {
        var (state, window) = Open();
        foreach (var key in new[] { "overview", "processes", "startup", "timeline", "settings" })
        {
            window.Navigate(key);
            state.Monitor.SampleOnce();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(key, window.CurrentPage.Key);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void ThemeToggleSwitchesVariantAndPersists()
    {
        var dir = Directory.CreateTempSubdirectory("tracepad-ui").FullName;
        try
        {
            var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            var (state, window) = Open(store);
            state.Update(s => s with { Appearance = s.Appearance with { Mode = ThemeMode.Light } });
            Assert.Equal(ThemeVariant.Light, Application.Current!.RequestedThemeVariant);
            state.ToggleTheme();
            Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
            window.Close();
            Assert.Equal(ThemeMode.Dark, store.Load().Appearance.Mode);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ProcessListShowsDemoProcessesAndFilters()
    {
        var (state, window) = Open();
        window.Navigate("processes");
        Dispatcher.UIThread.RunJobs();
        var list = window.GetLogicalDescendants().OfType<ListBox>().First();
        Assert.True(list.ItemCount > 20);
        var search = window.GetLogicalDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("Search", StringComparison.Ordinal) == true);
        search.Text = "chrome";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, list.ItemCount);
        Assert.All(list.Items.Cast<ProcessRow>(), r => Assert.Equal("chrome.exe", r.Name));
        window.Close();
    }

    [AvaloniaFact]
    public async Task EndTaskWithoutConfirmationEndsTheDemoProcess()
    {
        var (state, window) = Open();
        state.Update(s => s with { ConfirmEndTask = false });
        window.Navigate("processes");
        Dispatcher.UIThread.RunJobs();
        var page = (ProcessesPage)window.CurrentPage;
        var list = window.GetLogicalDescendants().OfType<ListBox>().First();
        list.SelectedItem = list.Items.Cast<ProcessRow>().First(r => r.Name == "Spotify.exe");
        await page.EndSelectedAsync();
        state.Monitor.SampleOnce();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(state.Monitor.Latest.Processes, p => p.Name == "Spotify.exe");
        window.Close();
    }

    [AvaloniaFact]
    public void HighContrastAndColourVisionRegenerateTokens()
    {
        var (state, window) = Open();
        var before = state.Theme.Tokens.Success.Color;
        state.Update(s => s with { Appearance = s.Appearance with { ColorVision = ColorVision.Deutan, Contrast = ContrastPref.High } });
        Assert.NotEqual(before, state.Theme.Tokens.Success.Color);
        Assert.Equal(1.0, state.Theme.Effective.ContrastLevel);
        Assert.True(state.Theme.Effective.BoldFocus);
        window.Close();
    }
}
