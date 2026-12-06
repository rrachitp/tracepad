namespace Tracepad.Core.Sampling;

public static class ProcessSafety
{
    private static readonly HashSet<string> CriticalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "System Idle Process", "Registry", "Secure System", "Memory Compression",
        "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "lsaiso.exe",
        "fontdrvhost.exe", "dwm.exe", "MsMpEng.exe", "init", "systemd", "kthreadd",
    };

    public static bool IsProtected(string? name, int pid) =>
        pid <= 4 || pid == Environment.ProcessId || (name is not null && CriticalNames.Contains(name));
}
