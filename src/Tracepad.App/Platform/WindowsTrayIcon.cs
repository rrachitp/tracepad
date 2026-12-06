using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tracepad.App.Platform;

/// <summary>
/// A Win32 notification-area icon. Its balloon messages become regular toast notifications on Windows 10 and 11,
/// which an unpackaged app can't otherwise send without extra runtimes. All calls happen on the UI thread, whose
/// message loop also delivers this icon's window messages.
/// </summary>
[SupportedOSPlatform("windows6.1")]
internal sealed unsafe partial class WindowsTrayIcon : ITrayIcon
{
    private const string ClassName = "TracepadTrayWindow";
    private const uint CallbackMessage = 0x8000 + 1;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const uint NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifInfo = 0x10, NifShowTip = 0x80;
    private const uint NiifInfo = 0x1, NiifWarning = 0x2;
    private const uint NotifyIconVersion4 = 4;
    private const uint NinSelect = 0x400, NinKeySelect = 0x401, NinBalloonUserClick = 0x405;
    private const uint WmContextMenu = 0x7B, WmLButtonDblClk = 0x203, WmNull = 0;
    private const uint MfString = 0, MfChecked = 0x8, MfSeparator = 0x800;
    private const uint TpmReturnCmd = 0x100, TpmNoNotify = 0x80, TpmRightButton = 0x2;
    private const int CmdOpen = 1, CmdPause = 2, CmdQuit = 3;

    private static readonly Dictionary<nint, WindowsTrayIcon> Instances = [];
    private static ushort _windowClass;

    private readonly nint _window;
    private readonly uint _taskbarCreated;
    private nint _icon;
    private bool _ownsIcon;
    private string _tip = "tracepad";
    private bool _paused;
    private bool _disposed;

    private WindowsTrayIcon(nint window)
    {
        _window = window;
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
        LoadIcon();
        Instances[window] = this;
    }

    public event EventHandler? OpenRequested;

    public event EventHandler? PauseToggled;

    public event EventHandler? QuitRequested;

    public event EventHandler? NotificationClicked;

    public bool SupportsNotifications => true;

    internal static int DataSize => sizeof(NotifyIconData);

    public static WindowsTrayIcon? TryCreate()
    {
        var instance = GetModuleHandleW(null);
        if (_windowClass == 0)
        {
            fixed (char* name = ClassName)
            {
                var wc = new WndClassEx
                {
                    Size = (uint)sizeof(WndClassEx),
                    WndProc = &WndProc,
                    Instance = instance,
                    ClassName = name,
                };
                _windowClass = RegisterClassExW(&wc);
            }

            if (_windowClass == 0)
            {
                return null;
            }
        }

        var window = CreateWindowExW(0, ClassName, "tracepad notification icon", 0, 0, 0, 0, 0, 0, 0, instance, 0);
        if (window == 0)
        {
            return null;
        }

        var tray = new WindowsTrayIcon(window);
        if (!tray.Add())
        {
            tray.Dispose();
            return null;
        }

        return tray;
    }

    public void SetTooltip(string text)
    {
        if (_disposed || text == _tip)
        {
            return;
        }

        _tip = text;
        var data = NewData(NifTip | NifShowTip);
        Copy(data.Tip, 128, _tip);
        _ = ShellNotifyIconW(NimModify, &data);
    }

    public void SetPaused(bool paused) => _paused = paused;

    public bool Notify(string title, string message, bool warning)
    {
        if (_disposed)
        {
            return false;
        }

        var data = NewData(NifInfo);
        Copy(data.InfoTitle, 64, title);
        Copy(data.Info, 256, string.IsNullOrEmpty(message) ? " " : message);
        data.InfoFlags = warning ? NiifWarning : NiifInfo;
        return ShellNotifyIconW(NimModify, &data);
    }

    private bool Add()
    {
        var data = NewData(NifMessage | NifIcon | NifTip | NifShowTip);
        data.CallbackMessage = CallbackMessage;
        data.Icon = _icon;
        Copy(data.Tip, 128, _tip);
        if (!ShellNotifyIconW(NimAdd, &data))
        {
            return false;
        }

        data.TimeoutOrVersion = NotifyIconVersion4;
        _ = ShellNotifyIconW(NimSetVersion, &data);
        return true;
    }

    private NotifyIconData NewData(uint flags) => new()
    {
        Size = (uint)sizeof(NotifyIconData),
        Window = _window,
        Id = 1,
        Flags = flags,
    };

    private void LoadIcon()
    {
        nint small = 0;
        var exe = Environment.ProcessPath;
        if (exe is not null && ExtractIconExW(exe, 0, null, &small, 1) > 0 && small != 0)
        {
            _icon = small;
            _ownsIcon = true;
            return;
        }

        _icon = LoadIconW(0, 32512);
    }

    private bool Handle(uint message, nint wParam, nint lParam)
    {
        if (message == CallbackMessage)
        {
            switch ((uint)(lParam & 0xFFFF))
            {
                case NinSelect or NinKeySelect or WmLButtonDblClk:
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case WmContextMenu:
                    ShowMenu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
                    break;
                case NinBalloonUserClick:
                    NotificationClicked?.Invoke(this, EventArgs.Empty);
                    break;
            }

            return true;
        }

        if (message == _taskbarCreated && _taskbarCreated != 0)
        {
            Add();
            return true;
        }

        return false;
    }

    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        if (menu == 0)
        {
            return;
        }

        try
        {
            AppendMenuW(menu, MfString, CmdOpen, "Open tracepad");
            AppendMenuW(menu, MfString | (_paused ? MfChecked : 0), CmdPause, "Pause sampling");
            AppendMenuW(menu, MfSeparator, 0, null);
            AppendMenuW(menu, MfString, CmdQuit, "Quit");
            _ = SetMenuDefaultItem(menu, CmdOpen, 0);
            _ = SetForegroundWindow(_window);
            var command = TrackPopupMenuEx(menu, TpmReturnCmd | TpmNoNotify | TpmRightButton, x, y, _window, 0);
            _ = PostMessageW(_window, WmNull, 0, 0);
            switch (command)
            {
                case CmdOpen:
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdPause:
                    PauseToggled?.Invoke(this, EventArgs.Empty);
                    break;
                case CmdQuit:
                    QuitRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint window, uint message, nint wParam, nint lParam)
    {
        try
        {
            if (Instances.TryGetValue(window, out var tray) && tray.Handle(message, wParam, lParam))
            {
                return 0;
            }
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
        }

        return DefWindowProcW(window, message, wParam, lParam);
    }

    private static void Copy(char* destination, int capacity, string value)
    {
        var length = Math.Min(value.Length, capacity - 1);
        for (var i = 0; i < length; i++)
        {
            destination[i] = value[i];
        }

        destination[length] = '\0';
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var data = NewData(0);
        _ = ShellNotifyIconW(NimDelete, &data);
        Instances.Remove(_window);
        _ = DestroyWindow(_window);
        if (_ownsIcon && _icon != 0)
        {
            _ = DestroyIcon(_icon);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WndClassEx
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* MenuName;
        public char* ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];
        public uint TimeoutOrVersion;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [LibraryImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShellNotifyIconW(uint message, NotifyIconData* data);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconExW(string file, int index, nint* large, nint* small, uint count);

    [LibraryImport("user32.dll")]
    private static partial nint LoadIconW(nint instance, nint name);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WndClassEx* windowClass);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string windowName, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenuW(nint menu, uint flags, nint id, string? text);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMenuDefaultItem(nint menu, uint item, uint byPosition);

    [LibraryImport("user32.dll")]
    private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint menu);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
