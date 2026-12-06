# Future add-ons

A backlog of improvements, written so a contributor (human or AI) can pick one up without extra context.
Each item lists why it matters, where the code goes, a suggested approach and how to know it's done.

## How to work on this repo

1. Read `README.md` (architecture and design notes) and skim `src/Tracepad.Core/Sampling/ISystemSource.cs`.
2. Keep the layering: `Tracepad.Theme` and `Tracepad.Core` must not reference Avalonia. Windows-only code lives in
   `src/Tracepad.Core/Sources/Windows/`, is marked `[SupportedOSPlatform("windows")]` and degrades gracefully
   (feature flag off plus a note in `ISystemSource.Notes`) when an API fails or needs elevation.
3. Every new data point needs a `DemoSource` equivalent so the UI, screenshots and tests work everywhere. Saved
   history has `DemoHistory` (seeded into a temp folder in demo mode); the Windows tray has `FakeTray` in tests and
   `PreviewTray` in the screenshot tool.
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

### F16. "Start with Windows" switch
- **Why:** background mode and saved history are most useful when tracepad starts at sign-in; today users must add it
  to startup themselves.
- **Where:** `Platform/AutoStart.cs` (new), Settings › Notifications and background, `StartupOptions` (`--minimized`).
- **Approach:** write or remove `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\tracepad` with the quoted path of
  `Environment.ProcessPath` plus `--minimized`; `--minimized` behaves like "Start hidden" for that launch only. Never
  touch other Run values. Show the toggle only on Windows; reflect the real registry state when Settings opens.
- **Done when:** toggling adds and removes exactly one value (unit tested against a fake registry wrapper), and the
  Startup page lists tracepad like any other app.

### F17. Notification actions and an alert log
- **Why:** a notification should lead somewhere useful, and alerts that fired while away should be reviewable.
- **Where:** `AppState.OnAlert`, Timeline page (an "Alerts" filter), `HistoryStore` (new `alert` line type).
- **Approach:** clicking a notification already opens the Timeline; select and scroll to the matching event (store
  the event ID with the last notification). Save fired alerts as history lines and show them as a filter on the
  Timeline. Optional: "Snooze rule for 1 hour" from the rule list.
- **Done when:** an alert raised while hidden is visible after reopening, and the clicked one is highlighted.

### F5. Richer process details
- **Where:** `Sources/Windows/ProcessDetails.cs` (new), Processes details pane.
- **Approach:** on selection only (not every tick), read the command line (`NtQueryInformationProcess` with
  `ProcessCommandLineInformation`), the user (`OpenProcessToken` + `LookupAccountSid`), the handle count
  (`GetProcessHandleCount`) and the signature state (`WinVerifyTrust`). Cache by `ProcessKey`.
- **Done when:** the details pane shows these fields or "Not available" without stalling the UI thread (load on a background task).

### F18. GPU details
- **Where:** `GpuUsage` (keep the per-engine-type breakdown), Processes details pane, Overview GPU card.
- **Approach:** the PDH instance names already carry the engine type (`3D`, `VideoDecode`, `Copy`, `Compute_0`…) and
  the adapter LUID. Keep a per-process breakdown by engine type and show it in the details pane; show the adapter
  name (DXGI `IDXGIFactory1::EnumAdapters1`, matched by LUID) when there's more than one GPU.
- **Done when:** a video player shows "Video decode" as its busiest engine and laptops with two GPUs show both.

## P2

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
- v0.2.0: F1 GPU usage per process (PDH GPU Engine counters, GPU tile/chart/column, "GPU is busy" event), F2 alert
  rules with cooldowns and Windows notifications through the notification-area icon, F3 saved history (JSON Lines
  day files, last 24 hours / 7 days on the Timeline), F4 background mode with Open/Pause/Quit tray menu.
- v0.1.0: overview, processes (tree/list), startup apps, slowdown timeline, Material You theme engine, accessibility
  settings, CLI, CSV export, demo mode, headless UI tests, CI on Windows and Linux.
