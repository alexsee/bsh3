// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Contracts.Storage;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

public class BackupService : IBackupService
{
    private static readonly ILogger _logger = Log.ForContext<BackupService>();

    private readonly IConfigurationManager configurationManager;

    private readonly IQueryManager queryManager;

    private readonly IStorageFactory storageFactory;

    private readonly IDbClientFactory dbClientFactory;
    private readonly IVssClient vssClient;
    private readonly IFileCollectorServiceFactory fileCollectorServiceFactory;
    private readonly IVersionQueryRepository versionQueryRepository;
    private readonly IBackupMutationRepository backupMutationRepository;

    private readonly object currentTaskSync = new();
    private bool jobActive;

    private string password;

    private DateTime lastMediaCheckDate;

    private bool lastMediaCheckResult;

    private bool lastMediaCheckRequiredWriteAccess;

    public BackupService(
        IConfigurationManager configurationManager,
        IQueryManager queryManager,
        IDbClientFactory dbClientFactory,
        IStorageFactory storageFactory,
        IVssClient vssClient,
        IFileCollectorServiceFactory fileCollectorServiceFactory,
        IVersionQueryRepository versionQueryRepository,
        IBackupMutationRepository backupMutationRepository)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);
        ArgumentNullException.ThrowIfNull(queryManager);
        ArgumentNullException.ThrowIfNull(dbClientFactory);
        ArgumentNullException.ThrowIfNull(storageFactory);
        ArgumentNullException.ThrowIfNull(vssClient);
        ArgumentNullException.ThrowIfNull(fileCollectorServiceFactory);
        ArgumentNullException.ThrowIfNull(versionQueryRepository);
        ArgumentNullException.ThrowIfNull(backupMutationRepository);

        this.configurationManager = configurationManager;
        this.queryManager = queryManager;
        this.dbClientFactory = dbClientFactory;
        this.storageFactory = storageFactory;
        this.vssClient = vssClient;
        this.fileCollectorServiceFactory = fileCollectorServiceFactory;
        this.versionQueryRepository = versionQueryRepository;
        this.backupMutationRepository = backupMutationRepository;
    }

    /// <inheritdoc />
    public async Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true)
    {
        using (var storage = storageFactory.GetCurrentStorageProvider())
        {
            // have we checked before?
            // A successful read-only check says nothing about write access.
            var cachedResultApplies = lastMediaCheckResult && (lastMediaCheckRequiredWriteAccess || !requireWriteAccess);
            if (cachedResultApplies && storage.Kind != StorageProviderKind.Ftp && DateTime.Now.Subtract(lastMediaCheckDate).TotalSeconds < 30)
            {
                lastMediaCheckDate = DateTime.Now;
                return lastMediaCheckResult;
            }

            // check
            lastMediaCheckDate = DateTime.Now;
            lastMediaCheckResult = await storage.CheckMedium(quickCheck, requireWriteAccess);
            lastMediaCheckRequiredWriteAccess = requireWriteAccess;
        }

        return lastMediaCheckResult;
    }

    /// <summary>
    /// Sets the current password.
    /// </summary>
    /// <param name="password"></param>
    public void SetPassword(string password)
    {
        this.password = password;
    }

    /// <summary>
    /// Returns the current password, or null if it does not belong to the configured encryption.
    /// Every job and preview takes the password from here.
    /// </summary>
    /// <returns></returns>
    public string GetPassword()
    {
        DiscardStalePassword();
        return this.password;
    }

    /// <summary>
    /// Returns if a password has been set that belongs to the configured encryption.
    /// </summary>
    /// <returns></returns>
    public bool HasPassword()
    {
        return !string.IsNullOrEmpty(GetPassword());
    }

    /// <summary>
    /// Forgets the password after encryption was removed or set up again with another password.
    /// Files encrypted with the old password could not be restored after a restart.
    /// </summary>
    private void DiscardStalePassword()
    {
        if (password != null
            && !string.Equals(Hash.GetMD5Hash(password), configurationManager.EncryptPassMD5, StringComparison.Ordinal))
        {
            password = null;
        }
    }

    /// <inheritdoc />
    public Task SwitchMediumAsync(Action<IConfigurationManager> applyTarget, bool updateOldMedium = true)
    {
        ArgumentNullException.ThrowIfNull(applyTarget);

        return RunWithoutJobsAsync(async () =>
        {
            if (updateOldMedium)
            {
                await UpdateOldMediumAsync();
            }

            await new MediumSwitch(configurationManager, dbClientFactory, storageFactory).RunAsync(applyTarget);

            // The cached check belongs to the old medium.
            lastMediaCheckResult = false;
        });
    }

    /// <inheritdoc />
    public async Task<bool> TryChangeTargetWithoutBackupsAsync(Action<IConfigurationManager> applyTarget)
    {
        ArgumentNullException.ThrowIfNull(applyTarget);

        var changed = false;
        await RunWithoutJobsAsync(async () =>
        {
            if (await queryManager.GetNumberOfVersionsAsync() > 0)
            {
                return;
            }

            await RemoveHiddenFilesAsync();

            // The next backup would reuse files of a remaining unfinished backup, which exist only on the old medium.
            await BackupDatabaseImport.ClearBackupHistoryAsync(dbClientFactory);
            applyTarget(configurationManager);
            lastMediaCheckResult = false;
            changed = true;
        });

        return changed;
    }

    /// <summary>
    /// Removes files of unfinished backups and earlier deletions from the current medium. The user cannot see them,
    /// so a missing medium must not prevent the change of the target.
    /// </summary>
    private async Task RemoveHiddenFilesAsync()
    {
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            using var leftoverFiles = versionQueryRepository.GetLeftoverFiles(dbClient);
            if (leftoverFiles.Tables[0].Rows.Count == 0
                && (await versionQueryRepository.GetUnfinishedVersionsAsync(dbClient)).Count == 0)
            {
                return;
            }
        }

        try
        {
            // A missing medium can block for a long time.
            await Task.Run(async () =>
            {
                using var deleteJob = new DeleteJob(storageFactory.GetCurrentStorageProvider(),
                    dbClientFactory,
                    queryManager,
                    configurationManager,
                    versionQueryRepository,
                    backupMutationRepository,
                    silent: true);
                await deleteJob.DeleteAsync();
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Hidden files could not be removed from the current backup medium.");
        }
    }

    /// <summary>
    /// Saves the latest database on the current medium, so the backups there can be imported later.
    /// </summary>
    private async Task UpdateOldMediumAsync()
    {
        // An empty history has nothing to preserve and could replace a better database on the medium.
        if (await queryManager.GetNumberOfVersionsAsync() == 0)
        {
            return;
        }

        try
        {
            // A missing medium can block for a long time.
            await Task.Run(async () =>
            {
                using var storage = storageFactory.GetCurrentStorageProvider();
                if (!await storage.CheckMedium())
                {
                    throw new DeviceNotReadyException();
                }

                storage.Open();
                using var snapshot = DatabaseSnapshot.Create(dbClientFactory.DatabaseFile);
                storage.UploadDatabaseFile(snapshot.FilePath);
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The current backup medium could not be updated before the switch.");
            throw new OldMediumNotUpdatedException(ex);
        }
    }

    /// <summary>
    /// Runs the action while no job is running. A job started during the action would still use the old medium.
    /// </summary>
    private async Task RunWithoutJobsAsync(Func<Task> action)
    {
        lock (currentTaskSync)
        {
            if (jobActive)
            {
                throw new TaskRunningException();
            }

            jobActive = true;
        }

        try
        {
            await action();
        }
        finally
        {
            lock (currentTaskSync)
            {
                jobActive = false;
            }
        }
    }

    /// <summary>
    /// Starts a backup job with the given parameters.
    /// </summary>
    public Task StartBackup(
        string title,
        string description,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool fullBackup = false,
        string sources = "",
        bool silent = false,
        CancellationToken interruptToken = default)
    {
        var backupJob = new BackupJob(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            fileCollectorServiceFactory,
            this.vssClient,
            versionQueryRepository,
            backupMutationRepository,
            silent)
        {
            Title = title,
            Description = description,
            FullBackup = fullBackup,
            Sources = sources,
            SourceFolder = configurationManager.SourceFolder,
            Password = GetPassword(),
            InterruptToken = interruptToken
        };

        return StartJob(jobReport, ActionType.Backup, backupJob, () => backupJob.BackupAsync(cancellationToken), cancellationToken, silent, requirePassword: true);
    }

    /// <summary>
    /// Starts a restore job with the given parameters.
    /// </summary>
    public Task StartRestore(
        string version,
        string file,
        string destination,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        FileOverwrite overwrite = FileOverwrite.Ask,
        bool silent = false)
    {
        var restoreJob = new RestoreJob(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository)
        {
            Version = int.TryParse(version, out var versionId)
                ? versionId
                : throw new ArgumentException("Invalid version ID", nameof(version)),
            File = file,
            Destination = destination,
            FileOverwrite = overwrite,
            Password = GetPassword()
        };

        return StartJob(jobReport, ActionType.Restore, restoreJob, () => restoreJob.RestoreAsync(cancellationToken), cancellationToken, silent, requirePassword: true);
    }

    /// <summary>
    /// Starts a deletion job for the given version.
    /// </summary>
    public Task StartDelete(
        string version,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false)
    {
        var deleteJob = new DeleteJob(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository,
            silent)
        {
            Version = version
        };

        return StartJob(jobReport, ActionType.Delete, deleteJob, () => deleteJob.DeleteAsync(cancellationToken), cancellationToken, silent);
    }

    /// <summary>
    /// Starts a new single deletion job given the file or path filter.
    /// When <paramref name="versionIds"/> is provided, only those backup versions are targeted.
    /// </summary>
    public Task StartDeleteSingle(
        string fileFilter,
        string pathFilter,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false,
        IReadOnlyList<int> versionIds = null)
    {
        var deleteJob = new DeleteSingleJob(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository);

        return StartJob(jobReport, ActionType.Delete, deleteJob, () => deleteJob.DeleteSingleAsync(fileFilter, pathFilter, versionIds, cancellationToken), cancellationToken, silent);
    }

    /// <summary>
    /// Starts a new edit job.
    /// </summary>
    public Task StartEdit(
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false)
    {
        var editJob = new EditJob(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository)
        {
            Password = GetPassword()
        };

        return StartJob(jobReport, ActionType.Modify, editJob, EditAsync, cancellationToken, silent, requirePassword: true);

        async Task EditAsync()
        {
            await editJob.EditAsync(cancellationToken);
            DiscardStalePassword();
        }
    }

    private Task StartJob(
        IJobReport jobReport,
        ActionType actionType,
        Job job,
        Func<Task> runAsync,
        CancellationToken cancellationToken,
        bool silent,
        bool requirePassword = false)
    {
        ArgumentNullException.ThrowIfNull(jobReport);
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(runAsync);

        lock (currentTaskSync)
        {
            if (jobActive)
            {
                job.Dispose();
                throw new TaskRunningException();
            }

            if (requirePassword && configurationManager.Encrypt == 1 && !HasPassword())
            {
                job.Dispose();
                throw new PasswordRequiredException();
            }

            jobActive = true;

            try
            {
                job.AddObserver(jobReport);
                jobReport.ReportAction(actionType, silent);

                var task = Task.Run(async () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await runAsync();
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.Error(ex, "Exception during {Action} job.", actionType);
                        job.ReportState(JobState.ERROR);
                        throw;
                    }
                    finally
                    {
                        try
                        {
                            job.Dispose();
                        }
                        finally
                        {
                            lock (currentTaskSync)
                            {
                                jobActive = false;
                            }
                        }
                    }
                });

                return task;
            }
            catch
            {
                jobActive = false;
                job.Dispose();
                throw;
            }
        }
    }

    /// <summary>
    /// Sets the stable state of a backup.
    /// </summary>
    public async Task SetStableAsync(string version, bool stable)
    {
        await backupMutationRepository.SetVersionStableAsync(version, stable);
    }

    /// <summary>
    /// Edits the details of a version.
    /// </summary>
    public async Task UpdateVersionAsync(string version, VersionDetails versionDetails)
    {
        ArgumentNullException.ThrowIfNull(versionDetails);
        if (!long.TryParse(version, out var versionId))
        {
            throw new ArgumentException("Invalid version ID", nameof(version));
        }

        await backupMutationRepository.UpdateVersionDetailsAsync(versionId, versionDetails.Title, versionDetails.Description);
    }
}
