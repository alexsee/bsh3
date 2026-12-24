# Backup Service Home 3

Windows-only backup application (.NET 10). WinUI 3 (`src/BSH.MainApp`) and legacy WinForms
(`src/BSH.Main`) share one engine (`src/BSH.Engine`). Before changing backup, restore,
deletion, retention, or the backup target, read
[docs/design-docs/job-system.md](docs/design-docs/job-system.md).

## What the product must preserve

- **Existing backups stay usable.** When changing timestamps, schema, paths, or version
  lookup, verify that users can still browse and restore data written by older releases.
- **Backup files and metadata agree** after success, failure, and cancellation. A failed
  restore must preserve existing destination content.
- **Both desktop shells share backup semantics.** Put rules for backup, restore, deletion,
  and storage in `BSH.Engine`. Keep orchestration and presentation in the owning shell.

## Check every affected surface

- Trace manual, scheduled, and device-triggered flows through both shells, including
  progress, cancellation, and the return to idle.
- Check filesystem and FTP/FTPS.
- Text in WinForms designer files (`frm*.resx`, `uc*.resx`) has no parity test. Check
  German and English by hand.
- For a visible change, exercise the flow in the affected Windows shell when available.

## Verification

Run from `src/`, where `global.json` pins the SDK. The tests need the Windows App Runtime
([setup](README.md#run-the-smoke-tests)):

```powershell
dotnet build "Backup Service Home 3.sln" -p:Platform=x64
dotnet test BSH.Test/BSH.Test.csproj -p:Platform=x64 --filter "TestCategory=Smoke"
dotnet test -p:Platform=x64
```

- Run the smoke suite for changes to backup, restore, deletion, or job status. Run a
  regression test against the old behavior when practical and check that it fails for the
  intended reason.
- On Linux and macOS, build projects one by one. `BSH.MainApp` and `BSH.Test` need Windows.
- Report the build, the tests that ran, and the UI walkthrough separately. Report tests that
  could not run as blocked.
- Use temporary sources and destinations and fresh copies of legacy backup fixtures. Keep
  tests away from live backup data and configuration.
- Suppress a `BSH` diagnostic only locally, with the reason next to it. For a discarded
  task, name who observes its completion and failure.

## Pull requests

- Use a topic branch. Never commit or push to `main`. Open or merge a PR only when the
  maintainer asks.
- Keep the PR title and description aligned with the final diff.
- Keep investigation notes and temporary artifacts out of the committed tree.
