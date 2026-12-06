using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Tracepad.Core.Startup;

namespace Tracepad.Core.Sources.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsStartupSource(bool isElevated) : IStartupSource
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private sealed record Location(string Code, RegistryHive Hive, string? RunKey, string? Folder, string ApprovedKey,
        StartupKind Kind, StartupScope Scope);

    private static IEnumerable<Location> Locations()
    {
        yield return new("hkcu-run", RegistryHive.CurrentUser, RunKey, null, ApprovedRoot + "Run", StartupKind.RegistryRun, StartupScope.CurrentUser);
        yield return new("hklm-run", RegistryHive.LocalMachine, RunKey, null, ApprovedRoot + "Run", StartupKind.RegistryRun, StartupScope.AllUsers);
        yield return new("hklm-run32", RegistryHive.LocalMachine, Run32Key, null, ApprovedRoot + "Run32", StartupKind.RegistryRun32, StartupScope.AllUsers);
        yield return new("user-folder", RegistryHive.CurrentUser, null, Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            ApprovedRoot + "StartupFolder", StartupKind.StartupFolder, StartupScope.CurrentUser);
        yield return new("common-folder", RegistryHive.LocalMachine, null, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            ApprovedRoot + "StartupFolder", StartupKind.StartupFolder, StartupScope.AllUsers);
    }

    public IReadOnlyList<StartupItem> List()
    {
        var items = new List<StartupItem>();
        foreach (var location in Locations())
        {
            try
            {
                if (location.RunKey is not null)
                {
                    ReadRunKey(location, items);
                }
                else if (!string.IsNullOrEmpty(location.Folder) && Directory.Exists(location.Folder))
                {
                    ReadFolder(location, items);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
            }
        }

        return items;
    }

    private void ReadRunKey(Location location, List<StartupItem> items)
    {
        using var root = RegistryKey.OpenBaseKey(location.Hive, RegistryView.Registry64);
        using var run = root.OpenSubKey(location.RunKey!);
        if (run is null)
        {
            return;
        }

        using var approved = root.OpenSubKey(location.ApprovedKey);
        foreach (var name in run.GetValueNames())
        {
            if (string.IsNullOrEmpty(name) || run.GetValue(name) is not string command)
            {
                continue;
            }

            var target = StartupParsing.ExtractExecutable(command);
            var enabled = StartupParsing.IsApprovedEnabled(approved?.GetValue(name) as byte[]);
            items.Add(Build(location, name, name, command, target, enabled));
        }
    }

    private void ReadFolder(Location location, List<StartupItem> items)
    {
        using var root = RegistryKey.OpenBaseKey(location.Hive, RegistryView.Registry64);
        using var approved = root.OpenSubKey(location.ApprovedKey);
        foreach (var file in Directory.EnumerateFiles(location.Folder!))
        {
            var fileName = Path.GetFileName(file);
            if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var enabled = StartupParsing.IsApprovedEnabled(approved?.GetValue(fileName) as byte[]);
            items.Add(Build(location, fileName, Path.GetFileNameWithoutExtension(fileName), file, file, enabled));
        }
    }

    private StartupItem Build(Location location, string valueName, string display, string command, string? target, bool enabled)
    {
        var exists = target is not null && File.Exists(target);
        string? publisher = null;
        if (exists && !target!.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                publisher = FileVersionInfo.GetVersionInfo(target).CompanyName;
            }
            catch (FileNotFoundException)
            {
            }
        }

        var canToggle = location.Scope == StartupScope.CurrentUser || isElevated;
        var where = location.RunKey is not null
            ? $"{(location.Hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM")}\\{location.RunKey}"
            : location.Folder ?? "";
        return new StartupItem($"{location.Code}|{valueName}", display, command, target, location.Kind, location.Scope, enabled,
            string.IsNullOrWhiteSpace(publisher) ? null : publisher.Trim(), canToggle, where)
        { TargetExists = exists };
    }

    public ToggleOutcome SetEnabled(StartupItem item, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(item);
        var bar = item.Id.IndexOf('|', StringComparison.Ordinal);
        if (bar <= 0)
        {
            return ToggleOutcome.NotFound;
        }

        var code = item.Id[..bar];
        var valueName = item.Id[(bar + 1)..];
        var location = Locations().FirstOrDefault(l => l.Code == code);
        if (location is null || valueName.Length == 0 || valueName.Contains('\\', StringComparison.Ordinal))
        {
            return ToggleOutcome.NotFound;
        }

        if (location.Scope == StartupScope.AllUsers && !isElevated)
        {
            return ToggleOutcome.NotAllowed;
        }

        if (!List().Any(i => i.Id == item.Id))
        {
            return ToggleOutcome.NotFound;
        }

        try
        {
            using var root = RegistryKey.OpenBaseKey(location.Hive, RegistryView.Registry64);
            using var approved = root.CreateSubKey(location.ApprovedKey, writable: true);
            approved.SetValue(valueName, StartupParsing.BuildApproved(enabled, DateTimeOffset.UtcNow), RegistryValueKind.Binary);
            return ToggleOutcome.Changed;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return ToggleOutcome.Failed;
        }
    }
}
