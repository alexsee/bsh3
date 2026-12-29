// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Contracts.Repo;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Repo;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test;

public class BackupLocalizedFolderTests
{
    private string rootDir;
    private string sourceDir;
    private string backupDir;
    private IDbClientFactory dbClientFactory;
    private IConfigurationManager configurationManager;
    private IQueryManager queryManager;
    private IVersionQueryRepository versionQueryRepository;
    private IBackupMutationRepository backupMutationRepository;
    private IFileCollectorServiceFactory fileCollectorServiceFactory;
    private VssClientMock vssClient;

    [SetUp]
    public async Task Setup()
    {
        rootDir = Path.Combine(Path.GetTempPath(), "BSH.Test", "localized-" + Guid.NewGuid().ToString("N"));
        sourceDir = Path.Combine(rootDir, "source");
        backupDir = Path.Combine(rootDir, "backup");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(backupDir);

        dbClientFactory = await TestDatabase.CreateAsync(Path.Combine(rootDir, "testdb.db"));
        configurationManager = new ConfigurationManager(dbClientFactory);
        await configurationManager.InitializeAsync();
        configurationManager.BackupFolder = backupDir;
        configurationManager.SourceFolder = sourceDir;
        configurationManager.MediaVolumeSerial = "";
        configurationManager.OldBackupPrevent = "0";
        configurationManager.ShowLocalizedPath = "1";

        versionQueryRepository = new VersionQueryRepository();
        backupMutationRepository = new BackupMutationRepository(dbClientFactory);
        fileCollectorServiceFactory = new FileCollectorServiceFactory();
        vssClient = new VssClientMock();
        queryManager = new QueryManager(dbClientFactory, configurationManager, new StorageFactory(configurationManager));
    }

    [TearDown]
    public void TearDown()
    {
        DbClientFactory.ClosePool();
        TempDirectory.DeleteBestEffort(rootDir);
    }

    [Test]
    [Platform("Win")]
    public async Task BackupStoresLocalizedDisplayNameFromDesktopIni()
    {
        var folder = Path.Combine(sourceDir, "PlainFolder");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "localized");
        File.WriteAllText(Path.Combine(folder, "desktop.ini"), "[.ShellClassInfo]\r\nLocalizedResourceName=Localized Folder Name\r\n");
        File.SetAttributes(Path.Combine(folder, "desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.ReadOnly);

        await RunBackupAsync();

        using var dbClient = dbClientFactory.CreateDbClient();
        var displayName = await dbClient.ExecuteScalarAsync("SELECT folder FROM folderjunctiontable LIMIT 1");
        Assert.That(displayName?.ToString(), Is.EqualTo("Localized Folder Name"));

        var localizedPath = await queryManager.GetLocalizedPathAsync(TestPath.Native("\\") + Path.GetFileName(sourceDir) + TestPath.Native("\\PlainFolder\\"));
        Assert.That(localizedPath, Does.Contain("Localized Folder Name"));
    }

    [Test]
    public async Task BackupOfOrdinaryFoldersDoesNotStoreDisplayNameRows()
    {
        var folder = Path.Combine(sourceDir, "plain");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "plain");

        await RunBackupAsync();

        using var dbClient = dbClientFactory.CreateDbClient();
        var count = Convert.ToInt32(await dbClient.ExecuteScalarAsync("SELECT COUNT(*) FROM folderjunctiontable"));
        Assert.That(count, Is.EqualTo(0));
    }

    private async Task RunBackupAsync()
    {
        using var storage = new FileSystemStorage(configurationManager);
        using var job = new BackupJob(
            storage,
            dbClientFactory,
            queryManager,
            configurationManager,
            fileCollectorServiceFactory,
            vssClient,
            versionQueryRepository,
            backupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "Localized",
            Description = "",
        };

        await job.BackupAsync(CancellationToken.None);
        Assert.That(job.FileErrorList, Is.Empty);
    }
}
