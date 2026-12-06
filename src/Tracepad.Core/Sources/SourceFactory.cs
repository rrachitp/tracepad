using Tracepad.Core.Sampling;
using Tracepad.Core.Sources.Windows;

namespace Tracepad.Core.Sources;

public static class SourceFactory
{
    public static ISystemSource Create(bool demo)
    {
        if (demo)
        {
            return new DemoSource();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsSource();
        }

        if (OperatingSystem.IsLinux() && Directory.Exists("/proc"))
        {
            return new LinuxProcSource();
        }

        return new DemoSource();
    }
}
