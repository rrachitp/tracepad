using System.ComponentModel;
using System.Diagnostics;

namespace Tracepad.App.Platform;

public static class Shell
{
    public static bool IsElevated => Environment.IsPrivilegedProcess;

    public static bool OpenFileLocation(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('"', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows())
            {
                if (File.Exists(full))
                {
                    using var p = Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{full}\"", UseShellExecute = false });
                    return true;
                }

                var dir = Path.GetDirectoryName(full);
                if (dir is not null && Directory.Exists(dir))
                {
                    using var p = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { dir }, UseShellExecute = false });
                    return true;
                }

                return false;
            }

            var folder = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
            if (folder is null || !Directory.Exists(folder))
            {
                return false;
            }

            using var opener = Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { folder }, UseShellExecute = false });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or ArgumentException or IOException)
        {
            return false;
        }
    }

    public static bool RestartElevated(IEnumerable<string> args)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } exe)
        {
            return false;
        }

        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
            foreach (var a in args)
            {
                info.ArgumentList.Add(a);
            }

            using var p = Process.Start(info);
            return p is not null;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
