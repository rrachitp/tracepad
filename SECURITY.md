# Security

tracepad reads process and system information locally and never opens a network connection.

Design choices that matter for security:

- Runs as a normal user (`asInvoker`). Administrator rights are only requested when you click
  **Restart as administrator**, and only add per-process network tracing and all-users startup toggles.
- **End task** re-opens the process and checks its start time before terminating, so a reused PID is never
  killed by mistake. Critical Windows processes and tracepad itself are refused.
- Startup toggles write only the `StartupApproved` value that Task Manager uses; the original Run entry or
  shortcut is never deleted. Item IDs are validated against the current list before any write.
- CSV exports neutralise cell values that start with `=`, `+`, `-`, `@`, tab or carriage return.
- Settings are size-limited, validated and written atomically.

Please report vulnerabilities privately through GitHub's "Report a vulnerability" on this repository.
