// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Services;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;

namespace BSH.MainApp.Services;

public class SetupService : ISetupService
{
    private readonly IConfigurationManager configurationManager;
    private readonly IQueryManager queryManager;
    private readonly IDbClientFactory dbClientFactory;

    public SetupService(
        IConfigurationManager configurationManager,
        IQueryManager queryManager,
        IDbClientFactory dbClientFactory)
    {
        this.configurationManager = configurationManager;
        this.queryManager = queryManager;
        this.dbClientFactory = dbClientFactory;
    }

    public string? GetDefaultSourceFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return documents.Length > 2 ? documents : null;
    }

    public bool TryAddSourceFolder(IList<string> sources, string folderPath, out string? error)
    {
        error = null;

        if (!PathRules.TryNormalizeFolderPath(folderPath, out var fullPath))
        {
            error = "Settings_Sources_InvalidPath".GetLocalizedOrKey();
            return false;
        }

        if (PathRules.IsDriveRoot(fullPath))
        {
            error = "Settings_Sources_DriveRootRisky".GetLocalizedOrKey();
            return false;
        }

        var folderName = Path.GetFileName(fullPath);
        if (sources.Any(source =>
            string.Equals(
                Path.GetFileName(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                folderName,
                StringComparison.OrdinalIgnoreCase)))
        {
            error = "Settings_Sources_SameName".GetLocalizedOrKey();
            return false;
        }

        sources.Add(fullPath);
        return true;
    }

    public string BuildLocalBackupFolder(string driveRoot)
    {
        return MediaTargetApplier.BuildLocalBackupFolder(driveRoot);
    }

    public bool IsLocalBackupFolderAvailable(string backupFolder)
    {
        return !Directory.Exists(backupFolder);
    }

    public void ApplyNewConfiguration(NewSetupConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configurationManager.TaskType = configuration.TaskType;
        configurationManager.SourceFolder = string.Join("|", configuration.SourceFolders);
        configurationManager.Medium = "1";

        switch (configuration.TargetKind)
        {
            case MediaTargetKind.LocalDrive:
                Directory.CreateDirectory(configuration.LocalBackupFolder!);
                MediaTargetApplier.ApplyLocalTarget(configurationManager, configuration.LocalBackupFolder, configuration.MediaVolumeSerial);
                break;
            case MediaTargetKind.Unc:
                MediaTargetApplier.ApplyUncTarget(configurationManager, configuration.UncPath, configuration.UncUsername, configuration.UncPassword);
                break;
            case MediaTargetKind.Ftp:
                MediaTargetApplier.ApplyFtpTarget(
                    configurationManager,
                    configuration.FtpHost,
                    configuration.FtpPort,
                    configuration.FtpUser,
                    configuration.FtpPassword,
                    configuration.FtpFolder,
                    configuration.FtpEncoding,
                    encryptionMode: configuration.FtpEnforceUnencrypted ? "0" : "3",
                    allowUntrustedCertificate: configuration.FtpAllowUntrustedCertificate);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(configuration), configuration.TargetKind, "Unsupported setup target.");
        }

        configurationManager.IsConfigured = "1";
    }

    public IReadOnlyList<DiscoveredBackup> DiscoverBackupsOnDrive(string driveRoot)
    {
        var results = new List<DiscoveredBackup>();
        var backupsRoot = Path.Combine(
            driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            "Backups");

        if (!Directory.Exists(backupsRoot))
        {
            return results;
        }

        foreach (var computerDirectory in Directory.GetDirectories(backupsRoot))
        {
            var computerName = Path.GetFileName(computerDirectory);
            foreach (var userDirectory in Directory.GetDirectories(computerDirectory))
            {
                if (!BackupDatabaseExists(userDirectory))
                {
                    continue;
                }

                results.Add(new DiscoveredBackup
                {
                    ComputerName = computerName,
                    UserName = Path.GetFileName(userDirectory),
                    FolderPath = userDirectory
                });
            }
        }

        return results;
    }

    public bool BackupDatabaseExists(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        return File.Exists(Path.Combine(folderPath, "backup.bshdb"));
    }

    public bool CanRemapSourcePath(string originalPath, string newPath, out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(originalPath) || string.IsNullOrWhiteSpace(newPath))
        {
            error = "Setup_Validation_SourcePathEmpty".GetLocalizedOrKey();
            return false;
        }

        var originalName = Path.GetFileName(originalPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var newName = Path.GetFileName(newPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (string.Equals(originalName, newName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IsDriveRootPath(originalPath) && IsDriveRootPath(newPath))
        {
            return true;
        }

        error = "Setup_Validation_FolderNameMismatch".GetLocalizedOrKey();
        return false;
    }

    public void ReplaceDatabaseWithCopy(string sourceDatabasePath, string destinationDatabasePath)
    {
        PrepareDatabaseReplacement(destinationDatabasePath);
        File.Copy(sourceDatabasePath, destinationDatabasePath, true);
    }

    public void PrepareDatabaseReplacement(string destinationDatabasePath)
    {
        DbClientFactory.ClosePool();
        DeleteDatabaseFiles(destinationDatabasePath);

        var destinationDirectory = Path.GetDirectoryName(destinationDatabasePath);
        if (!string.IsNullOrEmpty(destinationDirectory))
        {
            Directory.CreateDirectory(destinationDirectory);
        }
    }

    public async Task RemapSourcesAsync(IReadOnlyList<SourceRemap> remaps)
    {
        await BackupDatabaseImport.RemapVersionSourcesAsync(
            dbClientFactory, queryManager.GetVersions(), remaps.Select(remap => (remap.OriginalPath, remap.CurrentPath)));

        configurationManager.SourceFolder = string.Join("|", remaps.Select(remap => remap.CurrentPath));
        configurationManager.TaskType = TaskType.Manual;
    }

    public async Task ConvertFileTypesForLocalImportAsync()
    {
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 1 WHERE fileType = 3");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 2 WHERE fileType = 4");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 6 WHERE fileType = 5");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 7 WHERE fileType = 8");
    }

    public async Task ConvertFileTypesForFtpImportAsync()
    {
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 3 WHERE fileType = 1");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 4 WHERE fileType = 2");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 5 WHERE fileType = 6");
        await dbClientFactory.ExecuteNonQueryAsync("UPDATE fileversiontable SET fileType = 8 WHERE fileType = 7");
    }

    private static bool IsDriveRootPath(string path)
    {
        try
        {
            return PathRules.IsDriveRoot(path);
        }
        catch
        {
            return path.Length == 3;
        }
    }

    private static void DeleteDatabaseFiles(string databaseFile)
    {
        foreach (var path in new[] { databaseFile, databaseFile + "-wal", databaseFile + "-shm" })
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
