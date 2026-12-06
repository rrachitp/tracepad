using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;

namespace Tracepad.App.Kit;

public sealed record NavEntry(string Key, string Label, string Icon, string ActiveIcon);

public sealed class NavRail : Border
{
    private const double ItemHeight = 64;
    private const double PillWidth = 56;
    private const double PillHeight = 32;
    private readonly Border _pill;
    private readonly List<(NavEntry Entry, Button Button, PathIcon Icon)> _items = [];
    private readonly StackPanel _stack;
    private TimeSpan _duration = TimeSpan.FromMilliseconds(250);

    public NavRail(IReadOnlyList<NavEntry> entries, Control footer)
    {
        Width = 88;
        this.Res(BackgroundProperty, "b.rail");
        _pill = new Border
        {
            Width = PillWidth,
            Height = PillHeight,
            CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        }.Res(BackgroundProperty, "b.secondary-container");

        _stack = new StackPanel();
        foreach (var entry in entries)
        {
            var icon = Ui.Icon(entry.Icon, 22);
            icon.Margin = new Thickness(0, 5, 0, 0);
            var label = new TextBlock { Text = entry.Label, HorizontalAlignment = HorizontalAlignment.Center }.Res(TextBlock.FontSizeProperty, "f.xs");
            var content = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(icon);
            content.Children.Add(label);
            var button = new Button { Content = content, Height = ItemHeight }.Cls("navitem");
            Avalonia.Automation.AutomationProperties.SetName(button, entry.Label);
            button.Click += (_, _) => Selected?.Invoke(this, entry.Key);
            _items.Add((entry, button, icon));
            _stack.Children.Add(button);
        }

        var pillLayer = new Panel { Margin = new Thickness(0, 0, 0, 0) };
        pillLayer.Children.Add(_pill);
        pillLayer.Children.Add(_stack);

        var layout = new DockPanel { Margin = new Thickness(0, 12, 0, 12) };
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.HorizontalAlignment = HorizontalAlignment.Center;
        layout.Children.Add(footer);
        layout.Children.Add(pillLayer);
        Child = layout;
    }

    public event EventHandler<string>? Selected;

    public string? Current { get; private set; }

    public void SetMotion(TimeSpan duration)
    {
        _duration = duration;
        _pill.Transitions = duration > TimeSpan.Zero
            ? [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = duration, Easing = new Avalonia.Animation.Easings.CubicEaseOut() }]
            : null;
    }

    public void Select(string key)
    {
        Current = key;
        var index = _items.FindIndex(i => i.Entry.Key == key);
        for (var i = 0; i < _items.Count; i++)
        {
            var (entry, button, icon) = _items[i];
            var active = i == index;
            button.Classes.Set("active", active);
            icon.Data = StreamGeometry.Parse(active ? entry.ActiveIcon : entry.Icon);
        }

        if (index >= 0)
        {
            var y = index * ItemHeight + 4;
            _pill.RenderTransform = TransformOperations.Parse($"translateY({y.ToString(System.Globalization.CultureInfo.InvariantCulture)}px)");
            _pill.IsVisible = true;
        }
        else
        {
            _pill.IsVisible = false;
        }

        if (_pill.Transitions is null && _duration > TimeSpan.Zero)
        {
            SetMotion(_duration);
        }
    }
}
