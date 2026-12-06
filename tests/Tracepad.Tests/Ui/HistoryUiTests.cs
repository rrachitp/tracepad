using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Tracepad.App;
using Tracepad.Core.Sources;
using Tracepad.Core.Storage;

namespace Tracepad.Tests.Ui;

public sealed class HistoryUiTests
{
    [AvaloniaFact]
    public void TimelineShowsSavedHistoryForTheLastWeek()
    {
        var dir = Directory.CreateTempSubdirectory("tracepad-ui-history").FullName;
        try
        {
            var store = new HistoryStore(dir);
            DemoHistory.Seed(store);
            var state = new AppState(Application.Current!, new DemoSource(), null, demo: true, autoStart: false, history: store);
            for (var i = 0; i < 3; i++)
            {
                state.Monitor.SampleOnce();
            }

            var window = new MainWindow(state);
            window.Show();
            window.Navigate("timeline");
            Dispatcher.UIThread.RunJobs();
            var week = window.GetLogicalDescendants().OfType<RadioButton>().Single(r => (string?)r.Content == "Last 7 days");
            week.IsChecked = true;
            Dispatcher.UIThread.RunJobs();

            var texts = window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
            Assert.Contains(texts, t => t.Contains("in the last 7 days", StringComparison.Ordinal));
            Assert.Contains(texts, t => t == "GPU is busy");
            Assert.Contains(texts, t => t == "Disk is busy");

            window.Navigate("settings");
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text is { } s && s.EndsWith(" KB", StringComparison.Ordinal) || t.Text?.EndsWith(" MB", StringComparison.Ordinal) == true);
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
