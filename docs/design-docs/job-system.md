# Job System Design

Rules and decisions behind backup, restore, delete, and decrypt jobs that the code does not
explain by itself.

## Stored data

### Refreshed backups
`versionValidSince` holds the first date of a refreshed backup. It is empty if the backup was
never refreshed or if an older release refreshed it.

### Folder of a stored file
`filePackage` is the backup that owns the file. `fileFolder` is the name of its folder on the
medium and never changes, also if the backup gets another date or another backup takes over the
file.

### Stored root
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

## Backup

- the job reads the target, password, encryption, compression, and exclusions together when it is created. Later changes apply to the next backup. If encryption and compression are both set, files are only encrypted
- estimate the needed space. If it is clearly missing, remove unfinished backups and check again
- save the new version row with `versionStatus = 2` (unfinished, hidden in both shells) and the empty folders
- queue the entries of copied files (`fileStatus = 2`) for the next save. Links to files that are already stored are saved only when the backup finishes, so a hidden backup never keeps files alive that the user deletes. `BackupProgress` saves in short transactions and only entries older than 30 seconds, because Windows can report a file as copied before it is on the disk. No transaction is open while files are copied
- after the last file, flush the files that are not older than 30 seconds to the disk (`IStorageProvider.FlushToDisk`), so a power loss cannot damage a finished backup. A file that cannot be written is reported and not saved. FTP cannot do this
- cancellation and errors:
  - a source folder or subfolder that cannot be read is reported as a file error
  - if a source folder itself cannot be read and there are no new files: remove the new version, mark error, and leave the last backup and its date unchanged
  - on cancel by the user, or if the medium is full: remove the files and entries of all unfinished backups (`UnfinishedBackups`)
  - on `JobRuntime.Interrupt` (application exit, shutdown, battery pause, backup system stopped): save the entries that waited long enough and keep the version unfinished
  - if a local medium becomes unwritable: stop, save nothing more, keep the version unfinished, and mark error
- commit:
  - if files were copied, or the stored files or empty folders differ from the last backup (for example after deletions), or it contains a file that the last backup does not: in one transaction, add the links, set `fileStatus = 1` and `versionStatus = 0`
  - else: remove the new version and give the last backup the new date in one transaction (“refresh”). Its files stay in their folder (`fileFolder`), so nothing on the medium has to change together with the database, and a stop at any point leaves the backup usable. The first refresh saves the old date in `versionValidSince`, and later ones keep it
  - after file errors, or when the sources contain no files at all, missing files do not count as a difference. They may only be unreadable
  - the same applies to a single configured source that has no files now but had some in the last backup, for example an unmounted container. Its missing files and changed empty folders are ignored, and changes in other sources still create a backup, which then lacks the files of the empty source. A source that was removed from the configuration counts as a difference. A whole-drive source is one source: it is empty only if none of its top-level folders contains files
  - then remove older unfinished backups. Files that the new backup reuses stay in their directory. If a source folder could not be read, unfinished backups are kept
  - reused files of an unfinished backup stay in its folder but move to the new backup: only `filePackage` changes. While that folder contains such files, the unfinished backup stays as a deleted one (`versionStatus = 1`), so a later deletion can still remove the whole folder
  - a folder is never deleted while other stored files name it in `fileFolder`, and a new version never takes a date that another version or a stored file already uses. Files without a known folder (damaged database) are never restored, reused, or deleted, and storage refuses to delete a folder with an empty name
- after an interruption or crash, the next backup does not copy files of the unfinished version again if they are on the medium with the expected size and match the current encryption setting and password. `fileHash` holds the ID of the encryption key until the backup finishes (see [Encryption](#encryption)). A full backup reuses only those files. Older releases ignore them because of `fileStatus = 2`
- up to about a minute of copied files is copied again after a crash or power loss
- upload the database to the medium only after all local writes are complete

## Restore

A failed file does not stop the job. It is reported, and the final state is `ERROR`.

## Delete

Deleting single files follows the same rules, except where noted.

- before deleting files, mark them as not usable (`fileStatus = 0`) and commit, so a new backup does not reuse a deleted file after a crash
- mark the deleted version with `versionStatus = 1`, but only if every file was deleted
- a file that could not be deleted keeps its entry, its link, and `fileStatus = 0`, because it can be damaged. The backup stays in the list with only these files until a later deletion removes them
- after a version deletion is canceled, keep the version. If nothing was deleted yet, its files are usable again. Otherwise the remaining files keep `fileStatus = 0`, as after a crash. They can still be restored, but the backup counts as partly deleted, and new backups copy these files again. If all files of the backup were already attempted and at least one was deleted, the cancellation comes too late and the deletion is finished
- a file that is already missing counts as deleted only if the backup folder is reachable (`IStorageProvider.FileExists`)
- if no finished backup is left, remove unfinished backups too
- attempt cleanup of unreferenced version directories. On FTP only the directories affected by this deletion are checked, because each check needs several requests
- after a deletion of single files is canceled, files that were not attempted are usable again

## Encryption

### File formats
The file type names the format, and reading never tries the other one. Otherwise a changed file could bypass the tamper protection.

- Types 5 (FTP) and 6 (local) are the old format of releases before schema 13: AES-CBC with a fast key derivation and the same key and IV for every file. `LegacyEncryption` only reads it. Existing files keep it until the user removes the encryption, because encrypting them again would need every file of the medium and could lose data.
- Types 7 (FTP) and 8 (local) are the current format of `FileEncryption`: AES-256-GCM in chunks of 64 KiB. A changed, moved, missing, or added chunk is rejected. One backup can hold both formats. Files that are empty when they are listed are encrypted too, because they can have content when they are copied.
- The password key comes from PBKDF2 with HMAC-SHA-256 and 600,000 rounds, the value that OWASP recommends. A job derives it once. HKDF then derives a key for each file from it and a random salt, which costs almost nothing. Every file names its salts and rounds, so it can be decrypted without the database.
- Decrypted data goes to a temporary file first. It reaches the destination only after the last chunk was checked.

### What the protection does not cover
- Someone who can write to the medium can replace a file by another complete file with the same password, for example an older version. The path is not part of the protection, because a path that changes for any reason would make a good file unreadable.
- The database on the medium is not protected. After an import, a changed one could name other files, name the old format, or turn the encryption off.
- Files of older releases, including plain copies of empty files, stay as they are. Files that were stored before the encryption was turned on also stay readable, and later backups reuse them.
- Whoever finds the password through a file in the old format can also read the new files. Only a new password prevents this.

### Password check
- `EncryptPassVerifier` replaces the MD5 value `EncryptPassMD5`. It is made from the same slow key as the files, so guessing with it costs as much as guessing with a file. A verifier with fewer rounds is rejected, because the configuration can come from a medium.
- The MD5 value of an older release stays until the first correct password, because nothing else can check it. `BackupService.SetPassword` then saves the verifier and removes the value in one transaction. If that fails, the password still works, and the next correct password tries again.
- `fileHash` of an unfinished file holds the ID of its key, which is the random salt. The next backup only reuses files with the key of the current password. No release stored a password hash there.

### Leftovers of the MD5 value
SQLite keeps deleted values in free space, and the database is copied to several places. `PasswordHashCleanup` therefore runs once per process before the first job that needs the password:

- It rewrites the database if the value is still in the file. The next upload then replaces the copy on the medium, and on FTP also deletes `backup.bshdb.old`. A restore uploads nothing, so the value stays there until the next backup, deletion, or decryption.
- It puts the verifier into the `.bak` copies of earlier migrations. A copy made with another password keeps its value, because only that value can check the password. An older release cannot open a cleaned copy with any password.
- It deletes snapshots older than a day that a crash left in the temporary folder.
- It cannot reach copies that someone made earlier, or old data in unused sectors of a disk. Users who worry about this need a new password, best with an empty medium.

### Older releases
Released versions up to 3.10 and beta 3 only know schema 9. Schema 13 changes no table and also stops builds of `main` that do not know the new file types. All of them refuse a newer database, also when it is imported from a medium. A computer with an old local database is stopped by the marker after the next backup. A backup with schema 13 cannot go back to an older release.

## Decrypt

- For each file the job commits the plain `fileType` first and deletes the encrypted file afterwards, so the metadata always points to a complete file.
  - An encrypted file in the current format is decrypted only if it is complete and the password is correct. If only the decrypted file is left, for example after an interruption and an import, the job accepts it if it is not too small. Otherwise the user could never remove the encryption. For a file in the old format, the job checks the size before the commit. The recorded size can be wrong, because a source file can change between the listing and the copy. The job therefore also accepts a file whose padding proves the password (at least 4 bytes), or if another file of the same backup proved it. Without any proof it uses the decrypted file and keeps the encrypted one. If another file of that backup could not be decrypted, the file stays encrypted and is reported.
  - A file that is marked as not usable is skipped with a warning if neither the encrypted nor the decrypted file exists on a reachable medium. An interrupted deletion can leave such entries. Every other missing file is an error.
  - `x` is stored as `x.enc`, which is also the target of the decrypted `x.enc`. The job decrypts `x` first and never overwrites a stored file that another file version still needs.
- If every file succeeded, it disables the configuration encryption flags. After cancellation or file errors the flags stay set, and the backup holds plain and encrypted files that both restore. Running the job again continues with the remaining files.
- The database is uploaded, also after cancellation.

## Retention

- Old backups are removed after a backup that succeeded without errors. Interval retention always keeps the newest backup.
- Automatic retention keeps the newest backup of each day, and of each week once a backup is older than about a month. A refreshed backup covers the time from `versionValidSince` to its date. It is also kept if it was the newest backup at the end of any day or week in that time, so at most one more backup per period stays. Days use the daily or weekly rule by their own age.
- Automatic retention also runs when a new version was saved with file errors (`JobSessionResult.SavedWithFileErrors`). `BackupJob` reports this only after the database upload, and not when a whole source folder could not be read. Interval retention does not run in this case.
- If the backup medium is too full (`JobSessionResult.InsufficientDiskSpace`), backups that are already expired are deleted, oldest first, and the backup is retried once. Interval retention stops deleting once the estimated space is available. A backup that cannot be deleted completely does not keep the others from being deleted. There is no retry when no backup was deleted completely, or when a deletion did not start or was canceled.
- A partly deleted backup (`VersionDetails.HasUnusableFiles`, also after a canceled deletion) never replaces an older, complete one. Its deletion is tried again whenever retention would remove it.
- The first attempt defers the insufficient-space error. It is shown once, and only if the run finally fails for that reason.
- Any other failure or cancellation deletes nothing.
- Manual, tray, command-line, and first backups never run retention.

## Concurrency and cancellation

- Only one engine task runs at a time. `BackupService` creates jobs inside its lock, because a job created earlier could still use a target that is changed before the job starts.
- Shells cancel for the user through `JobRuntime.Cancel` and stop for the system through `JobRuntime.Interrupt`. Only `Cancel` removes the files that an unfinished backup has copied.
- Jobs report every file and can be much faster than the UI, so shells limit progress updates. WinUI view models keep only the latest progress and queue at most one low-priority update for each kind (`LatestValueUpdater`), so the end of a job never waits behind old progress. WinForms skips updates that follow within 100 ms

## Backup medium

### Availability
- A successful `CheckMedia` result is cached, except for FTP, and reused for 30 seconds after the real check. A failed or aborted check discards it. The WinUI overview passes `useRecentResult: false`, because the medium can be removed during a job.
- `BackupService` never runs `CheckMedia` and a job at the same time, because a check writes a test file and closes the network connection. Each waits for the other. A job must therefore never call `CheckMedia`. It checks its own storage provider instead.
- Write access is checked only for actions that change the medium (`ActionType.RequiresWriteAccess`). Restore and preview accept a write-protected medium. A cached result of a read-only check is never used for a writing action.

### Updating the database on the medium
- `Job.UpdateDatabaseOnStorage` uploads a `DatabaseSnapshot`, because recent changes can still be in the local write-ahead log. Storage providers write the new file next to the old one and swap it in when it is complete.
- The order is database, version marker (`backup.bshv`), then `StorageVersionOnMedium` in the local settings. `OldBackupPrevent` is raised before that.
- The medium check accepts the current version and the last version that was written to the medium. A job that stops between these steps therefore does not lock the medium, while a marker written by another computer is still rejected.
- `StorageVersionOnMedium` can be older than the marker, for example after an import (the uploaded snapshot is older than the marker) or when a job stops before recording it. Before a job raises `OldBackupPrevent`, it therefore records the marker that its own medium check accepted (`IStorageProvider.AcceptedVersion`). Checks alone never record it: a background check can be outdated by a running job.
- On a file system, the rename that swaps in the database or the marker is written through to the disk (`Win32Stuff.MoveFileWriteThrough`). Otherwise a power loss could bring back an older marker after the new version was recorded. Accepting older markers instead would also accept a medium restored from an old copy. A network server or a disk that ignores write-through can still lose the rename.
- An FTP server that does not replace files on rename has no `backup.bshdb` for a moment. If the update stops there, `backup.bshdb.old` is the last complete database. `BackupDatabaseFile` holds the rule for imports, checks for an empty target, and the next update, which restores it first. `.old` is only deleted while `backup.bshdb` exists, which happens after every upload, and `.tmp` is never used as a database.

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
