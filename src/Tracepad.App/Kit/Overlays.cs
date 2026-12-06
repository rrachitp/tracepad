using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Tracepad.App.Kit;

public enum ToastKind { Info, Success, Warning, Error }

public sealed class ToastHost : StackPanel
{
    public ToastHost()
    {
        Spacing = 8;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 0, 24);
    }

    public void Show(string message, ToastKind kind = ToastKind.Info, TimeSpan? duration = null)
    {
        var (icon, word) = kind switch
        {
            ToastKind.Success => (IconData.Success, "Done"),
            ToastKind.Warning => (IconData.Warning, "Warning"),
            ToastKind.Error => (IconData.Error, "Error"),
            _ => (IconData.Info, "Info"),
        };
        var glyph = Ui.Icon(icon, 18).Res(PathIcon.ForegroundProperty, "b.inverse-primary");
        Avalonia.Automation.AutomationProperties.SetName(glyph, word);
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, VerticalAlignment = VerticalAlignment.Center }
            .Res(TextBlock.ForegroundProperty, "b.inverse-on-surface");
        var toast = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 12),
            Child = Ui.HStack(12, glyph, text),
            BoxShadow = BoxShadows.Parse("0 4 16 0 #40000000"),
        }.Res(Border.BackgroundProperty, "b.inverse-surface");
        Avalonia.Automation.AutomationProperties.SetLiveSetting(toast, Avalonia.Automation.AutomationLiveSetting.Polite);
        Children.Add(toast);
        while (Children.Count > 3)
        {
            Children.RemoveAt(0);
        }

        DispatcherTimer.RunOnce(() => Children.Remove(toast), duration ?? TimeSpan.FromSeconds(4));
    }
}

public sealed class DialogHost : Panel
{
    private TaskCompletionSource<bool>? _pending;
    private Control? _returnFocus;

    public DialogHost()
    {
        IsVisible = false;
        this.Res(BackgroundProperty, "b.scrim-layer");
    }

    public bool IsOpen => IsVisible;

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool destructive, string? detail = null)
    {
        _pending?.TrySetResult(false);
        _pending = new TaskCompletionSource<bool>();
        _returnFocus = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

        var cancel = Ui.Button("Cancel", null, "outlined", () => Close(false));
        var confirm = Ui.Button(confirmText, null, destructive ? "danger" : "filled", () => Close(true));
        var actions = Ui.HStack(8, cancel, confirm);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        actions.Margin = new Thickness(0, 12, 0, 0);
        var body = Ui.VStack(12, new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }.Cls("heading"), Ui.Wrap(message, "muted"));
        if (detail is not null)
        {
            body.Children.Add(new Border { Child = Ui.Wrap(detail, "mono"), Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(8) }
                .Res(Border.BackgroundProperty, "b.surface-container-highest"));
        }

        body.Children.Add(actions);
        var card = new Border
        {
            Child = body,
            Width = 440,
            Padding = new Thickness(24),
            CornerRadius = new CornerRadius(28),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        }.Res(Border.BackgroundProperty, "b.surface-container-high");
        Avalonia.Automation.AutomationProperties.SetName(card, title);
        Children.Clear();
        Children.Add(card);
        IsVisible = true;
        Dispatcher.UIThread.Post(() => cancel.Focus(NavigationMethod.Tab));
        return _pending.Task;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && IsVisible)
        {
            Close(false);
            e.Handled = true;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (ReferenceEquals(e.Source, this))
        {
            Close(false);
        }
    }

    private void Close(bool result)
    {
        IsVisible = false;
        Children.Clear();
        _pending?.TrySetResult(result);
        _pending = null;
        _returnFocus?.Focus();
    }
}
