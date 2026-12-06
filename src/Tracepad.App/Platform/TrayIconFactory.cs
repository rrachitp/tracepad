namespace Tracepad.App.Platform;

/// <summary>The notification-area icon: a menu to open, pause or quit, a live tooltip and, where supported, notifications.</summary>
public interface ITrayIcon : IDisposable
{
    event EventHandler? OpenRequested;

    event EventHandler? PauseToggled;

    event EventHandler? QuitRequested;

    event EventHandler? NotificationClicked;

    bool SupportsNotifications { get; }

    void SetTooltip(string text);

    void SetPaused(bool paused);

    bool Notify(string title, string message, bool warning);
}

public static class TrayIconFactory
{
    public static ITrayIcon? TryCreate()
    {
        try
        {
            // Other desktops can't promise that a tray icon is visible, and hiding the window without one would strand it.
            return OperatingSystem.IsWindowsVersionAtLeast(6, 1) ? WindowsTrayIcon.TryCreate() : null;
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }
}
