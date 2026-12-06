using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tracepad.Core.Sources.Windows;

[SupportedOSPlatform("windows")]
internal sealed class PdhGpuCounters : IDisposable
{
    private const uint PdhMoreData = 0x800007D2;
    private const int MaxBuffer = 16 * 1024 * 1024;
    private nint _query;
    private readonly nint _engines;
    private readonly nint _memory;

    private PdhGpuCounters(nint query, nint engines, nint memory)
    {
        _query = query;
        _engines = engines;
        _memory = memory;
        _ = Native.PdhCollectQueryData(_query);
    }

    public static PdhGpuCounters? TryCreate()
    {
        try
        {
            if (Native.PdhOpenQuery(null, 0, out var query) != 0)
            {
                return null;
            }

            if (Native.PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", 0, out var engines) != 0)
            {
                _ = Native.PdhCloseQuery(query);
                return null;
            }

            if (Native.PdhAddEnglishCounter(query, @"\GPU Process Memory(*)\Dedicated Usage", 0, out var memory) != 0)
            {
                memory = 0;
            }

            return new PdhGpuCounters(query, engines, memory);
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

    public GpuUsage? Read()
    {
        if (_query == 0 || Native.PdhCollectQueryData(_query) != 0)
        {
            return null;
        }

        var engines = ReadArray(_engines);
        if (engines is null)
        {
            return null;
        }

        return GpuUsage.Aggregate(engines, _memory == 0 ? [] : ReadArray(_memory) ?? []);
    }

    private static List<KeyValuePair<string, double>>? ReadArray(nint counter)
    {
        uint size = 0;
        var status = Native.PdhGetFormattedCounterArray(counter, Native.PdhFmtDouble | Native.PdhFmtNoCap100, ref size, out _, 0);
        if (status != PdhMoreData || size == 0 || size > MaxBuffer)
        {
            return status == 0 ? [] : null;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            status = Native.PdhGetFormattedCounterArray(counter, Native.PdhFmtDouble | Native.PdhFmtNoCap100, ref size, out var count, buffer);
            if (status != 0)
            {
                return null;
            }

            // PDH_FMT_COUNTERVALUE_ITEM_W: a string pointer, then PDH_FMT_COUNTERVALUE (CStatus at +0, double at +8),
            // which is 8-byte aligned, so every item is 24 bytes on both 32- and 64-bit Windows.
            const int valueOffset = 8;
            const int stride = 24;
            var result = new List<KeyValuePair<string, double>>((int)count);
            for (var i = 0; i < count; i++)
            {
                var item = buffer + (i * stride);
                var name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(item));
                var itemStatus = (uint)Marshal.ReadInt32(item + valueOffset);
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item + valueOffset + 8));
                if (name is not null && itemStatus == 0)
                {
                    result.Add(new KeyValuePair<string, double>(name, value));
                }
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = Native.PdhCloseQuery(_query);
            _query = 0;
        }
    }
}
