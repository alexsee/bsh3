// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Contracts.Services;

public interface IBackupService
{
    /// <summary>
    /// Checks if the backup medium is available and belongs to this configuration. Waits while a job runs.
    /// </summary>
    /// <param name="quickCheck">Use shorter timeouts where the backend supports them.</param>
    /// <param name="requireWriteAccess">
    /// Pass <c>false</c> for actions that only read, so a write-protected medium is accepted.
    /// Not every backend can test write access up front.
    /// </param>
    /// <param name="useRecentResult">
    /// Accept a successful check from the last 30 seconds. Pass <c>false</c> to show the current state to
    /// the user, because the medium may have been removed since then.
    /// </param>
    Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true, bool useRecentResult = true);
    string GetPassword();
    bool HasPassword();

    /// <summary>
    /// Uses the password for the next jobs if it belongs to the configured encryption. Returns false for a wrong
    /// password. A correct password also replaces the password hash of older releases.
    /// </summary>
    bool SetPassword(string password);
    Task SetStableAsync(string version, bool stable);
    Task UpdateVersionAsync(string version, VersionDetails versionDetails);
    /// <param name="interruptToken">Cancelled together with <paramref name="cancellationToken"/> if the copied files should be kept for the next backup.</param>
    Task StartBackup(string title, string description, IJobReport jobReport, CancellationToken cancellationToken, bool fullBackup = false, string sources = "", bool silent = false, CancellationToken interruptToken = default);
    /// <param name="version">The backup to delete, or null to only remove what unfinished backups left behind.</param>
    Task StartDelete(string version, IJobReport jobReport, CancellationToken cancellationToken, bool silent = false);
    Task StartDeleteSingle(string fileFilter, string pathFilter, IJobReport jobReport, CancellationToken cancellationToken, bool silent = false, IReadOnlyList<int> versionIds = null);
    Task StartEdit(IJobReport jobReport, CancellationToken cancellationToken, bool silent = false);
    Task StartRestore(string version, string file, string destination, IJobReport jobReport, CancellationToken cancellationToken, FileOverwrite overwrite = FileOverwrite.Ask, bool silent = false);

    /// <summary>
    /// Switches to a new, empty backup medium and clears the backup history. If the database cannot be
    /// uploaded there, the current target and the history stay unchanged.
    /// </summary>
    /// <param name="applyTarget">Writes the new target into the given configuration.</param>
    /// <param name="updateOldMedium">
    /// Saves the latest database on the old medium first. Pass <c>false</c> after the user agreed to
    /// continue without it.
    /// </param>
    /// <exception cref="Exceptions.OldMediumNotUpdatedException">The old medium is not available or cannot be updated.</exception>
    /// <exception cref="Exceptions.MediumNotEmptyException">The new medium already contains backups.</exception>
    /// <exception cref="Exceptions.TaskRunningException">A job is running.</exception>
    Task SwitchMediumAsync(Action<IConfigurationManager> applyTarget, bool updateOldMedium = true);

    /// <summary>
    /// Changes the backup target if there are no backups. Returns false and changes nothing if there are
    /// any, because new backups would refer to files that exist only on the old medium.
    /// </summary>
    /// <param name="applyTarget">Writes the new target into the given configuration.</param>
    /// <exception cref="Exceptions.TaskRunningException">A job is running.</exception>
    Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget);

    /// <summary>
    /// Changes how the current backups are reached, for example the folder after the user moved it or the
    /// FTP connection. The backup history stays.
    /// </summary>
    /// <param name="applyTarget">Writes the new target into the given configuration.</param>
    /// <exception cref="Exceptions.TaskRunningException">A job is running. Nothing was changed.</exception>
    Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget);

    /// <summary>
    /// Moves the backup folder and then changes the target. If this fails, the old target stays in use and
    /// the old folder keeps all its files.
    /// </summary>
    /// <param name="newFolder">A folder that is empty or does not exist. It can be on another drive.</param>
    /// <param name="applyTarget">Writes the new target into the given configuration.</param>
    /// <exception cref="Exceptions.TaskRunningException">A job is running. Nothing was changed.</exception>
    /// <exception cref="Exceptions.TargetFolderNotEmptyException">The new folder already contains files.</exception>
    /// <exception cref="Exceptions.TargetIsDriveRootException">The new folder is the top level of a drive.</exception>
    Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget);
}
