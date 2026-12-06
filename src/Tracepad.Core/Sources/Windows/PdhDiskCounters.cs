using System.Runtime.Versioning;

namespace Tracepad.Core.Sources.Windows;

[SupportedOSPlatform("windows")]
internal sealed class PdhDiskCounters : IDisposable
{
    private nint _query;
    private readonly nint _read;
    private readonly nint _write;
    private readonly nint _idle;

    private PdhDiskCounters(nint query, nint read, nint write, nint idle)
    {
        _query = query;
        _read = read;
        _write = write;
        _idle = idle;
        _ = Native.PdhCollectQueryData(_query);
    }

    public static PdhDiskCounters? TryCreate()
    {
        try
        {
            if (Native.PdhOpenQuery(null, 0, out var query) != 0)
            {
                return null;
            }

            if (Native.PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\Disk Read Bytes/sec", 0, out var read) != 0
                || Native.PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\Disk Write Bytes/sec", 0, out var write) != 0
                || Native.PdhAddEnglishCounter(query, @"\PhysicalDisk(_Total)\% Idle Time", 0, out var idle) != 0)
            {
                _ = Native.PdhCloseQuery(query);
                return null;
            }

            return new PdhDiskCounters(query, read, write, idle);
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    public (double ReadPerSec, double WritePerSec, double ActivePercent)? Read()
    {
        if (_query == 0 || Native.PdhCollectQueryData(_query) != 0)
        {
            return null;
        }

        var read = Value(_read);
        var write = Value(_write);
        var idle = Value(_idle);
        if (read is null || write is null)
        {
            return null;
        }

        return (read.Value, write.Value, idle is { } i ? Math.Clamp(100 - i, 0, 100) : 0);
    }

    private static double? Value(nint counter) =>
        Native.PdhGetFormattedCounterValue(counter, Native.PdhFmtDouble, out _, out var value) == 0 && value.CStatus == 0
            ? value.DoubleValue
            : null;

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = Native.PdhCloseQuery(_query);
            _query = 0;
        }
    }
}
