using Tracepad.Core.Model;
using Tracepad.Core.Startup;

namespace Tracepad.Core.Sampling;

public interface ISystemSource : IDisposable
{
    string Name { get; }

    SourceFeatures Features { get; }

    IReadOnlyList<string> Notes { get; }

    RawSnapshot Capture();

    IStartupSource Startup { get; }

    IProcessController Processes { get; }
}

public enum EndProcessOutcome { Ended, NotFound, Protected, AccessDenied, Failed }

public interface IProcessController
{
    EndProcessOutcome Terminate(ProcessKey key);
}
