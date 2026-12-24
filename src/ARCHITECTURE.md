# Architecture

- `BSH.MainApp` (WinUI 3) and `BSH.Main` (WinForms) are shells around `BSH.Engine`, which owns
  all backup rules and stays free of UI frameworks. Jobs report to the shells only through
  `IJobReport`.
- SQLite (`backupservicehome.bshdb`) is the system of record. Schema changes belong in
  `BSH.Engine/Database`.
- VSS access is a process boundary. `VolumeShadowCopyClient` calls `BSH.Service` over a named
  pipe. The service creates the snapshot under its own account, but reads the snapshot file and
  writes the backup under the pipe caller's Windows identity. Otherwise, any local user could
  use the service to read or overwrite protected files.
- The preview projects are separate from backup execution.

[Job system design](../docs/design-docs/job-system.md) explains the backup, restore, and
deletion rules.
