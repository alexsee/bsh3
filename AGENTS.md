# Backup Service Home 3

Backup Service Home 3 is an open-source, Windows-only backup application written
in C# on .NET 10. WinUI 3 and legacy WinForms share a backup engine. SQLite stores
configuration and backup history, storage adapters handle backup files, and a
Windows service handles Volume Shadow Copy (VSS).

## What the product must preserve

- **Existing backups stay usable.** Verify upgrade and import behavior against data
  written by older releases when changing timestamps, schema, paths, or version
  lookup. Test that users can still browse and restore the affected files.
- **Backup files and metadata agree.** Follow the job through success, failure,
  and cancellation. After a canceled delete, record completed deletions and keep
  restore links for files that remain. After a delete with file errors, remove the
  backup from the history and record the remaining files as leftovers, so a later
  job deletes them. Leftovers are never shown, restored, or reused. A failed restore
  must preserve existing destination content.
- **Both desktop shells share backup semantics.** Put rules for backup, restore,
  deletion, and storage in `BSH.Engine`. Keep orchestration and presentation in the
  owning shell.

## Where code lives

| Area | Start here |
| --- | --- |
| Solution and SDK | [src/](src/) and [global.json](src/global.json) |
| Shared jobs, SQLite, and storage | [BSH.Engine](src/BSH.Engine/), [architecture](src/ARCHITECTURE.md), and [job system design](docs/design-docs/job-system.md) |
| Desktop UI | [BSH.MainApp](src/BSH.MainApp/) (WinUI 3) and [BSH.Main](src/BSH.Main/) (WinForms) |
| VSS service and pipe contract | [BSH.Service](src/BSH.Service/) and [BSH.Service.Shared](src/BSH.Service.Shared/) |
| Controls and file previews | [BSH.Controls](src/BSH.Controls/), [SmartPreview](src/SmartPreview/), [PreviewHandlerFramework](src/PreviewHandlerFramework/), and [PreviewHandlerHost](src/PreviewHandlerHost/) |
| Tests and compiler checks | [BSH.Test](src/BSH.Test/) and [BSH.Analyzers](src/BSH.Analyzers/) |
| CI, runtime setup, and installers | [build](.github/workflows/dotnet-desktop-build.yml), [release](.github/workflows/dotnet-desktop-release.yml), [Windows App Runtime setup](tools/Install-WindowsAppRuntime.ps1), and [installer scripts](tools/setup/) |

## Check every affected surface

- **Entry points and lifecycle.** Trace affected manual, scheduled, and device-triggered
  flows through the relevant shells. Check progress, cancellation, completion, and the
  return to idle when job behavior changes.
- **Storage and service boundaries.** Check filesystem and FTP/FTPS where applicable.
  Keep storage differences behind `IStorageProvider` and `StorageFactory`. Keep VSS
  contract changes aligned across the engine client and service. File access during
  a VSS copy must retain the pipe caller's Windows permissions.
- **UI and languages.** Follow the actual view and resource bindings. Check matching
  English and German strings in WinUI `.resw` or WinForms `.resx` resources. For a
  visible change, exercise the flow in the affected Windows shell when available.
  For WinUI localization, choose `GetLocalizedOrKey()` for display strings and
  `GetLocalizedOr(...)` with an English fallback for values that are stored (such as
  backup titles).

## Regression traps

- **Backup size on the overview.** Estimate it from SQLite file-version metadata
  even when backup media are offline. Count each stored file version once across
  references. Removing one reference leaves the estimate unchanged while another
  backup still references the version. The estimate drops when deletion removes
  the file-version record and reaches zero when no versions remain. Leftovers of
  failed deletions count until a later job removes them. Use the
  original sizes recorded before compression or encryption.
- **Incremental backups.** Preserve whole-second matching for old modification
  timestamps. A fresh timestamp can have the same stored representation as a legacy
  one. If changing this comparison, use representative persisted rows and verify
  actual copy behavior for an unchanged legacy file and a same-size edit in a later
  second. Whole-second matching can reuse a same-size edit within the same second.
- **Backup location status.** In WinUI, use the running job's successful media check
  and ignore stale background probes. Refresh after success, error, or cancellation.
  Exercise the transition with local and FTP media.
- **Version navigation.** A history with at least two later matches distinguishes the
  next version from the newest. Include gaps and the end of the history when changing
  the shared lookup.

## Development and test data

- Run all `dotnet` commands from `src/` with the SDK pinned in
  [global.json](src/global.json). Use `-p:Platform=x64` for solution builds and tests.
  CI builds, tests, and releases on `windows-latest` and restores with
  `--locked-mode -a x64`. Passing `-a x64` to a solution **build** sets a RID and
  can fail with `NETSDK1134`.
- For dependency changes, check `packages.lock.json` in consuming projects as well
  as the project that declares the dependency. Verify the full Windows locked
  restore. [Directory.Build.props](src/Directory.Build.props) keeps `win-x64` in
  the restore graph for Visual Studio and CI.
- Use temporary sources and destinations and fresh copies of legacy backup fixtures.
  Keep job, restore, delete, and migration tests away from live backup data and
  configuration.

### Cursor Cloud and other Linux environments

Cursor Cloud installs the SDK in `~/.dotnet` and restores packages at startup.
Pass `-p:EnableWindowsTargeting=true` when restoring or building Windows-targeted
projects on Linux. The engine, service, WinForms, controls, and preview projects can
compile there. Linux builds can add local RID entries to lock files. Review the diff
and remove only unintended changes produced by your build.

SQLite migrations and queries, hashing, and AES can run in a suitable Linux harness.
Full backup jobs, VSS, DPAPI, WMI, desktop UI, and installer packaging need Windows.
The WinUI XAML compiler also needs Windows, so the WinUI app and its dependent
`BSH.Test` project cannot build on Linux. NUnit skips Windows-targeted tests on
other operating systems.

## Verification

Start with the focused NUnit fixture. For a regression test, run it against the
old behavior when practical and verify that it fails for the intended reason.
Run the Windows smoke suite for changes to backup, restore, deletion, or job status.
See the [README](README.md#run-the-smoke-tests) for Windows App Runtime setup.

```powershell
dotnet build "Backup Service Home 3.sln" -p:Platform=x64
dotnet test BSH.Test/BSH.Test.csproj -p:Platform=x64 --filter "TestCategory=Smoke"
dotnet test -p:Platform=x64
```

Report the build, tests that ran, and UI walkthrough as separate results. If
Windows App Runtime or dispatcher setup prevents tests from running, report those
cases as blocked even when the rest of the suite passes. Use the build's Roslyn
analyzers and CI's SonarCloud analysis as the lint checks.

### Compiler checks (`BSH.Analyzers`)

| Diagnostic | Required behavior | Regression |
| --- | --- | --- |
| `BSH0001` | Observe `Task` and `ValueTask` results through `await`, `return`, synchronous completion in a sync adapter, or transfer to an owner. | Discarded scheduler registration tasks (`f52d7d2`, #654). |
| `BSH0002` | Use `Task.Run(async () => await ...)` for asynchronous worker operations. | `TaskFactory.StartNew` returned nested tasks and let backup and restore finish early (`0fcab14`, #472). |
| `BSH0003` | Use task-returning asynchronous callbacks. Direct event subscriptions are exempt. | Quartz finished scheduled backups at the first `await` of an `Action` callback (`b722166`). |
| `BSH0004` | Use `GetLocalizedOrKey()` or `GetLocalizedOr(fallback)` instead of CommunityToolkit `GetLocalized()` outside `ResourceHelpers`. | Missing WinUI translations rendered blank text (`4d6e6a7`, #769). |
| `BSH0005` | Do not execute SQL directly from UI shells (`BSH.Main`, `BSH.MainApp`, `BSH.Controls`, `SmartPreview`); move queries and mutations into `BSH.Engine`. | Unparameterized SQL in WinForms import rewrote `versiontable` rows (`e55f22d`, #728/#743) and duplicated SQL across WinForms and WinUI. |
| `BSH0006` | Centralize `_LONGFILES_` path construction in `StoragePath` instead of duplicating literals. | `DeleteSingleJob` misspelled `_LONGFILES_` as `_LONG_FILES` and failed to delete long-path backups (`585c57b`, #513). |
| `BSH0007` | Use exact `=` instead of SQL `LIKE` for literal `fileName`/`filePath` lookups. | Single-file restore, preview, and version lookup matched the wrong file when names or paths contained `%` or `_` (`be3d721`, #514). |
| `BSH0008` | Open URLs and documents with `ProcessStartInfo { UseShellExecute = true }`, not `Process.Start(string)`. | Menu, About, and Filter links silently did nothing because .NET does not use the shell by default (`ab1486c`, #298; `61b55a2`, #793). |
| `BSH0009` | In `BSH.Engine`, `BSH.Main`, and `BSH.MainApp`, a `catch` that takes every exception must log it with Serilog or catch a specific type. | Empty `catch { // ignore error }` blocks hid the broken About and Filter links (`61b55a2`, #793). |

For explicit discards and stored tasks, check who observes completion and failure.
Explain the owner of a discard at the call site, or explain why the test expects
synchronous rejection. Use the existing [`.editorconfig`](src/.editorconfig) and local
diagnostic suppressions for specific exceptions, with the reason next to the exception.

## Pull requests and documentation

- Check the current branch before committing. Use a topic branch for changes headed
  to a PR and keep `main` free of direct commits and pushes. Open or merge a PR when
  the maintainer asks for that action.
- Keep the PR title and description aligned with the final diff. State the
  user-visible behavior, what was verified, and any checks that could not run.
- Put contributor setup in the README and durable architectural constraints in
  [src/ARCHITECTURE.md](src/ARCHITECTURE.md) or [docs/design-docs/](docs/design-docs/).
  Update outdated guidance where it lives. Keep investigation notes and temporary
  artifacts out of the committed tree.
