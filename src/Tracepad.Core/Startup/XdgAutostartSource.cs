namespace Tracepad.Core.Startup;

public sealed class XdgAutostartSource(string? directory = null) : IStartupSource
{
    private readonly string _directory = directory ?? Path.Combine(
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
        "autostart");

    public IReadOnlyList<StartupItem> List()
    {
        if (!Directory.Exists(_directory))
        {
            return [];
        }

        var items = new List<StartupItem>();
        foreach (var file in Directory.EnumerateFiles(_directory, "*.desktop"))
        {
            try
            {
                var info = new FileInfo(file);
                if (info.Length > 64 * 1024)
                {
                    continue;
                }

                var (name, exec, enabled) = StartupParsing.ParseDesktopEntry(File.ReadLines(file));
                var target = StartupParsing.ExtractExecutable(exec, s => s);
                items.Add(new StartupItem("xdg:" + Path.GetFileName(file), name ?? Path.GetFileNameWithoutExtension(file),
                    exec ?? "", target, StartupKind.Autostart, StartupScope.CurrentUser, enabled, null, true, _directory));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return items;
    }

    public ToggleOutcome SetEnabled(StartupItem item, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.Id.StartsWith("xdg:", StringComparison.Ordinal))
        {
            return ToggleOutcome.NotAllowed;
        }

        var fileName = item.Id[4..];
        if (fileName != Path.GetFileName(fileName) || !fileName.EndsWith(".desktop", StringComparison.Ordinal))
        {
            return ToggleOutcome.NotAllowed;
        }

        var path = Path.Combine(_directory, fileName);
        if (!File.Exists(path))
        {
            return ToggleOutcome.NotFound;
        }

        try
        {
            var lines = File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("Hidden=", StringComparison.Ordinal)
                                                          && !l.TrimStart().StartsWith("X-GNOME-Autostart-enabled=", StringComparison.Ordinal))
                .ToList();
            var entry = lines.FindIndex(l => l.Trim() == "[Desktop Entry]");
            if (entry < 0)
            {
                return ToggleOutcome.Failed;
            }

            lines.Insert(entry + 1, "X-GNOME-Autostart-enabled=" + (enabled ? "true" : "false"));
            var temp = path + ".tmp";
            File.WriteAllLines(temp, lines);
            File.Move(temp, path, overwrite: true);
            return ToggleOutcome.Changed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ToggleOutcome.Failed;
        }
    }
}
