namespace Tracepad.Core.Startup;

public static class StartupParsing
{
    private static readonly string[] ExecutableExtensions = [".exe", ".com", ".bat", ".cmd", ".lnk", ".ps1", ".vbs", ".js", ".msc"];

    public static string? ExtractExecutable(string? command, Func<string, string>? expandEnvironment = null)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var text = (expandEnvironment ?? Environment.ExpandEnvironmentVariables)(command.Trim());
        if (text.StartsWith('"'))
        {
            var close = text.IndexOf('"', 1);
            return close > 1 ? text[1..close] : text.Trim('"');
        }

        var lower = text.ToLowerInvariant();
        var best = -1;
        foreach (var ext in ExecutableExtensions)
        {
            var at = 0;
            while ((at = lower.IndexOf(ext, at, StringComparison.Ordinal)) >= 0)
            {
                var end = at + ext.Length;
                if (end == lower.Length || char.IsWhiteSpace(lower[end]))
                {
                    if (best < 0 || end < best)
                    {
                        best = end;
                    }

                    break;
                }

                at = end;
            }
        }

        if (best > 0)
        {
            return text[..best];
        }

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 ? text[..space] : text;
    }

    public static bool IsApprovedEnabled(byte[]? value)
    {
        if (value is null || value.Length == 0)
        {
            return true;
        }

        return (value[0] & 0x01) == 0;
    }

    public static byte[] BuildApproved(bool enabled, DateTimeOffset when)
    {
        var data = new byte[12];
        data[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
        {
            BitConverter.TryWriteBytes(data.AsSpan(4), when.UtcDateTime.ToFileTimeUtc());
        }

        return data;
    }

    public static (string? Name, string? Exec, bool Enabled) ParseDesktopEntry(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        string? name = null;
        string? exec = null;
        var enabled = true;
        var inEntry = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inEntry = line == "[Desktop Entry]";
                continue;
            }

            if (!inEntry || line.StartsWith('#'))
            {
                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "Name":
                    name ??= value;
                    break;
                case "Exec":
                    exec = value;
                    break;
                case "Hidden" when value.Equals("true", StringComparison.OrdinalIgnoreCase):
                case "X-GNOME-Autostart-enabled" when value.Equals("false", StringComparison.OrdinalIgnoreCase):
                    enabled = false;
                    break;
            }
        }

        return (name, exec, enabled);
    }
}
