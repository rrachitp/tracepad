# tracepad

[![CI](https://github.com/rrachitp/tracepad/actions/workflows/ci.yml/badge.svg)](https://github.com/rrachitp/tracepad/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Avalonia 12](https://img.shields.io/badge/UI-Avalonia%2012-8B44AC)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

A Windows system monitor that explains slowdowns. tracepad shows CPU, memory, disk and network use per process,
draws the process tree, manages startup apps, and keeps a **slowdown timeline**: when the PC is under sustained
pressure, it records what happened and which processes were busiest at the time.

| | Light | Dark |
|---|---|---|
| Overview | ![Overview, light](docs/screenshots/overview-light.png) | ![Overview, dark](docs/screenshots/overview-dark.png) |
| Processes | ![Processes, light](docs/screenshots/processes-light.png) | ![Processes, dark](docs/screenshots/processes-dark.png) |
| Timeline | ![Timeline, light](docs/screenshots/timeline-light.png) | ![Timeline, dark](docs/screenshots/timeline-dark.png) |
| Settings | ![Settings, light](docs/screenshots/settings-light.png) | ![Settings, dark](docs/screenshots/settings-dark.png) |

Screenshots are rendered from the app itself with the built-in demo data (`tools/Tracepad.Screenshots`).

## Features

| Area | What you get |
|---|---|
| Overview | Live CPU, memory, disk and network tiles with sparklines; 10-minute history charts with hover read-outs; top processes; recent slowdowns |
| Processes | Tree or flat list, search by name/PID/path, sort by any column, CPU heat shading, grouped totals for collapsed parents, details pane with a per-process CPU history, end task, open file location, CSV export |
| Slowdown timeline | Detects sustained high CPU, memory pressure and disk saturation (with hysteresis so short spikes are ignored), single processes hogging the CPU, steady memory growth, and process starts/exits; each event names the busiest processes |
| Startup apps | Registry Run keys (user, machine, 32-bit) and both Startup folders, with publisher, missing-file warnings and on/off toggles that work the same way as Task Manager |
| Windows data | Toolhelp snapshots, process times, memory and I/O counters, PDH disk counters (throughput and active time), and ETW per-process network tracing when run as administrator |
| Appearance | Material You dynamic colour: light, dark or system; 12 accents, a custom colour or your Windows accent; six palette styles; optional Mica background on Windows 11 |
| Accessibility | Contrast levels (follows Windows high contrast), reduced or no motion, reduce transparency, bold focus rings, text size 87.5–150%, density, colour-vision-safe status and chart colours, statuses always paired with an icon and a word, full keyboard use |
| CLI | `tracepad-cli` for snapshots, slowdown watching, startup listing and CSV export |
| Privacy | Everything stays local. tracepad never opens a network connection |

## Quick start (Windows)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`).

```bat
setup.bat        :: restore and build once
run.bat          :: start tracepad
run_demo.bat     :: start with simulated data (changes nothing on this PC)
build_exe.bat    :: optional: self-contained dist\tracepad\tracepad.exe
```

Per-process network use needs administrator rights (Windows only exposes it through kernel ETW tracing). Click
**Restart as administrator** on the Overview page when you want it; everything else works as a normal user.

Shortcuts: `Ctrl+1`–`Ctrl+5` switch pages, `Ctrl+T` toggles light/dark, `Ctrl+F` searches processes, `Delete` ends the
selected process, `F5` refreshes startup apps.

## CLI

```bat
tracepad-cli snapshot --top 10 --sort memory
tracepad-cli watch --seconds 120
tracepad-cli export history --out history.csv --seconds 60
tracepad-cli startup
tracepad-cli snapshot --demo
```

## Architecture

```mermaid
flowchart LR
    subgraph Sources
        W[WindowsSource<br/>Toolhelp, process APIs,<br/>PDH, ETW, registry]
        L[LinuxProcSource<br/>/proc for development]
        D[DemoSource<br/>deterministic simulation]
    end
    Sources -->|RawSnapshot| R[RateCalculator<br/>PID-reuse-safe keys]
    R -->|Snapshot| M[SystemMonitor<br/>background sampler, history]
    M --> T[ProcessTree]
    M --> S[SlowdownDetector]
    M --> X[CsvExport]
    M --> UI[Avalonia UI<br/>pages, charts]
    M --> CLI[tracepad-cli]
    P[AppearancePrefs + OS signals] --> TR[ThemeResolver] --> TK[ThemeTokens<br/>MCU dynamic colour] --> UI
```

## Project structure

```
tracepad/
├── src/
│   ├── Tracepad.Theme/        # Material Color Utilities port, resolver, tokens (no UI)
│   ├── Tracepad.Core/         # sources, sampling, analysis, startup, export, settings (no UI)
│   │   └── Sources/Windows/   # P/Invoke, PDH, ETW, registry startup items
│   ├── Tracepad.App/          # Avalonia desktop app (Kit/ = shared UI kit, Pages/ = screens)
│   └── Tracepad.Cli/          # tracepad-cli
├── tests/Tracepad.Tests/      # xUnit v3: theme, core, CLI, headless UI tests
├── tools/
│   ├── Tracepad.Screenshots/  # renders docs/screenshots headlessly
│   └── mcu-golden/            # regenerates the colour reference data
├── docs/screenshots/
├── assets/icon.ico, icon.png
├── setup.bat · run.bat · run_demo.bat · build_exe.bat
└── FUTURE_ADDONS.md · SECURITY.md · THIRD_PARTY_NOTICES.md · LICENSE
```

## Design notes

- **Avalonia instead of WinUI 3.** WinUI 3 can only be compiled on Windows. Avalonia gives a native Windows app
  (Fluent controls, Mica, a themed title bar) that also renders headlessly, so the UI is tested in CI on Linux and the
  screenshots come from the real app. The trade-off is a slightly larger download than a WinUI app.
- **A real port of Material You colour, not an approximation.** `Tracepad.Theme` ports Google's Material Color
  Utilities (HCT colour space, tonal palettes, dynamic colour with contrast levels) to C#. A golden test compares
  53,280 colour values against the official TypeScript package, and they all match exactly. Another test checks
  that every text/background pair stays at or above 4.5:1 contrast for 12 seeds in every style, mode and contrast level.
- **Rates come from cumulative counters.** Sources report raw totals (CPU time, bytes); `RateCalculator` turns
  them into rates. Processes are keyed by PID *and* start time, so a reused PID never inherits another process's history.
- **Ending a process is guarded.** The process is re-opened and its start time checked before `TerminateProcess`,
  so a stale row can't kill the wrong program. Critical system processes and tracepad itself are refused.
- **Startup toggles are reversible.** tracepad writes the same `StartupApproved` flag Task Manager uses instead of
  deleting Run entries or shortcuts.
- **Slowdowns need to be sustained.** A condition must hold for 5 s to open an event and clear for 3 s to close it,
  with a lower "clear" threshold (hysteresis). Momentary spikes stay off the timeline.
- **Network per process needs elevation.** Windows only provides it through a kernel ETW session, which needs
  administrator rights. tracepad asks only when you choose to restart elevated.

## Development

```bash
dotnet restore Tracepad.slnx
dotnet format Tracepad.slnx --verify-no-changes   # lint (style, naming, analyzers)
dotnet build Tracepad.slnx -c Release             # warnings are errors
dotnet test tests/Tracepad.Tests                  # 82 tests (1 is Windows-only, 1 is Linux-only)
dotnet run --project tools/Tracepad.Screenshots -- docs/screenshots
```

CI runs lint, build, tests and a vulnerable-package check on Windows and Linux. Pushing a `v*` tag builds a
self-contained Windows zip into a draft GitHub release. On Linux the app reads `/proc`, which is handy for working
on the UI; Windows is the target platform.

Ideas for what to build next are in [FUTURE_ADDONS.md](FUTURE_ADDONS.md).

## Licence

MIT © rrachitp. Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
