using Tracepad.Core.Model;
using Tracepad.Core.Sampling;
using Tracepad.Core.Startup;

namespace Tracepad.Core.Sources;

public sealed class DemoSource : ISystemSource, IProcessController, IStartupSource
{
    private const int Cores = 16;
    private const long MemoryTotal = 32L * 1024 * 1024 * 1024;
    private static readonly long BootTicks = new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero).UtcTicks;

    private readonly List<DemoProcess> _processes;
    private readonly List<StartupItem> _startup;
    private readonly HashSet<int> _ended = [];
    private readonly Lock _gate = new();
    private int _tick;
    private long _diskRead;
    private long _diskWrite;
    private long _netSent;
    private long _netReceived;
    private long _cpuBusy;
    private long _cpuTotal;

    public DemoSource()
    {
        _processes = Seed();
        _startup = SeedStartup();
    }

    public string Name => "Demo";

    public SourceFeatures Features => SourceFeatures.ProcessDiskIo | SourceFeatures.ProcessNetwork |
                                      SourceFeatures.DiskActiveTime | SourceFeatures.StartupToggle |
                                      SourceFeatures.EndProcess | SourceFeatures.Gpu;

    public IReadOnlyList<string> Notes { get; } = ["Demo mode shows simulated data. Nothing on this PC is changed."];

    public IStartupSource Startup => this;

    public IProcessController Processes => this;

    public RawSnapshot Capture()
    {
        lock (_gate)
        {
            _tick++;
            var t = _tick;
            var procs = new List<RawProcess>();
            double totalCpu = 0;
            long used = 6L * 1024 * 1024 * 1024;
            double diskActive = 4;
            double gpuTotal = 0;
            foreach (var p in _processes)
            {
                if (_ended.Contains(p.Pid) || !p.AliveAt(t))
                {
                    continue;
                }

                var cpu = p.CpuAt(t);
                totalCpu += cpu;
                p.CpuSeconds += cpu / 100.0 * Cores;
                var mem = p.MemoryAt(t);
                used += mem;
                var io = p.IoAt(t);
                p.Io += io;
                diskActive += io / (6.0 * 1024 * 1024);
                var net = p.NetAt(t);
                p.Net += net;
                _diskRead += (long)(io * 0.7);
                _diskWrite += (long)(io * 0.3);
                _netReceived += (long)(net * 0.8);
                _netSent += (long)(net * 0.2);
                var gpu = p.GpuAt(t);
                gpuTotal += gpu;
                procs.Add(new RawProcess(p.Pid, p.ParentPid, p.Name, BootTicks + TimeSpan.FromSeconds(p.StartAt).Ticks,
                    TimeSpan.FromSeconds(p.CpuSeconds), mem, (long)(mem * 0.82), p.Io, p.Io / 3, p.Threads, p.Path, p.Net,
                    gpu, p.GpuMemoryMb > 0 ? (long)(p.GpuMemoryMb * 1024 * 1024) : 0));
            }

            totalCpu = Math.Min(100, totalCpu + 1.5);
            _cpuTotal += 10_000_000L * Cores;
            _cpuBusy += (long)(10_000_000L * Cores * totalCpu / 100.0);
            var now = new DateTimeOffset(BootTicks, TimeSpan.Zero) + TimeSpan.FromMinutes(42) + TimeSpan.FromSeconds(t);
            var system = new RawSystem(now, _cpuBusy, _cpuTotal, MemoryTotal, Math.Min(used, MemoryTotal), _diskRead,
                _diskWrite, Math.Min(100, diskActive), _netSent, _netReceived, Cores, Math.Min(100, gpuTotal + 0.8));
            return new RawSnapshot(system, procs, TimeSpan.FromSeconds(t));
        }
    }

    public EndProcessOutcome Terminate(ProcessKey key)
    {
        lock (_gate)
        {
            var p = _processes.Find(x => x.Pid == key.Pid && !_ended.Contains(x.Pid));
            if (p is null || BootTicks + TimeSpan.FromSeconds(p.StartAt).Ticks != key.StartTicks)
            {
                return EndProcessOutcome.NotFound;
            }

            if (ProcessSafety.IsProtected(p.Name, p.Pid))
            {
                return EndProcessOutcome.Protected;
            }

            _ended.Add(p.Pid);
            foreach (var child in _processes.Where(c => c.ParentPid == p.Pid && c.Name == p.Name))
            {
                _ended.Add(child.Pid);
            }

            return EndProcessOutcome.Ended;
        }
    }

    public IReadOnlyList<StartupItem> List()
    {
        lock (_gate)
        {
            return [.. _startup];
        }
    }

    public ToggleOutcome SetEnabled(StartupItem item, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_gate)
        {
            var index = _startup.FindIndex(s => s.Id == item.Id);
            if (index < 0)
            {
                return ToggleOutcome.NotFound;
            }

            if (!_startup[index].CanToggle)
            {
                return ToggleOutcome.NotAllowed;
            }

            _startup[index] = _startup[index] with { Enabled = enabled };
            return ToggleOutcome.Changed;
        }
    }

    public void Dispose()
    {
    }

    private static List<DemoProcess> Seed()
    {
        const string win = @"C:\Windows\System32\";
        const string pf = @"C:\Program Files\";
        var list = new List<DemoProcess>
        {
            new(4, 0, "System", null, 0.4, 0.2, 2, 180),
            new(132, 4, "Registry", null, 0, 70, 0, 4),
            new(512, 4, "smss.exe", win + "smss.exe", 0, 1, 0, 2),
            new(708, 696, "csrss.exe", win + "csrss.exe", 0.1, 6, 0, 13),
            new(796, 696, "wininit.exe", win + "wininit.exe", 0, 7, 0, 3),
            new(940, 796, "services.exe", win + "services.exe", 0.1, 11, 0.1, 8),
            new(968, 796, "lsass.exe", win + "lsass.exe", 0.1, 24, 0.1, 10),
            new(1132, 940, "svchost.exe", win + "svchost.exe", 0.2, 32, 0.1, 22),
            new(1244, 940, "svchost.exe", win + "svchost.exe", 0.1, 18, 0.1, 15),
            new(1588, 940, "svchost.exe", win + "svchost.exe", 0.3, 54, 0.4, 31),
            new(2012, 940, "MsMpEng.exe", @"C:\ProgramData\Microsoft\Windows Defender\Platform\MsMpEng.exe", 0.8, 290, 3, 44),
            new(2240, 940, "spoolsv.exe", win + "spoolsv.exe", 0, 14, 0, 9),
            new(1402, 796, "dwm.exe", win + "dwm.exe", 0.6, 120, 0, 18) { Gpu = 2.5, GpuMemoryMb = 210 },
            new(3316, 3290, "explorer.exe", @"C:\Windows\explorer.exe", 0.9, 186, 0.3, 96) { Gpu = 0.3, GpuMemoryMb = 40 },
            new(4120, 3316, "Code.exe", pf + @"Microsoft VS Code\Code.exe", 1.8, 410, 0.4, 42) { Wave = 0.9 },
            new(4188, 4120, "Code.exe", pf + @"Microsoft VS Code\Code.exe", 2.2, 620, 0.2, 28),
            new(4232, 4120, "Code.exe", pf + @"Microsoft VS Code\Code.exe", 0.6, 240, 0.1, 19),
            new(4300, 4120, "node.exe", pf + @"nodejs\node.exe", 0.9, 360, 0.6, 14) { GrowthMbPerSec = 9 },
            new(5016, 3316, "chrome.exe", pf + @"Google\Chrome\Application\chrome.exe", 1.4, 380, 0.5, 51, 0.9),
            new(5102, 5016, "chrome.exe", pf + @"Google\Chrome\Application\chrome.exe", 3.1, 520, 0.1, 24, 1.6) { Wave = 2.5, Gpu = 3.5, GpuMemoryMb = 380 },
            new(5144, 5016, "chrome.exe", pf + @"Google\Chrome\Application\chrome.exe", 0.7, 310, 0, 18, 0.3),
            new(5190, 5016, "chrome.exe", pf + @"Google\Chrome\Application\chrome.exe", 0.4, 210, 0, 16),
            new(5233, 5016, "chrome.exe", pf + @"Google\Chrome\Application\chrome.exe", 0.2, 140, 0, 14),
            new(6020, 3316, "Spotify.exe", @"C:\Users\Rachit\AppData\Roaming\Spotify\Spotify.exe", 0.7, 260, 0.1, 37, 0.4),
            new(6488, 3316, "Teams.exe", @"C:\Users\Rachit\AppData\Local\Microsoft\Teams\Teams.exe", 1.1, 450, 0.2, 58, 0.2),
            new(7112, 3316, "WindowsTerminal.exe", pf + @"WindowsApps\WindowsTerminal.exe", 0.3, 96, 0, 21),
            new(7180, 7112, "pwsh.exe", pf + @"PowerShell\7\pwsh.exe", 0.1, 88, 0, 18),
            new(7406, 7180, "MSBuild.exe", pf + @"dotnet\MSBuild.exe", 0.2, 180, 0.4, 24) { SpikeFrom = 30, SpikeTo = 62, SpikeCpu = 64 },
            new(7460, 7406, "VBCSCompiler.exe", pf + @"dotnet\VBCSCompiler.exe", 0.1, 240, 0.2, 20) { SpikeFrom = 34, SpikeTo = 60, SpikeCpu = 24 },
            new(8012, 940, "SearchIndexer.exe", win + "SearchIndexer.exe", 0.2, 44, 1.2, 17) { SpikeFrom = 70, SpikeTo = 85, SpikeIo = 140 },
            new(8840, 8012, "SearchProtocolHost.exe", win + "SearchProtocolHost.exe", 0.4, 16, 0.6, 8) { StartAt = 2540, LiveFor = 18, Period = 45 },
            new(9104, 940, "OneDrive.exe", @"C:\Users\Rachit\AppData\Local\Microsoft\OneDrive\OneDrive.exe", 0.3, 120, 0.8, 26, 1.1),
            new(9512, 3316, "blender.exe", pf + @"Blender Foundation\Blender 4.2\blender.exe", 0.4, 900, 0.1, 52)
            {
                Gpu = 0.5, GpuMemoryMb = 2400, SpikeFrom = 58, SpikeTo = 110, SpikeCpu = 12, SpikeGpu = 94,
            },
            new(9320, 3316, "tracepad.exe", @"C:\Users\Rachit\Apps\tracepad\tracepad.exe", 0.6, 92, 0, 23),
        };
        foreach (var p in list.Where(p => p.StartAt == 0))
        {
            p.StartAt = 40 + p.Pid / 10.0;
        }

        return list;
    }

    private static List<StartupItem> SeedStartup()
    {
        const string run = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run";
        const string runAll = @"HKLM\Software\Microsoft\Windows\CurrentVersion\Run";
        return
        [
            new("demo-onedrive", "Microsoft OneDrive", @"""C:\Users\Rachit\AppData\Local\Microsoft\OneDrive\OneDrive.exe"" /background",
                @"C:\Users\Rachit\AppData\Local\Microsoft\OneDrive\OneDrive.exe", StartupKind.RegistryRun, StartupScope.CurrentUser, true,
                "Microsoft Corporation", true, run),
            new("demo-spotify", "Spotify", @"C:\Users\Rachit\AppData\Roaming\Spotify\Spotify.exe --autostart --minimized",
                @"C:\Users\Rachit\AppData\Roaming\Spotify\Spotify.exe", StartupKind.RegistryRun, StartupScope.CurrentUser, false,
                "Spotify AB", true, run),
            new("demo-teams", "Microsoft Teams", @"C:\Users\Rachit\AppData\Local\Microsoft\Teams\Update.exe --processStart ""Teams.exe""",
                @"C:\Users\Rachit\AppData\Local\Microsoft\Teams\Update.exe", StartupKind.RegistryRun, StartupScope.CurrentUser, true,
                "Microsoft Corporation", true, run),
            new("demo-discord", "Discord", @"C:\Users\Rachit\AppData\Local\Discord\Update.exe --processStart Discord.exe",
                @"C:\Users\Rachit\AppData\Local\Discord\Update.exe", StartupKind.RegistryRun, StartupScope.CurrentUser, false,
                "Discord Inc.", true, run),
            new("demo-security", "Windows Security notification icon", @"%windir%\system32\SecurityHealthSystray.exe",
                @"C:\Windows\system32\SecurityHealthSystray.exe", StartupKind.RegistryRun, StartupScope.AllUsers, true,
                "Microsoft Corporation", false, runAll),
            new("demo-realtek", "Realtek HD Audio Universal Service", @"""C:\Windows\System32\RtkAudUService64.exe"" -background",
                @"C:\Windows\System32\RtkAudUService64.exe", StartupKind.RegistryRun, StartupScope.AllUsers, true,
                "Realtek Semiconductor", false, runAll),
            new("demo-notes", "Sticky notes helper", @"C:\Users\Rachit\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\Notes.lnk",
                @"C:\Users\Rachit\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\Notes.lnk", StartupKind.StartupFolder,
                StartupScope.CurrentUser, true, null, true, "Startup folder") { TargetExists = false },
        ];
    }

    private sealed class DemoProcess(int pid, int parentPid, string name, string? path, double cpu, double memMb, double ioMb,
        int threads, double netMb = 0)
    {
        public int Pid { get; } = pid;
        public int ParentPid { get; } = parentPid;
        public string Name { get; } = name;
        public string? Path { get; } = path;
        public int Threads { get; } = threads;
        public double StartAt { get; set; }
        public double LiveFor { get; init; }
        public double Period { get; init; }
        public double Wave { get; init; } = 0.5;
        public double GrowthMbPerSec { get; init; }
        public int SpikeFrom { get; init; } = -1;
        public int SpikeTo { get; init; } = -1;
        public double SpikeCpu { get; init; }
        public double SpikeIo { get; init; }
        public double Gpu { get; init; }
        public double GpuMemoryMb { get; init; }
        public double SpikeGpu { get; init; }
        public double CpuSeconds { get; set; }
        public long Io { get; set; }
        public long Net { get; set; }

        public bool AliveAt(int t)
        {
            if (Period <= 0)
            {
                return true;
            }

            var phase = (t + Pid) % Period;
            return phase < LiveFor;
        }

        private bool Spiking(int t) => t >= SpikeFrom && t <= SpikeTo;

        public double CpuAt(int t)
        {
            var wave = Math.Sin(t * 0.37 + Pid) * Wave + Math.Sin(t * 0.11 + Pid * 0.3) * Wave * 0.6;
            var value = Math.Max(0, cpu + wave);
            if (Spiking(t))
            {
                value = SpikeCpu + Math.Sin(t * 0.9) * 4;
            }

            return value;
        }

        public long MemoryAt(int t)
        {
            var mb = memMb * (1 + Math.Sin(t * 0.05 + Pid) * 0.03) + GrowthMbPerSec * t;
            if (Spiking(t) && SpikeCpu > 0)
            {
                mb *= 2.2;
            }

            return (long)(mb * 1024 * 1024);
        }

        public long IoAt(int t)
        {
            var mb = Math.Max(0, ioMb * (1 + Math.Sin(t * 0.5 + Pid)));
            if (Spiking(t) && SpikeIo > 0)
            {
                mb = SpikeIo + Math.Sin(t) * 20;
            }

            return (long)(mb * 1024 * 1024);
        }

        public double GpuAt(int t)
        {
            if (Spiking(t) && SpikeGpu > 0)
            {
                return Math.Clamp(SpikeGpu + Math.Sin(t * 0.8) * 4, 0, 100);
            }

            return Gpu <= 0 ? 0 : Math.Max(0, Gpu * (1 + Math.Sin(t * 0.3 + Pid) * 0.4));
        }

        public long NetAt(int t) => (long)(Math.Max(0, netMb * (1 + Math.Sin(t * 0.7 + Pid * 0.5))) * 1024 * 1024);
    }
}
