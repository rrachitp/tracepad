using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tracepad.App.Kit;
using Tracepad.App.Platform;
using Tracepad.Core.Model;
using Tracepad.Core.Startup;

namespace Tracepad.App.Pages;

public sealed class StartupPage : IPage
{
    private readonly AppState _state;
    private readonly StackPanel _list = new() { Spacing = 8 };
    private readonly TextBlock _summary = Ui.Wrap("", "muted");
    private bool _loaded;

    public StartupPage(AppState state)
    {
        _state = state;
        var refresh = Ui.Button("Refresh", IconData.Refresh, "outlined", Reload);
        var title = new StackPanel { Spacing = 4 };
        title.Children.Add(Ui.Text("Startup apps", "title"));
        title.Children.Add(_summary);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 20) };
        header.Children.Add(title);
        Grid.SetColumn(refresh, 1);
        refresh.VerticalAlignment = VerticalAlignment.Bottom;
        header.Children.Add(refresh);
        View = Ui.Page(Ui.VStack(0, header, _list));
    }

    public string Key => "startup";

    public Control View { get; }

    public void OnTick(Snapshot snapshot)
    {
    }

    public void OnShown()
    {
        if (!_loaded)
        {
            Reload();
        }
    }

    public void Reload()
    {
        _loaded = true;
        IReadOnlyList<StartupItem> items;
        try
        {
            items = _state.Monitor.Source.Startup.List();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            items = [];
            _state.Toasts?.Show("Startup items could not be read: " + ex.Message, ToastKind.Warning);
        }

        var enabled = items.Count(i => i.Enabled);
        _summary.Text = items.Count == 0
            ? "Programs that start when you sign in."
            : $"Programs that start when you sign in. {enabled} enabled, {items.Count - enabled} disabled. Turning one off doesn't delete it.";
        _list.Children.Clear();
        if (items.Count == 0)
        {
            _list.Children.Add(Ui.Card(Ui.EmptyState(IconData.Rocket, "No startup apps found", "Nothing is set to start when you sign in, or the locations couldn't be read.")));
            return;
        }

        foreach (var item in items.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
        {
            _list.Children.Add(Row(item));
        }
    }

    private Border Row(StartupItem item)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        var badge = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Top }
            .Res(Border.BackgroundProperty, item.Enabled ? "b.primary-container" : "b.surface-container-highest");
        badge.Child = Ui.Icon(IconData.Rocket, 20).Res(PathIcon.ForegroundProperty, item.Enabled ? "b.on-primary-container" : "b.on-surface-variant");
        grid.Children.Add(badge);

        var chips = Ui.HStack(6,
            Ui.Chip(item.Enabled ? "Enabled" : "Disabled", item.Enabled ? "success" : null, item.Enabled ? IconData.Success : IconData.Pause),
            Ui.Chip(item.Scope == StartupScope.CurrentUser ? "This user" : "All users"),
            Ui.Chip(item.Kind switch { StartupKind.StartupFolder => "Startup folder", StartupKind.Autostart => "Autostart", StartupKind.RegistryRun32 => "Registry (32-bit)", _ => "Registry" }));
        if (!item.TargetExists)
        {
            chips.Children.Add(Ui.Chip("File missing", "warning", IconData.Warning));
        }

        var name = Ui.Text(item.Name, "heading");
        var publisher = Ui.Text(item.Publisher ?? "Unknown publisher", "caption");
        var command = new TextBlock { Text = item.Command, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) }.Cls("mono", "muted");
        ToolTip.SetTip(command, item.Command);
        var texts = Ui.VStack(4, Ui.HStack(10, name, publisher), command, chips);
        chips.Margin = new Thickness(0, 4, 0, 0);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var open = Ui.Button(null, IconData.FolderOpen, null, () =>
        {
            if (!Shell.OpenFileLocation(item.TargetPath))
            {
                _state.Toasts?.Show("The file location could not be opened.", ToastKind.Warning);
            }
        }, "Open file location");
        open.IsEnabled = item.TargetExists && item.TargetPath is not null;
        open.Margin = new Thickness(12, 0, 4, 0);
        open.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(open, 2);
        grid.Children.Add(open);

        var toggle = Ui.Switch(item.Enabled, on => SetEnabled(item, on), $"Start {item.Name} when signing in");
        toggle.IsEnabled = item.CanToggle;
        toggle.VerticalAlignment = VerticalAlignment.Center;
        if (!item.CanToggle)
        {
            ToolTip.SetTip(toggle, "Changing apps for all users needs administrator rights.");
        }

        Grid.SetColumn(toggle, 3);
        grid.Children.Add(toggle);
        return new Border { Child = grid, Padding = new Thickness(16, 14) }.Cls("card");
    }

    private void SetEnabled(StartupItem item, bool enabled)
    {
        if (item.Enabled == enabled)
        {
            return;
        }

        var outcome = _state.Monitor.Source.Startup.SetEnabled(item, enabled);
        var (message, kind) = outcome switch
        {
            ToggleOutcome.Changed => ($"{item.Name} will {(enabled ? "start" : "no longer start")} when you sign in.", ToastKind.Success),
            ToggleOutcome.NotAllowed => ("That change needs administrator rights.", ToastKind.Warning),
            ToggleOutcome.NotFound => ($"{item.Name} no longer exists.", ToastKind.Info),
            _ => ($"Could not change {item.Name}.", ToastKind.Error),
        };
        _state.Toasts?.Show(message, kind);
        Reload();
    }
}
