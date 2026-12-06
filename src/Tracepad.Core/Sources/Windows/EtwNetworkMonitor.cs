using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;

namespace Tracepad.Core.Sources.Windows;

[SupportedOSPlatform("windows")]
internal sealed class EtwNetworkMonitor : IDisposable
{
    private const string SessionName = "Tracepad-Network";
    private readonly ConcurrentDictionary<int, long> _bytes = new();
    private readonly TraceEventSession _session;
    private readonly Thread _thread;

    private EtwNetworkMonitor(TraceEventSession session)
    {
        _session = session;
        var kernel = session.Source.Kernel;
        kernel.TcpIpSend += d => Add(d.ProcessID, d.size);
        kernel.TcpIpRecv += d => Add(d.ProcessID, d.size);
        kernel.TcpIpSendIPV6 += d => Add(d.ProcessID, d.size);
        kernel.TcpIpRecvIPV6 += d => Add(d.ProcessID, d.size);
        kernel.UdpIpSend += d => Add(d.ProcessID, d.size);
        kernel.UdpIpRecv += d => Add(d.ProcessID, d.size);
        kernel.UdpIpSendIPV6 += d => Add(d.ProcessID, d.size);
        kernel.UdpIpRecvIPV6 += d => Add(d.ProcessID, d.size);
        _thread = new Thread(() =>
        {
            try
            {
                session.Source.Process();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        })
        { IsBackground = true, Name = "tracepad-etw" };
        _thread.Start();
    }

    public static EtwNetworkMonitor? TryStart(out string? error)
    {
        error = null;
        TraceEventSession? session = null;
        try
        {
            session = new TraceEventSession(SessionName) { StopOnDispose = true };
            session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
            return new EtwNetworkMonitor(session);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException or NotSupportedException)
        {
            session?.Dispose();
            error = ex.Message;
            return null;
        }
    }

    private void Add(int pid, int size)
    {
        if (pid > 0 && size > 0)
        {
            _bytes.AddOrUpdate(pid, size, (_, old) => old + size);
        }
    }

    public long? BytesFor(int pid) => _bytes.TryGetValue(pid, out var value) ? value : 0;

    public void Dispose()
    {
        _session.Dispose();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}
