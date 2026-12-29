// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Helpers;
using BSH.Test.Mocks;
using NUnit.Framework;

namespace BSH.Test.Integration;

/// <summary>
/// Updates an encrypted backup of a release with schema 12. Its files use the old format, and its configuration
/// and unfinished files contain the MD5 value of the password.
/// </summary>
[Category("Smoke")]
public class EncryptionUpgradeTests
{
    private const string Password = "old release password";
    private static readonly string PasswordHash = Hash.GetMD5Hash(Password);

    private EngineJobTestContext context;
    private string sourceDir;
    private string backupDir;
    private DateTime now;

    [SetUp]
    public async Task SetUp()
    {
        context = await EngineJobTestContext.CreateAsync("encryption-upgrade");
        sourceDir = Directory.CreateDirectory(Path.Combine(context.RootDir, "source")).FullName;
        backupDir = Directory.CreateDirectory(Path.Combine(context.RootDir, "backup")).FullName;
        context.ConfigurationManager.SourceFolder = sourceDir;
        context.ConfigurationManager.BackupFolder = backupDir;
        now = new DateTime(2024, 5, 1, 12, 0, 0);
    }

    [TearDown]
    public async Task TearDown() => await context.DisposeAsync();

    [Test]
    public async Task ExistingBackup_WorksWithTheSamePasswordAndLosesTheHash([Values] bool migrationWasInterrupted)
    {
        Write("a.txt", "content of a");
        Write("empty.txt", "");
        await BackupAsync();
        await TurnIntoOldReleaseAsync();
        await MigrateAsync(migrationWasInterrupted);
        var service = CreateService();

        Assert.That(service.SetPassword("wrong"), Is.False);
        Assert.Throws<PasswordRequiredException>(() => _ = StartBackup(service));
        Assert.That(context.ConfigurationManager.EncryptPassMD5, Is.EqualTo(PasswordHash), "Nothing else can check the password yet.");
        Assert.That(service.SetPassword(Password), Is.True);
        Assert.That(context.ConfigurationManager.EncryptPassMD5, Is.Empty);

        Write("b.txt", "content of b");
        await StartBackup(service);

        Assert.That(await FileTypesAsync(), Is.EqualTo(new[] { 6, 6, 8 }), "Existing files keep their format.");
        AssertHashIsGone();
        Assert.That(Directory.GetFiles(context.RootDir, "*.bak"), Is.Not.Empty);
        await AssertRestoreAsync(Password, "a.txt", "b.txt", "empty.txt");

        // A new process only knows the saved settings.
        var configuration = new ConfigurationManager(context.DbFactory);
        await configuration.InitializeAsync();
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.True);
        Assert.That(BackupPassword.IsCorrect(configuration, "wrong"), Is.False);

        await service.StartEdit(new JobReportStub(), CancellationToken.None);

        Assert.That(context.ConfigurationManager.Encrypt, Is.Zero);
        Assert.That(context.ConfigurationManager.EncryptPassVerifier, Is.Empty);
        Assert.That(await FileTypesAsync(), Is.EqualTo(new[] { 1, 1, 1 }));
        await AssertRestoreAsync(null, "a.txt", "b.txt", "empty.txt");
    }

    [Test]
    public async Task InterruptedBackup_IsContinuedWithItsOldFiles([Values] bool migrationWasInterrupted)
    {
        Write("a.txt", "content of a");
        Write("b.txt", "content of b");
        Write("c.txt", "content of c");
        await BackupAsync(interruptAtFile: 2);
        await TurnIntoOldReleaseAsync();
        await MigrateAsync(migrationWasInterrupted);
        AssertNoUnfinishedFileHasTheHash();
        var service = CreateService();
        service.SetPassword(Password);

        await StartBackup(service);

        Assert.That(await FileTypesAsync(), Is.EqualTo(new[] { 6, 6, 8 }));
        AssertHashIsGone();
        await AssertRestoreAsync(Password, "a.txt", "b.txt", "c.txt");
    }

    /// <summary>
    /// The unfinished files have a password that is not the configured one. Reusing them would lose their content.
    /// </summary>
    [Test]
    public async Task InterruptedBackupWithAnotherPassword_IsNotReused()
    {
        Write("a.txt", "content of a");
        Write("b.txt", "content of b");
        Write("c.txt", "content of c");
        await BackupAsync(interruptAtFile: 2);
        await TurnIntoOldReleaseAsync(filePassword: "another password");
        await MigrateAsync();
        var service = CreateService();
        service.SetPassword(Password);

        await StartBackup(service);

        await AssertRestoreAsync(Password, "a.txt", "b.txt", "c.txt");
    }

    [Test]
    public async Task ReplacingTheHash_ContinuesAfterAnInterruption()
    {
        Write("a.txt", "content of a");
        await BackupAsync();
        await TurnIntoOldReleaseAsync();
        await MigrateAsync();

        // The application stopped between saving the verifier and removing the hash.
        var verifier = BackupPassword.CreateVerifier(EncryptionKey.Create(Password));
        context.ConfigurationManager.EncryptPassVerifier = verifier;
        var service = CreateService();

        Assert.That(service.SetPassword("wrong"), Is.False);
        Assert.That(service.SetPassword(Password), Is.True);

        Assert.That(context.ConfigurationManager.EncryptPassVerifier, Is.EqualTo(verifier));
        Assert.That(context.ConfigurationManager.EncryptPassMD5, Is.Empty);
        await StartBackup(service);
        AssertHashIsGone();
        await AssertRestoreAsync(Password, "a.txt");
    }

    /// <summary>
    /// The password can be known before the configuration of an older release is imported.
    /// </summary>
    [Test]
    public async Task ImportedConfigurationWithTheSamePassword_LosesTheHashWithTheNextJob()
    {
        BackupPassword.EnableEncryption(context.ConfigurationManager, Password);
        var service = CreateService();
        service.SetPassword(Password);
        context.ConfigurationManager.EncryptPassVerifier = "";
        context.ConfigurationManager.EncryptPassMD5 = PasswordHash;
        Write("a.txt", "content of a");

        await StartBackup(service);

        Assert.That(context.ConfigurationManager.EncryptPassMD5, Is.Empty);
        Assert.That(BackupPassword.IsCorrect(context.ConfigurationManager, Password), Is.True);
        AssertHashIsGone();
        await AssertRestoreAsync(Password, "a.txt");
    }

    [Test]
    public async Task SafetyCopy_StaysUsableWithTheSamePassword()
    {
        Write("a.txt", "content of a");
        await BackupAsync();
        await TurnIntoOldReleaseAsync();
        await MigrateAsync();
        var otherCopy = context.DbPath + ".20200101-000000.bak";
        await CreateCopyWithHashAsync(otherCopy, Hash.GetMD5Hash("another password"));
        var before = await File.ReadAllBytesAsync(otherCopy);
        var service = CreateService();
        service.SetPassword(Password);
        await StartBackup(service);

        var copy = Directory.GetFiles(context.RootDir, "*.bak").Single(file => file != otherCopy);
        var factory = new DbClientFactory();
        await factory.InitializeAsync(copy);
        var configuration = new ConfigurationManager(factory);
        await configuration.InitializeAsync();

        Assert.That(configuration.DBVersion, Is.EqualTo("12"));
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.True);
        await new DbMigrationService(factory, configuration).InitializeAsync();
        Assert.That(configuration.DBVersion, Is.EqualTo("13"));
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.True);
        Assert.That(await File.ReadAllBytesAsync(otherCopy), Is.EqualTo(before), "Only this hash can check the other password.");
    }

    [Test]
    public async Task ForgottenSnapshots_AreDeleted()
    {
        var name = Guid.NewGuid().ToString("N");
        var old = Path.Combine(Path.GetTempPath(), $"{name[..8]}.{name[8..11]}.bshdb");
        var recent = Path.Combine(Path.GetTempPath(), $"{name[11..19]}.{name[19..22]}.bshdb");
        await File.WriteAllTextAsync(old, "old");
        await File.WriteAllTextAsync(recent, "recent");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        try
        {
            BackupPassword.EnableEncryption(context.ConfigurationManager, Password);
            var service = CreateService();
            service.SetPassword(Password);
            await StartBackup(service);

            Assert.That(File.Exists(old), Is.False);
            Assert.That(File.Exists(recent), Is.True, "It can belong to a running job.");
        }
        finally
        {
            File.Delete(old);
            File.Delete(recent);
        }
    }

    [Test]
    public async Task ChangedFile_IsNeverRestored([Values] bool truncated)
    {
        Write("a.txt", "content of a");
        await BackupAsync();
        var stored = Directory.GetFiles(backupDir, "*.enc", SearchOption.AllDirectories).Single();
        var content = await File.ReadAllBytesAsync(stored);
        content[^20] ^= 1;
        await File.WriteAllBytesAsync(stored, truncated ? content[..^1] : content);

        var (files, errors) = await RestoreAsync(Password);

        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(files, Is.Empty);
    }

    /// <summary>
    /// The old format has no tamper protection, so a file must not be accepted instead of a protected one.
    /// </summary>
    [Test]
    public async Task FileOfTheOldFormat_DoesNotReplaceAProtectedFile()
    {
        Write("a.txt", "content of a");
        await BackupAsync();
        ReplaceStoredFiles(Password);

        var (files, errors) = await RestoreAsync(Password);

        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(files, Is.Empty);
    }

    /// <summary>
    /// A file can be empty when it is listed and have content when it is copied.
    /// </summary>
    [Test]
    public async Task EmptyFile_IsEncryptedToo()
    {
        Write("empty.txt", "");

        await BackupAsync();

        Assert.That(await FileTypesAsync(), Is.EqualTo(new[] { 8 }));
        Assert.That(Directory.GetFiles(backupDir, "empty.txt*", SearchOption.AllDirectories).Select(Path.GetFileName), Is.EqualTo(new[] { "empty.txt.enc" }));
        await AssertRestoreAsync(Password, "empty.txt");
    }

    [Test]
    public async Task HashInFreeSpace_IsNotUploaded()
    {
        BackupPassword.EnableEncryption(context.ConfigurationManager, Password);
        using (var dbClient = context.DbFactory.CreateDbClient())
        {
            dbClient.KeepConnectionOpen();
            await dbClient.ExecuteNonQueryAsync("PRAGMA secure_delete = OFF");
            await dbClient.ExecuteNonQueryAsync($"CREATE TABLE temporary (value TEXT); INSERT INTO temporary VALUES ('{PasswordHash}')");
            await dbClient.ExecuteNonQueryAsync("DROP TABLE temporary");
            await dbClient.ExecuteNonQueryAsync("PRAGMA wal_checkpoint(TRUNCATE)");
        }

        Assert.That(ReadShared(context.DbPath).AsSpan().IndexOf(Encoding.ASCII.GetBytes(PasswordHash)), Is.Positive, "The test needs a hash in free space.");
        Write("a.txt", "content of a");
        var service = CreateService();
        service.SetPassword(Password);

        await StartBackup(service);

        AssertHashIsGone();
    }

    /// <summary>
    /// A safety copy can have changes in a WAL file. They must survive, also if an earlier cleanup stopped
    /// after it moved the WAL file aside.
    /// </summary>
    [Test]
    public async Task SafetyCopyWithWal_KeepsItsChanges([Values] bool cleanupWasInterrupted)
    {
        var copy = context.DbPath + ".20240101-000000.bak";
        var original = Path.Combine(context.RootDir, "original.bshdb");
        var factory = await TestDatabase.CreateAsync(original);
        using (var dbClient = factory.CreateDbClient())
        {
            dbClient.KeepConnectionOpen();
            await dbClient.ExecuteNonQueryAsync("PRAGMA journal_mode = WAL");
            await dbClient.ExecuteNonQueryAsync("PRAGMA wal_autocheckpoint = 0");
            await dbClient.ExecuteNonQueryAsync(
                $"INSERT OR REPLACE INTO configuration VALUES ('encryptpassmd5', '{PasswordHash}'), ('encrypt', '1'), ('marker', 'kept')");
            await File.WriteAllBytesAsync(copy, ReadShared(original));
            await File.WriteAllBytesAsync(copy + (cleanupWasInterrupted ? ".wal.old" : ".wal"), ReadShared(original + "-wal"));
        }

        DbClientFactory.ClosePool();
        foreach (var file in Directory.GetFiles(context.RootDir, "original.bshdb*"))
        {
            File.Delete(file);
        }

        if (cleanupWasInterrupted)
        {
            await File.WriteAllTextAsync(copy + ".tmp", "not used yet");
        }

        BackupPassword.EnableEncryption(context.ConfigurationManager, Password);
        Write("a.txt", "content of a");
        var service = CreateService();
        service.SetPassword(Password);

        await StartBackup(service);

        AssertHashIsGone();
        Assert.That(Directory.GetFiles(context.RootDir, Path.GetFileName(copy) + "*"), Is.EqualTo(new[] { copy }));
        var copyFactory = new DbClientFactory();
        await copyFactory.InitializeAsync(copy);
        using var copyClient = copyFactory.CreateDbClient();
        Assert.That(copyClient.ExecuteScalar("SELECT confValue FROM configuration WHERE confProperty = 'marker'"), Is.EqualTo("kept"));
        var configuration = new ConfigurationManager(copyFactory);
        await configuration.InitializeAsync();
        Assert.That(BackupPassword.IsCorrect(configuration, Password), Is.True);
    }

    private void Write(string name, string content)
    {
        var path = Path.Combine(sourceDir, name);
        File.WriteAllText(path, content);
        File.SetLastWriteTime(path, now);
    }

    private BackupService CreateService() => new(
        context.ConfigurationManager, context.QueryManager, context.DbFactory, new StorageFactory(context.ConfigurationManager),
        new VssClientMock(), new FileCollectorServiceFactory(), context.VersionQueryRepository, context.BackupMutationRepository);

    private static Task StartBackup(BackupService service) =>
        service.StartBackup("title", "", new JobReportStub(), CancellationToken.None);

    private async Task BackupAsync(int interruptAtFile = 0)
    {
        BackupPassword.EnableEncryption(context.ConfigurationManager, Password);
        now = now.AddMinutes(1);
        using var interruption = new CancellationTokenSource();
        using var job = new BackupJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory, context.QueryManager,
            context.ConfigurationManager, new FileCollectorServiceFactory(), new VssClientMock(), context.VersionQueryRepository,
            context.BackupMutationRepository)
        {
            SourceFolder = sourceDir,
            Title = "",
            Description = "",
            Password = Password,
            Clock = () => now,
            InterruptToken = interruption.Token,
            ProgressDelay = TimeSpan.Zero
        };
        var files = 0;
        job.AddObserver(new JobReportStub { OnReportFileProgress = _ => { if (++files == interruptAtFile) { interruption.Cancel(); } } });
        await job.BackupAsync(interruption.Token);
        Assert.That(job.FileErrorList, Is.Empty);
    }

    /// <summary>
    /// Replaces the stored files and the metadata by what schema 12 wrote.
    /// </summary>
    private async Task TurnIntoOldReleaseAsync(string filePassword = Password)
    {
        ReplaceStoredFiles(filePassword);
        context.ConfigurationManager.EncryptPassVerifier = "";
        context.ConfigurationManager.EncryptPassMD5 = PasswordHash;
        await context.DbFactory.ExecuteNonQueryAsync(
            "DELETE FROM configuration WHERE confProperty = 'encryptpassverifier'; UPDATE fileversiontable SET fileType = 6 WHERE fileType = 8; " +
            $"UPDATE fileversiontable SET fileHash = '{Hash.GetMD5Hash(filePassword)}' WHERE fileStatus = 2");
        context.ConfigurationManager.DBVersion = "12";
        File.Copy(context.DbPath, Path.Combine(backupDir, "backup.bshdb"), overwrite: true);
    }

    private void ReplaceStoredFiles(string filePassword)
    {
        var plain = Path.Combine(context.RootDir, "plain.tmp");
        foreach (var stored in Directory.GetFiles(backupDir, "*.enc", SearchOption.AllDirectories))
        {
            Assert.That(FileEncryption.Decode(stored, plain, Password), Is.True);
            LegacyFormat.Encode(plain, stored, filePassword);
        }

        File.Delete(plain);
    }

    private async Task MigrateAsync(bool interrupted = false)
    {
        var migration = new DbMigrationService(context.DbFactory, context.ConfigurationManager);
        await migration.InitializeAsync();
        if (interrupted)
        {
            // The application stopped before it saved the new version.
            context.ConfigurationManager.DBVersion = "12";
            await migration.InitializeAsync();
        }

        Assert.That(context.ConfigurationManager.DBVersion, Is.EqualTo("13"));
    }

    private async Task CreateCopyWithHashAsync(string path, string hash)
    {
        var factory = await TestDatabase.CreateAsync(path);
        await factory.ExecuteNonQueryAsync($"INSERT OR REPLACE INTO configuration VALUES ('encryptpassmd5', '{hash}')");
        DbClientFactory.ClosePool();
    }

    private async Task<List<int>> FileTypesAsync()
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        var types = await dbClient.ExecuteScalarAsync(
            "SELECT GROUP_CONCAT(fileType) FROM (SELECT fileType FROM fileversiontable ORDER BY fileType)");
        return types.ToString().Split(',').Select(int.Parse).ToList();
    }

    private void AssertNoUnfinishedFileHasTheHash()
    {
        using var dbClient = context.DbFactory.CreateDbClient();
        Assert.That(dbClient.ExecuteScalar($"SELECT COUNT(*) FROM fileversiontable WHERE fileHash = '{PasswordHash}'"), Is.Zero);
    }

    /// <summary>
    /// Searches every byte of the databases, their safety copies, and the backup medium.
    /// </summary>
    private void AssertHashIsGone()
    {
        var hash = Encoding.ASCII.GetBytes(PasswordHash);
        var files = Directory.GetFiles(context.RootDir, "*", SearchOption.AllDirectories);
        Assert.That(files.Select(Path.GetFileName), Does.Contain("backup.bshdb"));
        Assert.That(files.Where(file => ReadShared(file).AsSpan().IndexOf(hash) >= 0).Select(Path.GetFileName), Is.Empty);
    }

    private static byte[] ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[stream.Length];
        stream.ReadExactly(content);
        return content;
    }

    private async Task AssertRestoreAsync(string password, params string[] names)
    {
        var (files, errors) = await RestoreAsync(password);
        Assert.That(errors, Is.Empty);
        Assert.That(files, Is.EquivalentTo(names.ToDictionary(name => name, name => File.ReadAllText(Path.Combine(sourceDir, name)))));
    }

    private async Task<(Dictionary<string, string> Files, List<Exception> Errors)> RestoreAsync(string password)
    {
        var destination = Directory.CreateDirectory(Path.Combine(context.RootDir, "restore-" + Guid.NewGuid().ToString("N"))).FullName;
        using var job = new RestoreJob(new FileSystemStorage(context.ConfigurationManager), context.DbFactory,
            context.QueryManager, context.ConfigurationManager, context.VersionQueryRepository)
        {
            Version = int.Parse((await context.QueryManager.GetLastBackupAsync()).Id),
            File = @"\",
            Destination = destination,
            FileOverwrite = FileOverwrite.Overwrite,
            Password = password
        };
        await job.RestoreAsync(CancellationToken.None);
        var files = Directory.GetFiles(destination, "*", SearchOption.AllDirectories).ToDictionary(Path.GetFileName, File.ReadAllText);
        return (files, job.FileErrorList.Select(error => error.Exception).ToList());
    }
}
