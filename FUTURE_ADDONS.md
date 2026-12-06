# Future add-ons

A backlog of improvements, written so a contributor (human or AI) can pick one up without extra context.
Each item lists why it matters, where the code goes, a suggested approach and how to know it's done.

## How to work on this repo

1. Read `README.md` (architecture and design notes) and skim `src/Tracepad.Core/Sampling/ISystemSource.cs`.
2. Keep the layering: `Tracepad.Theme` and `Tracepad.Core` must not reference Avalonia. Windows-only code lives in
   `src/Tracepad.Core/Sources/Windows/`, is marked `[SupportedOSPlatform("windows")]` and degrades gracefully
   (feature flag off plus a note in `ISystemSource.Notes`) when an API fails or needs elevation.
3. Every new data point needs a `DemoSource` equivalent so the UI, screenshots and tests work everywhere.
4. Definition of done for every item:
   - `dotnet format Tracepad.slnx --verify-no-changes` and `dotnet build -c Release` are clean (warnings are errors).
   - New logic has unit tests; new UI has a case in `tests/Tracepad.Tests/Ui/UiSmokeTests.cs`.
   - UI uses the theme resources (`b.*`, `c.*`, `f.*`, `r.*`), never hard-coded colours, and statuses keep an icon plus a word.
   - Screenshots regenerated with `dotnet run --project tools/Tracepad.Screenshots -- docs/screenshots` and checked
     at 1320×860 and 960×640 for overlap or clipping.
   - README feature table and this file updated (move the item to "Done" with the version).
   - Any number added to the README comes from an actual run.
5. Security rules: no shell string concatenation with user data (use `ProcessStartInfo.ArgumentList`), validate IDs
   and paths before writing anything, ask for confirmation before destructive actions, keep the app network-free
   unless an item explicitly adds an opt-in feature.

Priorities: **P1** next release, **P2** soon, **P3** later.

---

## P1

### F1. GPU usage per process
- **Why:** GPU-heavy apps (games, browsers, AI tools) are a common cause of slowdowns and are invisible today.
- **Where:** `Sources/Windows/PdhGpuCounters.cs` (new), `WindowsSource.cs`, `Model/Samples.cs` (`RawProcess.GpuPercent`,
  `SystemStats.GpuPercent`), `RateCalculator`, `DemoSource`, Overview tile + chart, Processes column, `SlowdownDetector` (`EventKind.HighGpu`).
- **Approach:** PDH wildcard counter `\GPU Engine(*)\Utilization Percentage` via `PdhAddEnglishCounter` +
  `PdhGetFormattedCounterArray`. Instance names look like `pid_1234_luid_..._engtype_3D`. Sum per PID across engines,
  and take the max across engine types for the system total. Dedicated memory comes from `\GPU Process Memory(*)\Dedicated Usage`.
- **Done when:** a GPU column and tile appear on Windows, hidden when the counters are missing; parser unit tests use
  sample instance names; the demo shows a GPU spike.

### F2. Alert rules and Windows notifications
- **Why:** the timeline is useful after the fact; users also want to be told when a slowdown starts.
- **Where:** `Core/Analysis/AlertRules.cs` (new), `AppSettings` (rules list), Settings page section, `App/Platform/Notifications.cs`.
- **Approach:** subscribe to `SlowdownDetector.EventRaised`; rules filter on kind, minimum duration and process name,
  with a cooldown per rule. Use Windows toast notifications through the Windows App SDK app-notification API, or a tray
  balloon fallback. In-app toasts are the cross-platform fallback.
- **Done when:** rules can be added and removed in Settings, persist, respect cooldowns (unit tested with a fake
  clock), and notifications never fire more than once per cooldown.

### F3. Keep the timeline and history across sessions
- **Why:** slowdowns often happen while the app is closed or minimised; history disappears on restart.
- **Where:** `Core/Storage/HistoryStore.cs` (new), `SystemMonitor`, Timeline page (date range picker).
- **Approach:** append-only JSON Lines files per day in `%LOCALAPPDATA%\tracepad\history\`, holding minute-level
  aggregates (avg/max per metric plus top 3 processes) and all warning events. Rotate after a configurable number of
  days (default 7). Use SQLite (`Microsoft.Data.Sqlite`) only if queries become complex.
- **Done when:** events survive a restart; files are size-capped; a corrupt line is skipped, not fatal (tested);
  Settings shows the disk space used and a "Clear history" button that asks first.

### F4. Background mode with tray icon
- **Why:** a monitor is most useful when it keeps recording while the window is closed.
- **Where:** `App.axaml` (`TrayIcon`), `MainWindow` (close to tray option), `AppSettings` (`StartMinimized`, `CloseToTray`).
- **Approach:** Avalonia `TrayIcon` with a menu (Open, Pause, Quit) and a tooltip showing live CPU and memory. Lower
  the sampling interval to 2 s while hidden.
- **Done when:** closing the window keeps sampling when enabled; Quit really exits and disposes the ETW session.

## P2

### F5. Richer process details
- **Where:** `Sources/Windows/ProcessDetails.cs` (new), Processes details pane.
- **Approach:** on selection only (not every tick), read the command line (`NtQueryInformationProcess` with
  `ProcessCommandLineInformation`), the user (`OpenProcessToken` + `LookupAccountSid`), the handle count
  (`GetProcessHandleCount`) and the signature state (`WinVerifyTrust`). Cache by `ProcessKey`.
- **Done when:** the details pane shows these fields or "Not available" without stalling the UI thread (load on a background task).

### F6. Process actions: priority, affinity, suspend/resume
- **Where:** `IProcessController` (new methods), `WindowsSource`, a details pane menu.
- **Approach:** `SetPriorityClass`, `SetProcessAffinityMask`, and `NtSuspendProcess`/`NtResumeProcess` with the same
  start-time and protected-process checks as `Terminate`. Ask before suspending anything with a window.
- **Done when:** each action reports an outcome toast, and the protected-process and PID-reuse guards are unit tested through the demo source.

### F7. Better startup coverage
- **Where:** `Sources/Windows/WindowsStartupSource.cs`, `StartupItem` (new kinds).
- **Approach:** resolve `.lnk` targets (`IShellLinkW` via COM interop with source-generated `ComWrappers`); add
  scheduled tasks with logon triggers (`schtasks /query /xml` parsed safely, or the Task Scheduler COM API) and
  auto-start services (read-only). Estimate startup impact from the Diagnostics-Performance event log (events 100 and 101).
- **Done when:** the startup list shows resolved targets and new item kinds, and items that can't be toggled say why.

### F8. Per-core CPU heat map
- **Where:** `RawSystem` (per-core busy/total ticks), `LinuxProcSource` (`cpuN` lines are already read), Windows via
  `NtQuerySystemInformation(SystemProcessorPerformanceInformation)`, a `HeatMap` control in `Kit/Charts.cs`.
- **Done when:** the Overview has an optional card that shows one row per logical processor over time and uses the theme's sequential colours.

### F9. Physical disk I/O per process
- **Why:** `GetProcessIoCounters` counts all I/O (including network and device I/O), not just disk.
- **Approach:** when elevated, extend the ETW session with `KernelTraceEventParser.Keywords.DiskIO` and attribute
  `DiskIORead`/`DiskIOWrite` bytes by process ID, as `EtwNetworkMonitor` does for network.
- **Done when:** the Disk column says "physical" when ETW is active and falls back otherwise; there's a note in the README.

### F10. Settings export and import
- **Where:** Settings page (Manage section), `SettingsStore` (`Export`, `Import` with validation).
- **Done when:** a JSON export round-trips; import rejects files over 64 KB or with an unknown version and shows why.

## P3

### F11. Compare two time ranges
Pick two windows on the timeline chart and see which processes changed most (CPU, memory, disk). This depends on F3.

### F12. Signed auto-update
Check GitHub releases on start (opt-in), download over HTTPS, verify an Authenticode signature or a minisign
signature before replacing the binary. Network access must stay off unless the user turns this on.

### F13. Localisation
Move UI strings to `.resx` resources, add a language picker, and make sure 150% text plus longer languages
(German) don't clip. Use `CultureInfo.CurrentCulture` for number formatting (today the app uses the invariant culture).

### F14. Local automation API
An opt-in named pipe (`\\.\pipe\tracepad`) that answers `snapshot` and `events` requests with JSON, for scripts and
dashboards. Only the current user can connect (pipe ACL), and there is no write access.

### F15. Accessibility audit
Run Accessibility Insights for Windows on every page, then fix the findings. Add screen-reader announcements for new
slowdowns (live region), and check keyboard-only end-to-end flows (end task, toggling startup apps, every settings control).

---

## Done
- v0.1.0: overview, processes (tree/list), startup apps, slowdown timeline, Material You theme engine, accessibility
  settings, CLI, CSV export, demo mode, headless UI tests, CI on Windows and Linux.
