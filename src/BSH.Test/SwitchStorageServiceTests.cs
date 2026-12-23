// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Security;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

public class SwitchStorageServiceTests
{
    private const string DatabaseFileName = "testdb_switch_storage.db";

    private string databasePath;
    private string tempRoot;
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private RecordingBackupService backupService;
    private PathOnlySetupService setupService;
    private ISwitchStorageService switchStorageService;

    [SetUp]
    public async Task Setup()
    {
        DbClientFactory.ClosePool();

        tempRoot = Path.Combine(Path.GetTempPath(), "bsh-switch-storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        databasePath = Path.Combine(tempRoot, DatabaseFileName);

        if (File.Exists(databasePath))
        {
            File.Delete(databasePath);
        }

        dbClientFactory = new DbClientFactory();
        await dbClientFactory.InitializeAsync(databasePath);

        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();

        configurationManager.MediumType = MediaType.LocalDevice;
        configurationManager.BackupFolder = @"D:\OldBackups";
        configurationManager.MediaVolumeSerial = "OLDVOL";
        configurationManager.FtpHost = "old.example";
        configurationManager.FtpPort = "21";
        configurationManager.FtpUser = "olduser";
        configurationManager.FtpPass = "oldpass";
        configurationManager.FtpFolder = "/old";
        configurationManager.FtpCoding = "UTF8";

        backupService = new RecordingBackupService(configurationManager);
        setupService = new PathOnlySetupService();
        switchStorageService = new SwitchStorageService(backupService, setupService);
    }

    [TearDown]
    public void Cleanup()
    {
        DbClientFactory.ClosePool();

        if (Directory.Exists(tempRoot))
        {
            try
            {
                Directory.Delete(tempRoot, true);
            }
            catch
            {
                // Best-effort cleanup for locked temp files.
            }
        }
    }

    [TestCase("backup.bshdb")]
    [TestCase("backup.bshdb.old")]
    public void LocalTargetContainsBackupDataReturnsTrueWhenBackupDatabaseExists(string fileName)
    {
        var driveRoot = Path.Combine(tempRoot, "F") + Path.DirectorySeparatorChar;
        var backupFolder = setupService.BuildLocalBackupFolder(driveRoot);
        Directory.CreateDirectory(backupFolder);
        File.WriteAllText(Path.Combine(backupFolder, fileName), "existing");

        Assert.That(switchStorageService.LocalTargetContainsBackupData(driveRoot), Is.True);
    }

    [Test]
    public void LocalTargetContainsBackupDataReturnsFalseWhenTargetIsEmpty()
    {
        var driveRoot = Path.Combine(tempRoot, "G") + Path.DirectorySeparatorChar;

        Assert.That(switchStorageService.LocalTargetContainsBackupData(driveRoot), Is.False);
    }

    [Test]
    public async Task SwitchToLocalAsyncSwitchesToTheGivenTarget()
    {
        var driveRoot = Path.Combine(tempRoot, "H") + Path.DirectorySeparatorChar;
        var expectedFolder = setupService.BuildLocalBackupFolder(driveRoot);

        await switchStorageService.SwitchToLocalAsync(driveRoot, "NEVol", updateOldMedium: true);

        Assert.That(configurationManager.MediumType, Is.EqualTo(MediaType.LocalDevice));
        Assert.That(configurationManager.BackupFolder, Is.EqualTo(expectedFolder));
        Assert.That(configurationManager.MediaVolumeSerial, Is.EqualTo("NEVol"));
        Assert.That(configurationManager.UNCUsername, Is.EqualTo(""));
        Assert.That(configurationManager.UNCPassword, Is.EqualTo(""));
    }

    [Test]
    public async Task SwitchToLocalAsyncClearsZeroVolumeSerial()
    {
        var driveRoot = Path.Combine(tempRoot, "I") + Path.DirectorySeparatorChar;

        await switchStorageService.SwitchToLocalAsync(driveRoot, "0", updateOldMedium: true);

        Assert.That(configurationManager.MediaVolumeSerial, Is.EqualTo(""));
    }

    [Test]
    public async Task SwitchToUncAsyncSwitchesToTheGivenTarget()
    {
        configurationManager.MediaVolumeSerial = "OLDVOL";
        configurationManager.UNCUsername = "old-user";
        configurationManager.UNCPassword = "old-password";
        configurationManager.FtpHost = "ftp.old";

        var unc = new SwitchStorageUncTarget(
            Path: @"\\fileserver\backups",
            Username: @"domain\backup",
            Password: "secret");

        await switchStorageService.SwitchToUncAsync(unc, updateOldMedium: true);

        Assert.That(configurationManager.MediumType, Is.EqualTo(MediaType.LocalDevice));
        Assert.That(configurationManager.BackupFolder, Is.EqualTo(@"\\fileserver\backups"));
        Assert.That(configurationManager.MediaVolumeSerial, Is.EqualTo(""));
        Assert.That(configurationManager.UNCUsername, Is.EqualTo(@"domain\backup"));
        Assert.That(
            Crypto.DecryptString(configurationManager.UNCPassword, DataProtectionScope.LocalMachine),
            Is.EqualTo("secret"));
        Assert.That(configurationManager.FtpHost, Is.EqualTo(""));
    }

    [Test]
    public async Task SwitchToFtpAsyncSwitchesToTheGivenTarget()
    {
        var ftp = new SwitchStorageFtpTarget(
            Host: "ftp.example",
            Port: "2121",
            User: "backup",
            Password: "secret",
            Folder: "/backups",
            Encoding: "ISO-8859-1",
            EnforceUnencrypted: true);

        await switchStorageService.SwitchToFtpAsync(ftp, updateOldMedium: true);

        Assert.That(configurationManager.MediumType, Is.EqualTo(MediaType.FileTransferServer));
        Assert.That(configurationManager.BackupFolder, Is.EqualTo(""));
        Assert.That(configurationManager.FtpHost, Is.EqualTo("ftp.example"));
        Assert.That(configurationManager.FtpPort, Is.EqualTo("2121"));
        Assert.That(configurationManager.FtpUser, Is.EqualTo("backup"));
        Assert.That(configurationManager.FtpPass, Is.EqualTo("secret"));
        Assert.That(configurationManager.FtpFolder, Is.EqualTo("/backups"));
        Assert.That(configurationManager.FtpCoding, Is.EqualTo("ISO-8859-1"));
        Assert.That(configurationManager.FtpEncryptionMode, Is.EqualTo("0"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SwitchPassesOnWhetherTheOldMediumIsUpdated(bool updateOldMedium)
    {
        await switchStorageService.SwitchToLocalAsync(tempRoot, "NEWVOL", updateOldMedium);
        await switchStorageService.SwitchToUncAsync(new SwitchStorageUncTarget(@"\\fileserver\backups", "", ""), updateOldMedium);
        await switchStorageService.SwitchToFtpAsync(
            new SwitchStorageFtpTarget("ftp.example", "21", "backup", "secret", "/backups", "UTF-8", EnforceUnencrypted: false),
            updateOldMedium);

        Assert.That(backupService.OldMediumUpdates, Is.EqualTo(new[] { updateOldMedium, updateOldMedium, updateOldMedium }));
    }

    /// <summary>
    /// Mirrors SetupService.BuildLocalBackupFolder without pulling in unused setup dependencies.
    /// </summary>
    private sealed class PathOnlySetupService : ISetupService
    {
        public string BuildLocalBackupFolder(string driveRoot)
        {
            var root = driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.Combine(root, "Backups", Environment.MachineName, Environment.UserName);
        }

        public string? GetDefaultSourceFolder() => throw new NotSupportedException();
        public bool TryAddSourceFolder(IList<string> sources, string folderPath, out string? error) => throw new NotSupportedException();
        public bool IsLocalBackupFolderAvailable(string backupFolder) => throw new NotSupportedException();
        public void ApplyNewConfiguration(NewSetupConfiguration configuration) => throw new NotSupportedException();
        public IReadOnlyList<DiscoveredBackup> DiscoverBackupsOnDrive(string driveRoot) => throw new NotSupportedException();
        public bool BackupDatabaseExists(string folderPath) => throw new NotSupportedException();
        public bool CanRemapSourcePath(string originalPath, string newPath, out string? error) => throw new NotSupportedException();
        public void ReplaceDatabaseWithCopy(string sourceDatabasePath, string destinationDatabasePath) => throw new NotSupportedException();
        public void PrepareDatabaseReplacement(string destinationDatabasePath) => throw new NotSupportedException();
        public Task RemapSourcesAsync(IReadOnlyList<SourceRemap> remaps) => throw new NotSupportedException();
        public Task ConvertFileTypesForLocalImportAsync() => throw new NotSupportedException();
        public Task ConvertFileTypesForFtpImportAsync() => throw new NotSupportedException();
    }

    private sealed class RecordingBackupService(IConfigurationManager configurationManager) : FakeBackupService
    {
        public List<bool> OldMediumUpdates { get; } = [];

        public override Task SwitchMediumAsync(Action<IConfigurationManager> applyTarget, bool updateOldMedium = true)
        {
            OldMediumUpdates.Add(updateOldMedium);
            applyTarget(configurationManager);
            return Task.CompletedTask;
        }
    }
}
