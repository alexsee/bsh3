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

    private readonly SemaphoreSlim mediumAccess = new(1, 1);

    private readonly Func<DateTime> clock;

    private string password;

    // The verifier for which this process already removed old password hashes from copies of the database.
    private string cleanedVerifier;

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
        IBackupMutationRepository backupMutationRepository,
        Func<DateTime> clock = null)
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
        this.clock = clock ?? (() => DateTime.Now);
    }

    public async Task<bool> CheckMedia(bool quickCheck = false, bool requireWriteAccess = true, bool useRecentResult = true)
    {
        await mediumAccess.WaitAsync();
        try
        {
            using var storage = storageFactory.GetCurrentStorageProvider();

            var cachedResultApplies = useRecentResult && lastMediaCheckResult && (lastMediaCheckRequiredWriteAccess || !requireWriteAccess);
            if (cachedResultApplies && storage.Kind != StorageProviderKind.Ftp && clock().Subtract(lastMediaCheckDate).TotalSeconds < 30)
            {
                return true;
            }

            lastMediaCheckResult = false;
            var available = await storage.CheckMedium(quickCheck, requireWriteAccess);
            lastMediaCheckDate = clock();
            lastMediaCheckRequiredWriteAccess = requireWriteAccess;
            lastMediaCheckResult = available;
            return available;
        }
        finally
        {
            mediumAccess.Release();
        }
    }

    /// <inheritdoc />
    public bool SetPassword(string password)
    {
        if (!BackupPassword.IsCorrect(configurationManager, password))
        {
            return false;
        }

        this.password = password;
        PasswordHashCleanup.TryReplacePasswordHash(dbClientFactory, configurationManager, password);
        return true;
    }

    public string GetPassword()
    {
        DiscardStalePassword();
        return this.password;
    }

    public bool HasPassword()
    {
        return !string.IsNullOrEmpty(GetPassword());
    }

    private void DiscardStalePassword()
    {
        if (password != null && !BackupPassword.IsCorrect(configurationManager, password))
        {
            password = null;
        }
    }

    public Task SwitchMediumAsync(Action<IConfigurationManager> applyTarget, bool updateOldMedium = true)
    {
        ArgumentNullException.ThrowIfNull(applyTarget);

        return RunWithoutJobsAsync(async () =>
        {
            if (updateOldMedium)
            {
                await UpdateOldMediumAsync();
            }

            var mediumSwitch = new MediumSwitch(configurationManager, dbClientFactory, storageFactory);
            await Task.Run(() => mediumSwitch.RunAsync(applyTarget));

            lastMediaCheckResult = false;
        });
    }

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

            await RemoveUnfinishedBackupsAsync();

            await BackupDatabaseImport.ClearBackupHistoryAsync(dbClientFactory);
            applyTarget(configurationManager);
            lastMediaCheckResult = false;
            changed = true;
        });

        return changed;
    }

    public Task ChangeTargetAsync(Action<IConfigurationManager> applyTarget)
    {
        ArgumentNullException.ThrowIfNull(applyTarget);

        return RunWithoutJobsAsync(() =>
        {
            applyTarget(configurationManager);
            lastMediaCheckResult = false;
            return Task.CompletedTask;
        });
    }

    public Task MoveBackupFolderAsync(string newFolder, Action<IConfigurationManager> applyTarget)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newFolder);
        ArgumentNullException.ThrowIfNull(applyTarget);

        return RunWithoutJobsAsync(async () =>
        {
            var move = new BackupFolderMove(configurationManager.BackupFolder, newFolder);
            var restoreTarget = MediaTargetApplier.CaptureFolderTarget(configurationManager);
            await Task.Run(move.Run);

            try
            {
                applyTarget(configurationManager);
            }
            catch
            {
                restoreTarget();
                await Task.Run(move.Undo);
                throw;
            }

            lastMediaCheckResult = false;
            await Task.Run(move.DeleteOldFolder);
        });
    }

    private async Task RemoveUnfinishedBackupsAsync()
    {
        using (var dbClient = dbClientFactory.CreateDbClient())
        {
            if ((await versionQueryRepository.GetUnfinishedVersionsAsync(dbClient)).Count == 0)
            {
                return;
            }
        }

        try
        {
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
            _logger.Warning(ex, "Files of unfinished backups could not be removed from the current backup medium.");
        }
    }

    private async Task UpdateOldMediumAsync()
    {
        if (await queryManager.GetNumberOfVersionsAsync() == 0)
        {
            return;
        }

        try
        {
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
        BackupJob CreateJob() => new(storageFactory.GetCurrentStorageProvider(),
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

        return StartJob(jobReport, ActionType.Backup, CreateJob, backupJob => backupJob.BackupAsync(cancellationToken), cancellationToken, silent, requirePassword: true);
    }

    public Task StartRestore(
        string version,
        string file,
        string destination,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        FileOverwrite overwrite = FileOverwrite.Ask,
        bool silent = false)
    {
        RestoreJob CreateJob() => new(storageFactory.GetCurrentStorageProvider(),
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

        return StartJob(jobReport, ActionType.Restore, CreateJob, restoreJob => restoreJob.RestoreAsync(cancellationToken), cancellationToken, silent, requirePassword: true);
    }

    public Task StartDelete(
        string version,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false)
    {
        DeleteJob CreateJob() => new(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository,
            silent)
        {
            Version = version
        };

        return StartJob(jobReport, ActionType.Delete, CreateJob, deleteJob => deleteJob.DeleteAsync(cancellationToken), cancellationToken, silent);
    }

    public Task StartDeleteSingle(
        string fileFilter,
        string pathFilter,
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false,
        IReadOnlyList<int> versionIds = null)
    {
        DeleteSingleJob CreateJob() => new(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository);

        return StartJob(jobReport, ActionType.Delete, CreateJob, deleteJob => deleteJob.DeleteSingleAsync(fileFilter, pathFilter, versionIds, cancellationToken), cancellationToken, silent);
    }

    public Task StartEdit(
        IJobReport jobReport,
        CancellationToken cancellationToken,
        bool silent = false)
    {
        EditJob CreateJob() => new(storageFactory.GetCurrentStorageProvider(),
            dbClientFactory,
            queryManager,
            configurationManager,
            versionQueryRepository,
            backupMutationRepository)
        {
            Password = GetPassword()
        };

        return StartJob(jobReport, ActionType.Modify, CreateJob, EditAsync, cancellationToken, silent, requirePassword: true);

        async Task EditAsync(EditJob editJob)
        {
            await editJob.EditAsync(cancellationToken);
            DiscardStalePassword();
        }
    }

    private Task StartJob<TJob>(
        IJobReport jobReport,
        ActionType actionType,
        Func<TJob> createJob,
        Func<TJob, Task> runAsync,
        CancellationToken cancellationToken,
        bool silent,
        bool requirePassword = false)
        where TJob : Job
    {
        ArgumentNullException.ThrowIfNull(jobReport);
        ArgumentNullException.ThrowIfNull(createJob);
        ArgumentNullException.ThrowIfNull(runAsync);

        lock (currentTaskSync)
        {
            if (jobActive)
            {
                throw new TaskRunningException();
            }

            // The password can be known without a new check, for example after importing the configuration
            // of an older release. The job must already see the new verifier.
            if (requirePassword && configurationManager.Encrypt == 1 && HasPassword())
            {
                PasswordHashCleanup.TryReplacePasswordHash(dbClientFactory, configurationManager, password);
            }

            var job = createJob();
            var needsPassword = requirePassword && configurationManager.Encrypt == 1;
            if (needsPassword && !HasPassword())
            {
                job.Dispose();
                throw new PasswordRequiredException();
            }

            var checkedPassword = needsPassword ? password : null;

            jobActive = true;

            try
            {
                job.AddObserver(jobReport);
                jobReport.ReportAction(actionType, silent);

                // The task must start even after a cancellation, because it disposes the job and clears jobActive.
                var task = Task.Run(async () =>
                {
                    var hasMediumAccess = false;
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await mediumAccess.WaitAsync(cancellationToken);
                        hasMediumAccess = true;
                        await RemoveOldPasswordHashesAsync(checkedPassword);
                        await runAsync(job);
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
                            if (hasMediumAccess)
                            {
                                mediumAccess.Release();
                            }

                            lock (currentTaskSync)
                            {
                                jobActive = false;
                            }
                        }
                    }
                }, CancellationToken.None);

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
    /// Removes the password hash of older releases from places that <see cref="SetPassword"/> does not clean,
    /// because reading them can take a while. Runs once, before the job uploads the database.
    /// </summary>
    private async Task RemoveOldPasswordHashesAsync(string checkedPassword)
    {
        var verifier = configurationManager.EncryptPassVerifier;
        if (checkedPassword == null || string.IsNullOrEmpty(verifier) || verifier == cleanedVerifier)
        {
            return;
        }

        await PasswordHashCleanup.CleanLeftoversAsync(dbClientFactory, checkedPassword, verifier);
        cleanedVerifier = verifier;
    }

    public async Task SetStableAsync(string version, bool stable)
    {
        await backupMutationRepository.SetVersionStableAsync(version, stable);
    }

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
