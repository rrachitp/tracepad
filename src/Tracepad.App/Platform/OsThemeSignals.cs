using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Platform;
using Microsoft.Win32;
using Tracepad.Theme;

namespace Tracepad.App.Platform;

public static partial class OsThemeSignals
{
    public static OsSignals Read(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var values = app.PlatformSettings?.GetColorValues();
        var dark = values?.ThemeVariant == PlatformThemeVariant.Dark;
        var high = values?.ContrastPreference == ColorContrastPreference.High;
        uint? accent = values is { } v && v.AccentColor1.A > 0 ? v.AccentColor1.ToUInt32() & 0xFFFFFF : null;
        var reducedMotion = false;
        var reducedTransparency = false;
        var mica = false;
        if (OperatingSystem.IsWindows())
        {
            reducedMotion = !ClientAreaAnimationEnabled();
            reducedTransparency = TransparencyDisabled();
            mica = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
            accent ??= RegistryAccent();
        }

        return new OsSignals(dark, accent, high, reducedMotion, reducedTransparency, mica);
    }

    [SupportedOSPlatform("windows")]
    private static bool TransparencyDisabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("EnableTransparency") is int value && value == 0;
    }

    [SupportedOSPlatform("windows")]
    private static uint? RegistryAccent()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
        if (key?.GetValue("AccentColor") is not int abgr)
        {
            return null;
        }

        var u = unchecked((uint)abgr);
        return ((u & 0xFF) << 16) | (u & 0xFF00) | ((u >> 16) & 0xFF);
    }

    [SupportedOSPlatform("windows")]
    private static bool ClientAreaAnimationEnabled()
    {
        const uint SpiGetClientAreaAnimation = 0x1042;
        return !SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var enabled, 0) || enabled != 0;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);
}
