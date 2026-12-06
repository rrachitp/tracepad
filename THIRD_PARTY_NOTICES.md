# Third-party notices

tracepad is MIT-licensed. It includes or depends on the following work.

| Component | Use | Licence |
|---|---|---|
| [Material Color Utilities](https://github.com/material-foundation/material-color-utilities) (Google LLC) | Ported to C# in `src/Tracepad.Theme/Mcu/` | Apache License 2.0 |
| [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) (Microsoft) | Icon path data in `src/Tracepad.App/Kit/IconData.cs` | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | UI framework | MIT |
| [Inter](https://github.com/rsms/inter) via Avalonia.Fonts.Inter | Fallback UI font outside Windows | SIL Open Font License 1.1 |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | Observable view models | MIT |
| [Microsoft.Diagnostics.Tracing.TraceEvent](https://github.com/microsoft/perfview) | ETW network tracing | MIT |
| [xUnit.net](https://github.com/xunit/xunit) | Tests | Apache License 2.0 |

The files in `src/Tracepad.Theme/Mcu/` are a derivative of Material Color Utilities and keep the
original Apache-2.0 notice in their headers. A copy of the Apache License 2.0 is available at
https://www.apache.org/licenses/LICENSE-2.0.
