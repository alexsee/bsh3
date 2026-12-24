# Job System Design

## Purpose and scope
This document describes how backup jobs are orchestrated and executed across the application. It focuses on runtime flow, boundaries, data contracts, and invariants for:
- backup
- restore
- delete backup version(s)
- delete file(s) across versions
- modify/decrypt existing backups

It covers `BSH.Engine` job execution plus orchestration in both UI shells (`BSH.MainApp` and `BSH.Main`).

## Design goals
- Keep all backup semantics in one engine (`BSH.Engine`) used by both shells.
- Present a uniform job lifecycle (`JobState`, `IJobReport`) regardless of operation type.
- Support cancelable long-running jobs with user-visible progress and conflict handling.
- Support multiple storage backends via `IStorageProvider` without branching in callers.
- Keep DB metadata and storage payload updates consistent through transactional phases.

## Non-goals
- UI layout and dialog design.
- Full database schema reference beyond job-relevant tables.
- Preview subsystem details.

## High-level architecture

### 1) Orchestration layer (shell-specific)
- WinUI shell: `BSH.MainApp.Services.JobService` + `StatusService` + `ScheduledBackupService` + `OrchestrationService`.
- WinForms shell: `BSH.Main.Modules.BackupController` + `StatusController` + `BackupLogic`.

Responsibilities:
- call `JobRuntime` and `JobSessionRunner` for preflight (one active task, media available, password available)
- cancel for the user through `JobRuntime.Cancel`, stop for the system through `JobRuntime.Interrupt`; `JobRuntime.PrepareAsync` creates the `CancellationTokenSource`
- `JobSessionRunner` invokes `IBackupService`
- coordinate UI affordances (status window, overwrite prompts, exception dialogs)
- limit progress updates. Jobs report every file and can be much faster than the UI. WinUI view models keep only the latest progress and queue at most one low-priority update for each kind (`LatestValueUpdater`), so the end of a job never waits behind old progress. WinForms skips updates that follow within 100 ms

### 2) Engine service layer (shared)
- `Brightbits.BSH.Engine.Services.BackupService` is the single entrypoint for all job types.
- It constructs concrete job objects (`BackupJob`, `RestoreJob`, `DeleteJob`, `DeleteSingleJob`, `EditJob`) and attaches an `IJobReport` observer.

Responsibilities:
- run one engine task at a time (`jobActive` guard on `currentTaskSync`)
- construct jobs with storage/db/query/config dependencies
- dispatch operation intent (`ActionType`) to observers

### 3) Job execution layer (shared)
- Base class: `Brightbits.BSH.Engine.Jobs.Job`
- Concrete jobs: `BackupJob`, `RestoreJob`, `DeleteJob`, `DeleteSingleJob`, `EditJob`

Responsibilities:
- perform operation-specific workflow
- publish progress/state/events through observer callbacks
- apply common post-processing: update free space, upload database file, surface exceptions

### 4) Infrastructure boundaries
- DB boundary: `IDbClientFactory` / `DbClient` (`System.Data.SQLite`).
- Version, mutation, and schedule writes: `Repo/BackupMutationRepository` and `Repo/ScheduleRepository`. Jobs read versions through `Repo/VersionQueryRepository` and `QueryManager`. Job classes do not contain SQL. `QueryManager` still does.
- Storage boundary: `IStorageProvider` implementations (`FileSystemStorage`, `FtpStorage`) via `StorageFactory`.
- Optional VSS boundary: `VolumeShadowCopyClient` (`IVssClient`) -> named pipe RPC (`IVSSRemoteObject`) -> `BSH.Service`.

## Core contracts and state model

### Command/event contracts
- Job command surface: `IBackupService`
- Status/event surface: `IJobReport`
- UI observer surface: `IStatusReport` (shell-specific, fed by `StatusService`/`StatusController`)

### Job states
`JobState` values:
- `NOT_STARTED` (zero value; `StatusService.JobState` and `StatusController.JobState` stay here until the first `ReportState`)
- `RUNNING`
- `CANCELED` (emitted by `BackupJob`, `RestoreJob`, `DeleteJob`, `DeleteSingleJob`, `EditJob`, and `JobSessionRunner`)
- `ERROR`
- `FINISHED`

### Operation types
`ActionType` values map user/system intent to status observers:
- `Backup`, `Restore`, `Delete`, `Modify`, `Check`, `Preview`

### Overwrite negotiation (restore)
- User policy enum: `FileOverwrite` (`Ask`, `Overwrite`, `DontCopy`)
- Per-conflict response enum: `RequestOverwriteResult`
- Persistent per-run choice (`OverwriteAll` / `NoOverwriteAll`) is stored in status service/controller and reused.

## Data model used by jobs
Primary tables touched by jobs:
- `versiontable`: backup versions (`versionID`, `versionDate`, `versionStatus`, metadata). `versionValidSince` holds the first date of a refreshed backup. It is empty if the backup was never refreshed or if an older release refreshed it.
- `filetable`: logical file identity (`fileID`, path/name).
- `fileversiontable`: physical version instances (`fileversionID`, `filePackage`, `fileFolder`, size, timestamps, `fileType`, `longfilename`). `filePackage` is the backup that owns the file. `fileFolder` is the name of its folder on the medium and never changes, also if the backup gets another date or another backup takes over the file.
- `filelink`: many-to-many link from version -> fileversion.
- `foldertable` + `folderlink`: empty-folder preservation.
- `folderjunctiontable`: localized/display-name mapping for junction-style folders.
- `configuration`: runtime settings consumed by job logic.

### `fileType` encoding invariant
`BackupJob` writes file representation as:
- Local/file-system storage: `1` plain, `2` compressed, `6` encrypted
- FTP storage: `3` plain, `4` compressed, `5` encrypted

Restore/delete/edit jobs must preserve this mapping.

### Stored root invariant
Stored paths (`filetable.filePath`, `<fileFolder>\<root>\...` on the medium) begin with
only the last folder name of the source (`Path.GetFileName`). A whole-drive source such as
`B:\` is expanded into its top-level folders, and each one becomes its own root. Drive
letters and parent paths are not stored, so:
- `BackupJob` refuses to start when two expanded sources share a root
  (`SourceRoot.FindCollisions`). Otherwise their files would get the same `fileID` and
  overwrite each other on encrypted and FTP storage (#787).
- Restore to the original location maps a stored root back with
  `SourceRoot.GetOriginalFolderCandidates`. A whole-drive source keeps the top-level folder.
  When several sources match, the file is skipped and reported instead of guessed.

### Folder exclusion formats
`ExcludeFolder` holds two formats, and both shells and the engine accept both
(`ExclusionPath`):
- `\Data\Cache` starts with the stored root. This is the default format.
- `C:\Data\Cache` applies only to sources that contain the folder. Use it when several
  sources contain the folder or share its stored root, and for a top-level folder of a whole
  drive, because `\Cache` excludes every folder with that name. It never excludes a source itself.
  Importing a backup moves these rules together with their source.

Exclusions also remove top-level folders of a whole-drive source. The check for a new source
ignores these exclusions, because removing one later would create a shared root.

## End-to-end flows

### A) Manual backup flow
1. `JobService` or `BackupController` calls `JobSessionRunner.RunSingleBackupAsync`.
2. `JobRuntime.PrepareAsync` refuses a second active task (`StatusService.IsTaskRunning` / `StatusController.IsTaskRunning`), checks media (`CheckMediaAsync`, optionally a wait dialog), and creates the `CancellationTokenSource`. `JobSessionRunner` resolves the password when encryption is enabled.
3. `JobSessionRunner` invokes `IBackupService.StartBackup(...)` with `IJobReport`.
4. `BackupService` creates `BackupJob` and starts it with `Task.Run`. The job reads the target, password, encryption, compression, and exclusions together when it is created. Later changes apply to the next backup. If encryption and compression are both set, files are only encrypted.
5. `BackupJob` executes phases:
- check medium, validate source folder
- enumerate files with exclusion handlers (`FileCollectorService`)
- estimate the needed space. If it is clearly missing, remove unfinished backups and check again
- save the new version row with `versionStatus = 2` (unfinished, hidden in both shells) and the empty folders
- process each file:
  - detect unchanged files for incremental linking
  - copy to storage (plain/compress/encrypt)
  - fallback path: retry with VSS for difficult I/O cases
  - queue the entries of copied files (`fileStatus = 2`) for the next save. Links to files that are already stored are saved only when the backup finishes, so a hidden backup never keeps files alive that the user deletes. `BackupProgress` saves in short transactions and only entries older than 30 seconds, because Windows can report a file as copied before it is on the disk. No transaction is open while files are copied
- after the last file, flush the files that are not older than 30 seconds to the disk (`IStorageProvider.FlushToDisk`), so a power loss cannot damage a finished backup. A file that cannot be written is reported and not saved. FTP cannot do this
- cancellation/error handling:
  - a source folder or subfolder that cannot be read is reported as a file error
  - if a source folder itself cannot be read and there are no new files: remove the new version, mark error, and leave the last backup and its date unchanged
  - on cancel by the user, or if the medium is full: remove the files and entries of all unfinished backups (`UnfinishedBackups`)
  - on `JobRuntime.Interrupt` (application exit, shutdown, battery pause, backup system stopped): save the entries that waited long enough and keep the version unfinished
  - if a local medium becomes unwritable: stop, save nothing more, keep the version unfinished, and mark error
- commit behavior:
  - if files were copied, or the stored files or empty folders differ from the last backup (for example after deletions), or it contains a file that the last backup does not: in one transaction, add the links, set `fileStatus = 1` and `versionStatus = 0`
  - else: remove the new version and give the last backup the new date in one transaction (“refresh”). Its files stay in their folder (`fileFolder`), so nothing on the medium has to change together with the database, and a stop at any point leaves the backup usable. The first refresh saves the old date in `versionValidSince`, and later ones keep it
  - after file errors, or when the sources contain no files at all, missing files do not count as a difference. They may only be unreadable
  - the same applies to a single configured source that has no files now but had some in the last backup, for example an unmounted container. Its missing files and changed empty folders are ignored, and changes in other sources still create a backup, which then lacks the files of the empty source. A source that was removed from the configuration counts as a difference. A whole-drive source is one source: it is empty only if none of its top-level folders contains files
  - then remove older unfinished backups. Files that the new backup reuses stay in their directory. If a source folder could not be read, unfinished backups are kept
  - reused files of an unfinished backup stay in its folder but move to the new backup: only `filePackage` changes. While that folder contains such files, the unfinished backup stays as a deleted one (`versionStatus = 1`), so a later deletion can still remove the whole folder
  - a folder is never deleted while other stored files name it in `fileFolder`, and a new version never takes a date that another version or a stored file already uses. Files without a known folder (damaged database) are never restored, reused, or deleted, and storage refuses to delete a folder with an empty name
- after an interruption or crash, the next backup does not copy files of the unfinished version again if they are on the medium with the expected size and match the current encryption setting and password. `fileHash` holds the password hash until the backup finishes. A full backup reuses only those files. Older releases ignore them because of `fileStatus = 2`
- update configuration counters and free-space info
- close DB pools and upload DB file to storage (`UpdateDatabaseOnStorage`)
6. Observer receives final `JobState` and exception list.

### B) Restore flow
1. `JobSessionRunner.RunSingleRestoreAsync` / `RunBatchRestoreAsync` runs `JobRuntime` preflight, then calls `StartRestore`.
2. `RestoreJob` resolves target set:
- single file restore (name/path filter)
- folder restore (`filePath LIKE ...`)
3. Destination resolution:
- if destination omitted, derives from stored backup source roots
- otherwise uses explicit destination
4. Per file:
- optional overwrite negotiation via `RequestOverwrite`
- copy from storage based on `fileType`
- restore timestamps
- continue on per-file failures; collect `FileExceptionEntry`
5. Restore empty folders from `foldertable` / `folderlink`.
6. Emit final state (`ERROR` if any file failures else `FINISHED`).

### C) Delete version flow
1. `JobSessionRunner.RunSingleDeleteAsync` / `RunBatchDeleteAsync` calls `StartDelete` after `JobRuntime` preflight.
2. `DeleteJob`:
- medium check, open storage
- query file versions unique to the target version
- mark them as not usable (`fileStatus = 0`) and commit, so a new backup does not reuse a deleted file after a crash
- delete physical files from storage
- begin DB transaction
- delete metadata rows (`fileversiontable`, `filelink`, orphan cleanup in `filetable`/folders)
- mark `versionStatus = 1`, but only if every file was deleted
- a file that could not be deleted keeps its entry, its link, and `fileStatus = 0`, because it can be damaged. The backup stays in the list with only these files until a later deletion removes them
- after cancellation, keep the version. If nothing was deleted yet, its files are usable again. Otherwise the remaining files keep `fileStatus = 0`, as after a crash. They can still be restored, but the backup counts as partly deleted, and new backups copy these files again. If all files of the backup were already attempted and at least one was deleted, the cancellation comes too late and the deletion is finished
- commit
- a file that is already missing counts as deleted only if the backup folder is reachable (`IStorageProvider.FileExists`)
- if no finished backup is left, remove unfinished backups too
- attempt cleanup of unreferenced version directories. On FTP only the directories affected by this deletion are checked, because each check needs several requests
- bump storage-generation marker (`OldBackupPrevent`)
- upload updated database to storage
3. Emit exceptions and terminal state.

### D) Delete single file(s) across versions
1. `JobSessionRunner.RunSingleDeleteSingleAsync` calls `StartDeleteSingle` after `JobRuntime` preflight.
2. `DeleteSingleJob`:
- resolves `fileID` set by exact file or path filter
- marks the corresponding physical versions as not usable, as in the delete version flow
- deletes them from storage
- removes linked DB metadata, except for files that could not be deleted. They follow the same rules as in the delete version flow
- after cancellation, files that were not attempted are usable again
- commits and uploads DB file
- emits aggregated errors

### E) Modify/decrypt flow
1. `JobService.ModifyBackupAsync` and `BackupController.ModifyBackupAsync` call `JobSessionRunner.RunSingleModifyAsync`, which resolves the password during preflight and then calls `StartEdit`.
2. `EditJob` iterates all backup files and decrypts encrypted payloads next to the encrypted file (`storage.DecryptOnStorage`).
3. For each file it commits the plain `fileType` first and deletes the encrypted file afterwards, so the metadata always points to a complete file.
   - Before the commit it checks the size. The recorded size can be wrong, because a source file can change between the listing and the copy. The job therefore also accepts a file whose padding proves the password (at least 4 bytes), or if another file of the same backup proved it. Without any proof it uses the decrypted file and keeps the encrypted one. If another file of that backup could not be decrypted, the file stays encrypted and is reported.
   - A file that is marked as not usable is skipped with a warning if neither the encrypted nor the decrypted file exists on a reachable medium. An interrupted deletion can leave such entries. Every other missing file is an error.
   - `x` is stored as `x.enc`, which is also the target of the decrypted `x.enc`. The job decrypts `x` first and never overwrites a stored file that another file version still needs.
4. If every file succeeded, it disables the configuration encryption flags. After cancellation or file errors the flags stay set, and the backup holds plain and encrypted files that both restore. Running the job again continues with the remaining files.
5. Uploads the DB update, also after cancellation.

## Scheduling and automatic triggers

### Scheduler implementation
- Shared scheduler engine: `SchedulerService` (Quartz).
- Supports once/hourly/daily/weekly/monthly scheduling through wrapper methods.
- Scheduled entries come from `schedule` table (`timType`, `timDate`).

### WinUI (`BSH.MainApp`) scheduled flow
- `ScheduledBackupService.StartAsync` selects mode based on `TaskType`.
- `Auto` mode schedules hourly backup (`ScheduleAutoBackup`) and runs cleanup policy.
- `Schedule` mode loads DB schedule entries and registers Quartz triggers.
- On trigger, service runs silent backup via `IJobService`. Both shells use `ScheduledBackupRunner` for the retention rules below.

### Retention after scheduled and automatic backups
- Old backups are removed after a backup that succeeded without errors. Interval retention always keeps the newest backup.
- Automatic retention keeps the newest backup of each day, and of each week once a backup is older than about a month. A refreshed backup covers the time from `versionValidSince` to its date. It is also kept if it was the newest backup at the end of any day or week in that time, so at most one more backup per period stays. Days use the daily or weekly rule by their own age.
- Automatic retention also runs when a new version was saved with file errors (`JobSessionResult.SavedWithFileErrors`). `BackupJob` reports this only after the database upload, and not when a whole source folder could not be read. Interval retention does not run in this case.
- If the backup medium is too full (`JobSessionResult.InsufficientDiskSpace`), backups that are already expired are deleted, oldest first, and the backup is retried once. Interval retention stops deleting once the estimated space is available. A backup that cannot be deleted completely does not keep the others from being deleted. There is no retry when no backup was deleted completely, or when a deletion did not start or was canceled.
- A partly deleted backup (`VersionDetails.HasUnusableFiles`, also after a canceled deletion) never replaces an older, complete one. Its deletion is tried again whenever retention would remove it.
- The first attempt defers the insufficient-space error. It is shown once, and only if the run finally fails for that reason.
- Any other failure or cancellation deletes nothing.
- Manual, tray, command-line, and first backups never run retention.

### WinForms (`BSH.Main`) additional trigger path
- In addition to scheduler triggers, legacy shell can start backup when backup drive appears (`UsbWatchService`, `DoBackupWhenDriveIsAvailable`).

## Concurrency and cancellation model
- One active engine task is enforced in `BackupService` via the `jobActive` flag (`currentTaskSync`). Jobs are created inside this lock. A job created earlier could still use a target that is changed before the job starts.
- `JobRuntime.PrepareAsync` also refuses a start when `StatusService.IsTaskRunning` / `StatusController.IsTaskRunning` is true, or when a session is already active.
- `JobRuntime` creates a `CancellationTokenSource` for each prepared session. Shells cancel through `JobRuntime.Cancel` or `JobRuntime.Interrupt`. Only `Cancel` removes the files that an unfinished backup has copied.
- `BackupJob`, `RestoreJob`, `DeleteJob`, `DeleteSingleJob`, and `EditJob` poll for cancellation during per-file loops.
- Multi-item loops in `JobSessionRunner` (batch restore, batch delete) break when cancellation is signaled.

## Error handling and recovery behavior

### Failure granularity
- Per-file failures are collected in `FileErrorList` and reported after operation.
- Operation-level fatal failures (medium unavailable, DB update failure) abort job.

### Recovery semantics
- Backup path prioritizes consistency:
- a new version stays hidden (`versionStatus = 2`) until all its files and entries are saved. Setting `versionStatus = 0` is the last step
- after a crash or power loss, the next backup reuses the saved files and removes the ones it does not need. Up to about a minute of copied files is copied again
- a cancel by the user removes everything that unfinished backups copied
- upload DB to storage only after local DB writes are finalized

### Media availability gating
- `CheckMedia` performs backend-specific checks and includes short caching for non-FTP checks. A successful result is reused for 30 seconds after the real check. A failed or aborted check discards it. The WinUI overview passes `useRecentResult: false`, because the medium can be removed during a job.
- `BackupService` never runs `CheckMedia` and a job at the same time, because a check writes a test file and closes the network connection. Each waits for the other. A job must therefore never call `CheckMedia`. It checks its own storage provider instead.
- Write access is checked only for actions that change the medium (`ActionType.RequiresWriteAccess`). Restore and preview accept a write-protected medium. A cached result of a read-only check is never used for a writing action.
- Optional wait-for-media loops exist in both shells (`WaitForMediaService`).

### Updating the database on the medium
- `Job.UpdateDatabaseOnStorage` uploads a `DatabaseSnapshot`, because recent changes can still be in the local write-ahead log. Storage providers write the new file next to the old one and swap it in when it is complete.
- The order is database, version marker (`backup.bshv`), then `StorageVersionOnMedium` in the local settings. `OldBackupPrevent` is raised before that.
- The medium check accepts the current version and the last version that was written to the medium. A job that stops between these steps therefore does not lock the medium, while a marker written by another computer is still rejected.
- `StorageVersionOnMedium` can be older than the marker, for example after an import (the uploaded snapshot is older than the marker) or when a job stops before recording it. Before a job raises `OldBackupPrevent`, it therefore records the marker that its own medium check accepted (`IStorageProvider.AcceptedVersion`). Checks alone never record it: a background check can be outdated by a running job.
- On a file system, the rename that swaps in the database or the marker is written through to the disk (`Win32Stuff.MoveFileWriteThrough`). Otherwise a power loss could bring back an older marker after the new version was recorded. Accepting older markers instead would also accept a medium restored from an old copy. A network server or a disk that ignores write-through can still lose the rename.
- An FTP server that does not replace files on rename has no `backup.bshdb` for a moment. If the update stops there, `backup.bshdb.old` is the last complete database. `BackupDatabaseFile` holds the rule for imports, checks for an empty target, and the next update, which restores it first. `.old` is only deleted while `backup.bshdb` exists, and `.tmp` is never used as a database.

### Switching to a new medium
- `BackupService.SwitchMediumAsync` prepares the new target and the empty history in a snapshot and uploads it to the new medium. The local target and history change only after that, in one transaction. A failed switch therefore never leaves the old medium with an empty history.
- No job can start during the switch, and a switch cannot start during a job.
- The latest database is first saved on the old medium. If that fails, `OldMediumNotUpdatedException` stops the switch before anything changes. The shell asks the user and can call again with `updateOldMedium: false`. A medium with other backups is never written to, and an empty history is not saved, because it could replace a better database.
- The new medium must not contain backups (`IStorageProvider.ContainsBackups`): neither a database, nor a `backup.bshv` marker together with version folders. A marker alone is a leftover and is replaced.
- If the switch fails after the upload started, the new database and marker are deleted again. If the process ends between the upload and the local commit, they stay on the new medium and a retry reports that it already contains backups. The local target and history are still unchanged.

### Changing the media type (local or FTP)
- The shells first delete all backups. The target changes only if that succeeded completely (`JobSessionResult.Succeeded`). Otherwise, the old type, target, and remaining history stay, and the user is pointed to switching the medium.
- `BackupService.TryChangeTargetWithoutBackupsAsync` checks again that no finished backup exists and changes the target while no job can start. Unfinished backups are hidden, so their files are removed if the old medium is available, but they do not prevent the change. Their entries are always cleared, because their files exist only on the old medium.

### Moving the backups or changing the folder or connection
- The target must never change while a job runs, because the backup would be split across two places. Both shells therefore change the folder, network credentials, and FTP fields only through `BackupService.ChangeTargetAsync` or `MoveBackupFolderAsync`. During a job, these throw `TaskRunningException` and change nothing. When the WinForms settings close, they wait for the job instead.
- `MoveBackupFolderAsync` moves the folder and changes the target while no job can start. The new folder must be empty or missing, and not the top level of a drive.
- On the same drive, the folder is renamed. Otherwise, it is copied, and the old folder is deleted only after the new target is saved. Before that, every copy is compared by size and flushed to the disk. If a step before that fails, the old target stays in use with all its files. If the old folder cannot be deleted completely, a leftover copy stays there.

## Architectural invariants
- Concrete jobs never directly call UI frameworks; all UI interaction is through `IJobReport` callbacks.
- Storage-specific behavior is isolated to `IStorageProvider` implementations; job code selects by capability/type mapping, not by ad-hoc shell logic.
- Job metadata is persisted in SQLite before becoming visible to user queries.
- Backup source selection and exclusion policies are evaluated before copy, not during restore.
- Database upload to backup medium is part of job completion for mutating operations.

## Extension points
- Add new storage backends by implementing `IStorageProvider` and extending `StorageFactory`.
- Add/adjust file/folder exclusion behavior via `IFileExclusion` / `IFolderExclusion` in file collector setup.
- Add new job types by extending `Job` and wiring through `IBackupService` + shell orchestration.
- Add new observer consumers by implementing shell `IStatusReport` and registering with status service/controller.

## Known design debt and risks
- `JobService` and `BackupController` still mirror each other's session-wrapper methods. Media checks, password resolution, cancellation tokens, and batch loops are in `JobRuntime` and `JobSessionRunner`.

Already in the tree: `BackupService` starts jobs with `Task.Run`; `JobRuntime` and `JobSessionRunner` are the shared preflight path; `BackupJob`, `RestoreJob`, and `JobSessionRunner` emit `JobState.CANCELED`; retention decisions are in `SchedulePolicy`; the `_LONGFILES_` path convention is centralized in `StoragePath` and enforced by `BSH0006`.
