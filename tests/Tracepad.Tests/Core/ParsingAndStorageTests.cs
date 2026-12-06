using Tracepad.Core;
using Tracepad.Core.Export;
using Tracepad.Core.Model;
using Tracepad.Core.Settings;
using Tracepad.Core.Sources;
using Tracepad.Core.Startup;
using Tracepad.Theme;

namespace Tracepad.Tests.Core;

public sealed class ParsingAndStorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tracepad-tests").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(@"""C:\Program Files\App\app.exe"" --min", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Program Files\App\app.exe --min", @"C:\Program Files\App\app.exe")]
    [InlineData(@"C:\Tools\run.cmd", @"C:\Tools\run.cmd")]
    [InlineData(@"rundll32.exe shell32.dll,Control_RunDLL", "rundll32.exe")]
    [InlineData(@"/usr/bin/syncthing serve --no-browser", "/usr/bin/syncthing")]
    [InlineData("", null)]
    public void ExtractsTheExecutableFromACommandLine(string command, string? expected) =>
        Assert.Equal(expected, StartupParsing.ExtractExecutable(command, s => s));

    [Fact]
    public void ExpandsEnvironmentVariablesInCommands() =>
        Assert.Equal(@"C:\Windows\system32\x.exe", StartupParsing.ExtractExecutable(@"%windir%\system32\x.exe /q",
            s => s.Replace("%windir%", @"C:\Windows", StringComparison.Ordinal)));

    [Fact]
    public void StartupApprovedBytesRoundTrip()
    {
        Assert.True(StartupParsing.IsApprovedEnabled(null));
        Assert.True(StartupParsing.IsApprovedEnabled([0x02, 0, 0, 0]));
        Assert.True(StartupParsing.IsApprovedEnabled([0x06, 0, 0, 0]));
        Assert.False(StartupParsing.IsApprovedEnabled([0x03, 0, 0, 0]));
        var disabled = StartupParsing.BuildApproved(false, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(12, disabled.Length);
        Assert.False(StartupParsing.IsApprovedEnabled(disabled));
        Assert.NotEqual(0L, BitConverter.ToInt64(disabled, 4));
        Assert.True(StartupParsing.IsApprovedEnabled(StartupParsing.BuildApproved(true, DateTimeOffset.UtcNow)));
    }

    [Fact]
    public void ParsesDesktopEntries()
    {
        var (name, exec, enabled) = StartupParsing.ParseDesktopEntry(
            ["[Desktop Entry]", "Name=Syncthing", "Name[de]=Sync", "Exec=/usr/bin/syncthing", "X-GNOME-Autostart-enabled=false", "[Action x]", "Exec=other"]);
        Assert.Equal("Syncthing", name);
        Assert.Equal("/usr/bin/syncthing", exec);
        Assert.False(enabled);
    }

    [Fact]
    public void XdgAutostartToggleRewritesTheFileAndRejectsTraversal()
    {
        File.WriteAllLines(Path.Combine(_dir, "sync.desktop"), ["[Desktop Entry]", "Name=Sync", "Exec=/usr/bin/sync --x"]);
        var source = new XdgAutostartSource(_dir);
        var item = Assert.Single(source.List());
        Assert.True(item.Enabled);
        Assert.Equal(ToggleOutcome.Changed, source.SetEnabled(item, false));
        Assert.False(Assert.Single(source.List()).Enabled);
        Assert.Equal(ToggleOutcome.NotAllowed, source.SetEnabled(item with { Id = "xdg:../evil.desktop" }, false));
        Assert.Equal(ToggleOutcome.NotFound, source.SetEnabled(item with { Id = "xdg:missing.desktop" }, false));
    }

    [Fact]
    public void ParsesProcStatWithAwkwardNames()
    {
        var stat = ProcParsers.ParseProcessStat("123 (my (odd) app) S 1 123 123 0 -1 4194560 100 0 0 0 250 50 0 0 20 0 7 0 98765 1000 50");
        Assert.NotNull(stat);
        Assert.Equal("my (odd) app", stat.Value.Name);
        Assert.Equal(1, stat.Value.ParentPid);
        Assert.Equal(250, stat.Value.UserTicks);
        Assert.Equal(50, stat.Value.SystemTicks);
        Assert.Equal(7, stat.Value.Threads);
        Assert.Equal(98765, stat.Value.StartTicks);
        Assert.Null(ProcParsers.ParseProcessStat("garbage"));
    }

    [Fact]
    public void ParsesProcSystemFiles()
    {
        var (busy, total, cores) = ProcParsers.ParseCpu(["cpu  100 0 50 800 50 0 0 0 0 0", "cpu0 1 0 0 0", "cpu1 1 0 0 0", "intr 1"]);
        Assert.Equal(1000, total);
        Assert.Equal(150, busy);
        Assert.Equal(2, cores);
        Assert.Equal((2048L * 1024, 1024L * 1024), ProcParsers.ParseMeminfo(["MemTotal: 2048 kB", "MemAvailable: 1024 kB"]));
        var (read, write) = ProcParsers.ParseDiskstats(["8 0 sda 1 0 10 0 1 0 20 0 0 0 0", "8 1 sda1 1 0 999 0 1 0 999 0 0 0 0",
            "259 0 nvme0n1 1 0 4 0 1 0 6 0", "259 1 nvme0n1p1 1 0 999 0 1 0 999 0", "7 0 loop0 1 0 999 0 1 0 999 0"]);
        Assert.Equal(14 * 512, read);
        Assert.Equal(26 * 512, write);
        var (sent, received) = ProcParsers.ParseNetDev(["Inter-| head", " face |bytes", "    lo: 999 0 0 0 0 0 0 0 999 0", "  eth0: 100 1 0 0 0 0 0 0 200 2"]);
        Assert.Equal((200L, 100L), (sent, received));
    }

    [Fact]
    public void CsvNeutralisesFormulasAndQuotesFields()
    {
        Assert.Equal("'=cmd()", CsvExport.Escape("=cmd()"));
        Assert.Equal("\"'+1,2\"", CsvExport.Escape("+1,2"));
        Assert.Equal("\"say \"\"hi\"\"\"", CsvExport.Escape("say \"hi\""));
        var csv = CsvExport.Processes([new ProcessStats(new ProcessKey(5, 1), 1, "@evil", null, 1.5, 10, 5, null, null, 2, null)]);
        Assert.Contains("'@evil", csv, StringComparison.Ordinal);
        Assert.StartsWith("pid,parent_pid,name", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CsvWriteIsAtomic()
    {
        var path = Path.Combine(_dir, "out.csv");
        await CsvExport.WriteAsync(path, "a,b\n", TestContext.Current.CancellationToken);
        Assert.Equal("a,b\n", (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).TrimStart('\uFEFF'));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void SettingsRoundTripAndRecoverFromBadFiles()
    {
        var store = new SettingsStore(Path.Combine(_dir, "nested", "settings.json"));
        Assert.Equal(new AppSettings().SampleIntervalMs, store.Load().SampleIntervalMs);
        var custom = new AppSettings { SampleIntervalMs = 2000, Appearance = new AppearancePrefs { Seed = "#DC2626", Mode = ThemeMode.Dark } };
        Assert.True(store.Save(custom));
        var loaded = store.Load();
        Assert.Equal(2000, loaded.SampleIntervalMs);
        Assert.Equal("#DC2626", loaded.Appearance.Seed);
        Assert.Equal(ThemeMode.Dark, loaded.Appearance.Mode);
        Assert.Contains("\"mode\": \"Dark\"", File.ReadAllText(store.Path), StringComparison.Ordinal);

        File.WriteAllText(store.Path, "{ not json");
        Assert.Equal(1000, store.Load().SampleIntervalMs);
        File.WriteAllText(store.Path, new string(' ', (int)SettingsStore.MaxFileBytes + 10));
        Assert.Equal(1000, store.Load().SampleIntervalMs);
        File.WriteAllText(store.Path, """{ "sampleIntervalMs": 5, "historyMinutes": 900, "lastPage": "../../x" }""");
        var clamped = store.Load();
        Assert.Equal(500, clamped.SampleIntervalMs);
        Assert.Equal(60, clamped.HistoryMinutes);
        Assert.Equal("overview", clamped.LastPage);
    }

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1536, "1.50 KB")]
    [InlineData(10.5 * 1024 * 1024, "10.5 MB")]
    [InlineData(300L * 1024 * 1024 * 1024, "300 GB")]
    [InlineData(-5, "0 B")]
    public void FormatsBytes(double bytes, string expected) => Assert.Equal(expected, Format.Bytes(bytes));

    [Fact]
    public void FormatsDurations()
    {
        Assert.Equal("42 s", Format.Duration(TimeSpan.FromSeconds(42)));
        Assert.Equal("2 min 5 s", Format.Duration(TimeSpan.FromSeconds(125)));
        Assert.Equal("3 h 4 min", Format.Duration(TimeSpan.FromMinutes(184)));
        Assert.Equal("0 s", Format.Duration(TimeSpan.FromSeconds(-1)));
    }
}
