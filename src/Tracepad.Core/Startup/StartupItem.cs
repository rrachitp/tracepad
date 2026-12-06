namespace Tracepad.Core.Startup;

public enum StartupScope { CurrentUser, AllUsers }

public enum StartupKind { RegistryRun, RegistryRun32, StartupFolder, Autostart }

public sealed record StartupItem(
    string Id,
    string Name,
    string Command,
    string? TargetPath,
    StartupKind Kind,
    StartupScope Scope,
    bool Enabled,
    string? Publisher,
    bool CanToggle,
    string Location)
{
    public bool TargetExists { get; init; } = true;
}

public enum ToggleOutcome { Changed, NotAllowed, NotFound, Failed }

public interface IStartupSource
{
    IReadOnlyList<StartupItem> List();

    ToggleOutcome SetEnabled(StartupItem item, bool enabled);
}

public sealed class EmptyStartupSource : IStartupSource
{
    public IReadOnlyList<StartupItem> List() => [];

    public ToggleOutcome SetEnabled(StartupItem item, bool enabled) => ToggleOutcome.NotAllowed;
}
