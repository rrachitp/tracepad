using Tracepad.Cli;

namespace Tracepad.Tests.Core;

public sealed class CliTests
{
    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = await CliRunner.RunAsync(args, stdout, stderr, TestContext.Current.CancellationToken);
        return (code, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task SnapshotPrintsTopProcesses()
    {
        var (code, output, _) = await Run("snapshot", "--demo", "--top", "3", "--sort", "memory");
        Assert.Equal(0, code);
        Assert.Contains("NAME", output, StringComparison.Ordinal);
        Assert.Contains("Code.exe", output, StringComparison.Ordinal);
        Assert.Equal(3, output.Split('\n').Count(l => l.Contains(".exe", StringComparison.Ordinal) || l.Contains("Registry", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task WatchReportsTheDemoSlowdown()
    {
        var (code, output, _) = await Run("watch", "--demo", "--seconds", "70");
        Assert.Equal(0, code);
        Assert.Contains("High CPU usage", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportWritesCsv()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tracepad-{Guid.NewGuid():N}.csv");
        try
        {
            var (code, _, _) = await Run("export", "processes", "--out", path, "--demo", "--seconds", "2");
            Assert.Equal(0, code);
            Assert.StartsWith("pid,parent_pid", File.ReadAllText(path).TrimStart('﻿'), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("snapshot", "--top")]
    [InlineData("snapshot", "--top", "x")]
    [InlineData("snapshot", "--sort", "name")]
    [InlineData("export", "processes")]
    [InlineData("snapshot", "--nope")]
    public async Task BadArgumentsReturnUsageError(params string[] args)
    {
        var (code, _, err) = await Run(args);
        Assert.Equal(2, code);
        Assert.Contains("Usage", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HelpAndVersionSucceed()
    {
        Assert.Equal(0, (await Run("--help")).Code);
        var version = typeof(Tracepad.Core.Format).Assembly.GetName().Version!.ToString(3);
        Assert.Contains(version, (await Run("--version")).Out, StringComparison.Ordinal);
    }
}
