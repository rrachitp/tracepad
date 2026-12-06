using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Tracepad.App.Kit;

public static class Ui
{
    private static int _groupCounter;

    public static T Res<T>(this T control, AvaloniaProperty property, string key) where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    public static T Cls<T>(this T control, params string[] classes) where T : StyledElement
    {
        foreach (var c in classes)
        {
            control.Classes.Add(c);
        }

        return control;
    }

    public static PathIcon Icon(string data, double size = 20) => new()
    {
        Data = StreamGeometry.Parse(data),
        Width = size,
        Height = size,
    };

    public static TextBlock Text(string? text, params string[] classes)
    {
        var block = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        return block.Cls(classes);
    }

    public static TextBlock Wrap(string? text, params string[] classes)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        return block.Cls(classes);
    }

    public static Button Button(string? text, string? icon, string? cls, Action onClick, string? tooltip = null)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null)
        {
            content.Children.Add(Icon(icon, 18));
        }

        if (text is not null)
        {
            content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        }

        var button = new Button { Content = content };
        if (cls is not null)
        {
            button.Classes.Add(cls);
        }

        if (text is null && icon is not null)
        {
            button.Classes.Add("icon");
        }

        if (tooltip is not null)
        {
            ToolTip.SetTip(button, tooltip);
        }

        if (text is null && tooltip is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(button, tooltip);
        }

        button.Click += (_, _) => onClick();
        return button;
    }

    public static Border Card(Control child, string? title = null, Control? headerRight = null, string? subtitle = null)
    {
        if (title is null)
        {
            return new Border { Child = child }.Cls("card");
        }

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        var titles = new StackPanel { Spacing = 2 };
        titles.Children.Add(Text(title, "heading"));
        if (subtitle is not null)
        {
            titles.Children.Add(Text(subtitle, "caption"));
        }

        header.Children.Add(titles);
        if (headerRight is not null)
        {
            Grid.SetColumn(headerRight, 1);
            headerRight.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(headerRight);
        }

        var layout = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(child);
        return new Border { Child = layout }.Cls("card");
    }

    public static Border Chip(string text, string? cls = null, string? icon = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (icon is not null)
        {
            panel.Children.Add(Icon(icon, 12));
        }

        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var chip = new Border { Child = panel, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }.Cls("chip");
        if (cls is not null)
        {
            chip.Classes.Add(cls);
        }

        return chip;
    }

    public static StackPanel Segmented<T>(IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> changed, string? name = null)
    {
        var group = "seg" + Interlocked.Increment(ref _groupCounter);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        if (name is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(panel, name);
        }

        for (var i = 0; i < options.Count; i++)
        {
            var (value, label) = options[i];
            var radio = new RadioButton { Content = label, GroupName = group, IsChecked = Equals(value, selected), Tag = value };
            radio.Classes.Add("segment");
            if (i == 0)
            {
                radio.Classes.Add("first");
            }

            if (i == options.Count - 1)
            {
                radio.Classes.Add("last");
            }

            radio.IsCheckedChanged += (_, _) =>
            {
                if (radio.IsChecked == true)
                {
                    changed(value);
                }
            };
            panel.Children.Add(radio);
        }

        return panel;
    }

    public static void SelectSegment<T>(StackPanel segmented, T value)
    {
        foreach (var radio in segmented.Children.OfType<RadioButton>())
        {
            radio.IsChecked = Equals(radio.Tag, value);
        }
    }

    public static Control Labeled(string label, Control control, string? hint = null)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Text(label, "label"));
        panel.Children.Add(control);
        if (hint is not null)
        {
            panel.Children.Add(Wrap(hint, "caption"));
        }

        return panel;
    }

    public static Control Row(string label, Control control, string? hint = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 40 };
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(Text(label));
        if (hint is not null)
        {
            text.Children.Add(Wrap(hint, "caption"));
        }

        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    public static Border Divider() => new Border { Height = 1, Margin = new Thickness(0, 8) }.Res(Border.BackgroundProperty, "b.outline-variant");

    public static ToggleSwitch Switch(bool value, Action<bool> changed, string name)
    {
        var toggle = new ToggleSwitch { IsChecked = value, OnContent = null, OffContent = null, MinWidth = 0 };
        Avalonia.Automation.AutomationProperties.SetName(toggle, name);
        toggle.IsCheckedChanged += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    public static ScrollViewer Page(Control content) => new()
    {
        Content = new Border { Child = content, Padding = new Thickness(28, 24, 28, 28) },
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    public static Control PageHeader(string title, string? subtitle, Control? actions = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 20) };
        var texts = new StackPanel { Spacing = 4 };
        texts.Children.Add(Text(title, "title"));
        if (subtitle is not null)
        {
            texts.Children.Add(Wrap(subtitle, "muted"));
        }

        grid.Children.Add(texts);
        if (actions is not null)
        {
            Grid.SetColumn(actions, 1);
            actions.VerticalAlignment = VerticalAlignment.Bottom;
            grid.Children.Add(actions);
        }

        return grid;
    }

    public static StackPanel HStack(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children)
        {
            panel.Children.Add(c);
        }

        return panel;
    }

    public static StackPanel VStack(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var c in children)
        {
            panel.Children.Add(c);
        }

        return panel;
    }

    public static Control EmptyState(string icon, string title, string hint)
    {
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        var badge = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), HorizontalAlignment = HorizontalAlignment.Center, Child = Icon(icon, 26) }
            .Res(Border.BackgroundProperty, "b.secondary-container");
        ((PathIcon)badge.Child!).Res(PathIcon.ForegroundProperty, "b.on-secondary-container");
        panel.Children.Add(badge);
        panel.Children.Add(new TextBlock { Text = title, HorizontalAlignment = HorizontalAlignment.Center }.Cls("heading"));
        panel.Children.Add(new TextBlock { Text = hint, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 }.Cls("muted"));
        return panel;
    }
}
