// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test.Storage;

public class FileSystemStorageTests
{
    private string temporaryDirectory;

    [SetUp]
    public void SetUp()
    {
        temporaryDirectory = Path.Combine(Path.GetTempPath(), "bsh-storage-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(temporaryDirectory))
        {
            Directory.Delete(temporaryDirectory, true);
        }
    }

    [Test]
    public void DeleteDirectoryReturnsFalseWhileBackupFileIsLocked()
    {
        const string version = "26-11-2026 12-00-00";
        var directory = Directory.CreateDirectory(Path.Combine(temporaryDirectory, version));
        var path = Path.Combine(directory.FullName, "locked.bin");
        using var storage = CreateStorage();

        using (File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(storage.DeleteDirectory(version), Is.False);
        }

        Assert.That(storage.DeleteDirectory(version), Is.True);
        Assert.That(storage.DeleteDirectory(version), Is.True);
    }

    [Test]
    public void DeleteDirectory_WithoutAName_KeepsTheBackupFolder([Values("", " ", null)] string name)
    {
        using var storage = CreateStorage();

        Assert.That(() => storage.DeleteDirectory(name), Throws.InstanceOf<ArgumentException>());

        Assert.That(Directory.Exists(temporaryDirectory), Is.True);
    }

    [Test]
    public void DecryptOnStorage_WhenDecodeFails_PreservesEncryptedAndExistingPlaintextFiles()
    {
        const string remoteFile = "payload.bin";
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        var plaintextFile = Path.Combine(temporaryDirectory, remoteFile);
        byte[] encryptedContent = [1, 2, 3];

        File.WriteAllBytes(encryptedFile, encryptedContent);
        File.WriteAllText(plaintextFile, "existing plaintext");

        using var storage = CreateStorage();
        var result = storage.DecryptOnStorage(remoteFile, "wrong-password", EncryptionFormat.Legacy, _ => true);

        Assert.That(result, Is.False);
        Assert.That(File.ReadAllBytes(encryptedFile), Is.EqualTo(encryptedContent));
        Assert.That(File.ReadAllText(plaintextFile), Is.EqualTo("existing plaintext"));
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    [Test]
    public void DecryptOnStorage_WhenDecodeSucceeds_ReplacesPlaintextAndKeepsEncryptedFile()
    {
        const string remoteFile = "payload.bin";
        const string password = "password";
        var sourceFile = Path.Combine(temporaryDirectory, "source.bin");
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        var plaintextFile = Path.Combine(temporaryDirectory, remoteFile);

        File.WriteAllText(sourceFile, "decrypted content");
        File.WriteAllText(plaintextFile, "old content");
        LegacyFormat.Encode(sourceFile, encryptedFile, password);

        using var storage = CreateStorage();
        var result = storage.DecryptOnStorage(remoteFile, password, EncryptionFormat.Legacy, _ => true);

        Assert.That(result, Is.True);
        Assert.That(File.Exists(encryptedFile), Is.True);
        Assert.That(File.ReadAllText(plaintextFile), Is.EqualTo("decrypted content"));
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    [Test]
    public void DecryptOnStorage_WhenOnlyPlaintextExists_AcceptsItAsAlreadyDecrypted()
    {
        const string remoteFile = "payload.bin";
        var plaintextFile = Path.Combine(temporaryDirectory, remoteFile);
        File.WriteAllText(plaintextFile, "content");
        using var storage = CreateStorage();

        Assert.That(storage.DecryptOnStorage(remoteFile, "password", EncryptionFormat.Legacy, _ => true), Is.True);
        Assert.That(File.ReadAllText(plaintextFile), Is.EqualTo("content"));
        Assert.That(storage.DecryptOnStorage("missing.bin", "password", EncryptionFormat.Legacy, _ => true), Is.False);
    }

    [Test]
    public void DecryptOnStorage_WhenSizeIsRejected_ChangesNothing()
    {
        const string remoteFile = "payload.bin";
        var sourceFile = Path.Combine(temporaryDirectory, "source.bin");
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        var plaintextFile = Path.Combine(temporaryDirectory, remoteFile);
        File.WriteAllText(sourceFile, "content");
        File.WriteAllText(plaintextFile, "existing");
        LegacyFormat.Encode(sourceFile, encryptedFile, "password");
        using var storage = CreateStorage();
        DecryptedFileSize? reported = null;

        var result = storage.DecryptOnStorage(remoteFile, "password", EncryptionFormat.Legacy, size =>
        {
            reported = size;
            return false;
        });

        Assert.That(result, Is.False);
        Assert.That(reported, Is.EqualTo(new DecryptedFileSize(7, 16)));
        Assert.That(File.Exists(encryptedFile), Is.True);
        Assert.That(File.ReadAllText(plaintextFile), Is.EqualTo("existing"));
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    [Test]
    public void DecryptOnStorage_WhenPlaintextCannotBePublished_PreservesEncryptedFileAndCleansStagingFile()
    {
        const string remoteFile = "payload.bin";
        const string password = "password";
        var sourceFile = Path.Combine(temporaryDirectory, "source.bin");
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        var plaintextPath = Path.Combine(temporaryDirectory, remoteFile);

        File.WriteAllText(sourceFile, "decrypted content");
        LegacyFormat.Encode(sourceFile, encryptedFile, password);
        Directory.CreateDirectory(plaintextPath);

        using var storage = CreateStorage();

        // File.Move onto a directory path fails with IOException on Unix and
        // UnauthorizedAccessException on Windows (ERROR_ACCESS_DENIED).
        Assert.Throws(
            Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>(),
            () => storage.DecryptOnStorage(remoteFile, password, EncryptionFormat.Legacy, _ => true));
        Assert.That(File.Exists(encryptedFile), Is.True);
        Assert.That(Directory.Exists(plaintextPath), Is.True);
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    [TestCase("5", "4", "5", true, TestName = "CheckMedium_AcceptsCurrentVersion")]
    [TestCase("5", "3", "3", true, TestName = "CheckMedium_AcceptsLastWrittenVersionAfterInterruptedUpdate")]
    [TestCase("5", "3", "4", false, TestName = "CheckMedium_RejectsVersionThatWasNeverWritten")]
    [TestCase("5", "4", "6", false, TestName = "CheckMedium_RejectsNewerVersionFromAnotherComputer")]
    [TestCase("5", "", "4", true, TestName = "CheckMedium_AcceptsMediumBlockedByEarlierRelease")]
    [TestCase("5", "", "3", false, TestName = "CheckMedium_RejectsOlderVersionWithoutRecord")]
    [TestCase("5", "", "6", false, TestName = "CheckMedium_RejectsNewerVersionWithoutRecord")]
    public async Task CheckMediumComparesVersionMarker(string current, string lastWritten, string marker, bool accepted)
    {
        await File.WriteAllTextAsync(Path.Combine(temporaryDirectory, "backup.bshv"), marker);
        var configuration = new FakeConfigurationManager
        {
            BackupFolder = temporaryDirectory,
            OldBackupPrevent = current,
            StorageVersionOnMedium = lastWritten
        };
        using var storage = new FileSystemStorage(configuration);

        if (accepted)
        {
            Assert.That(await storage.CheckMedium(), Is.True);
        }
        else
        {
            Assert.ThrowsAsync<DeviceContainsWrongStateException>(async () => await storage.CheckMedium());
        }

        Assert.That(storage.AcceptedVersion, Is.EqualTo(accepted ? int.Parse(marker) : null));
        Assert.That(configuration.StorageVersionOnMedium, Is.EqualTo(lastWritten), "Only a job may record the version.");
    }

    [Test]
    public void UploadDatabaseFile_ReplacesExistingDatabase()
    {
        var databaseFile = Path.Combine(temporaryDirectory, "local.db");
        File.WriteAllText(databaseFile, "new");
        File.WriteAllText(Path.Combine(temporaryDirectory, "backup.bshdb"), "previous content");
        using var storage = CreateStorage();

        storage.UploadDatabaseFile(databaseFile);
        storage.UpdateStorageVersion(8);

        Assert.That(File.ReadAllText(Path.Combine(temporaryDirectory, "backup.bshdb")), Is.EqualTo("new"));
        Assert.That(File.ReadAllText(Path.Combine(temporaryDirectory, "backup.bshv")), Is.EqualTo("8"));
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    [Test]
    public void UploadDatabaseFile_ReplacesExistingDatabaseBelowALongPath()
    {
        var databaseFile = Path.Combine(temporaryDirectory, "local.db");
        File.WriteAllText(databaseFile, "new");
        var backupFolder = Directory.CreateDirectory(
            Path.Combine(temporaryDirectory, new string('a', 130), new string('b', 130))).FullName;
        File.WriteAllText(Path.Combine(backupFolder, "backup.bshdb"), "previous content");
        using var storage = new FileSystemStorage(new FakeConfigurationManager { BackupFolder = backupFolder });

        storage.UploadDatabaseFile(databaseFile);

        Assert.That(File.ReadAllText(Path.Combine(backupFolder, "backup.bshdb")), Is.EqualTo("new"));
    }

    [TestCase("backup.bshdb", "backup.bshdb", "backup.bshdb.old", "backup.bshdb.tmp")]
    [TestCase("backup.bshdb.old", "backup.bshdb.old", "backup.bshdb.tmp")]
    [TestCase(null, "backup.bshdb.tmp")]
    public void FindDatabaseFile_UsesThePreviousDatabaseOnlyWhenTheCurrentOneIsMissing(string expected, params string[] files)
    {
        foreach (var file in files)
        {
            File.WriteAllText(Path.Combine(temporaryDirectory, file), "database");
        }

        using var storage = CreateStorage();

        Assert.That(storage.FindDatabaseFile(), Is.EqualTo(expected));
        Assert.That(BackupDatabaseFile.FindInFolder(temporaryDirectory),
            Is.EqualTo(expected == null ? null : Path.Combine(temporaryDirectory, expected)));
    }

    [Test]
    public void UploadDatabaseFile_WhenCopyFails_KeepsExistingDatabase()
    {
        var existingFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        File.WriteAllText(existingFile, "previous content");
        using var storage = CreateStorage();

        Assert.Throws<FileNotFoundException>(() => storage.UploadDatabaseFile(Path.Combine(temporaryDirectory, "missing.db")));

        Assert.That(File.ReadAllText(existingFile), Is.EqualTo("previous content"));
        Assert.That(Directory.EnumerateFiles(temporaryDirectory, "*.tmp"), Is.Empty);
    }

    private FileSystemStorage CreateStorage()
    {
        return new FileSystemStorage(new FakeConfigurationManager
        {
            BackupFolder = temporaryDirectory,
            OldBackupPrevent = "1"
        });
    }

    [Test]
    public void CopyFileFromStorageCompressedReturnsFalseWhenEntryIsMissing()
    {
        const string remoteFile = "payload.bin";
        using (var zipFile = ZipFile.Open(Path.Combine(temporaryDirectory, remoteFile + ".zip"), ZipArchiveMode.Create))
        {
            var entry = zipFile.CreateEntry("other.bin");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("other content");
        }

        using var storage = CreateStorage();
        var localFile = Path.Combine(temporaryDirectory, "restored", remoteFile);

        Assert.That(storage.CopyFileFromStorageCompressed(localFile, remoteFile), Is.False);
    }

    [Test]
    public void CopyFromStorageByType_WhenPasswordIsWrong_ThrowsAndLeavesNoRestoredFile()
    {
        const string remoteFile = "payload.bin";
        const string password = "password";
        const string content = "secret content that spans more than one AES block of sixteen bytes.";
        var encryptedFile = WriteEncryptedPayload(remoteFile, password, content);
        var encryptedContent = File.ReadAllBytes(encryptedFile);
        var localFile = Path.Combine(temporaryDirectory, "restored", remoteFile);

        using var storage = CreateStorage();

        Assert.That(storage.CopyFileFromStorageEncrypted(localFile, remoteFile, "wrong-password", EncryptionFormat.Legacy), Is.False);
        AssertNoRestoredFile(localFile);

        var exception = Assert.Throws<IOException>(() =>
            StoragePath.CopyFromStorageByType(storage, FileTypeKind.Encrypted, localFile, remoteFile, "wrong-password"));

        Assert.That(exception.Message, Does.Contain(remoteFile).And.Contain(localFile));
        AssertNoRestoredFile(localFile);
        Assert.That(File.ReadAllBytes(encryptedFile), Is.EqualTo(encryptedContent));
    }

    [Test]
    public void CopyFromStorageByType_WhenPayloadIsCorrupt_ThrowsAndLeavesNoRestoredFile()
    {
        const string remoteFile = "payload.bin";
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        var localFile = Path.Combine(temporaryDirectory, "restored", remoteFile);
        byte[] corruptPayload = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
        File.WriteAllBytes(encryptedFile, corruptPayload);

        using var storage = CreateStorage();

        Assert.That(storage.CopyFileFromStorageEncrypted(localFile, remoteFile, "password", EncryptionFormat.Legacy), Is.False);
        AssertNoRestoredFile(localFile);

        Assert.Throws<IOException>(() =>
            StoragePath.CopyFromStorageByType(storage, FileTypeKind.Encrypted, localFile, remoteFile, "password"));

        AssertNoRestoredFile(localFile);
        Assert.That(File.ReadAllBytes(encryptedFile), Is.EqualTo(corruptPayload));
    }

    [Test]
    public void CopyFromStorageByType_WhenPasswordIsWrongAndDestinationExists_ThrowsAndDoesNotLeaveGarbage()
    {
        const string remoteFile = "payload.bin";
        const string password = "password";
        const string previous = "previous contents";
        WriteEncryptedPayload(remoteFile, password, "secret content that spans more than one AES block of sixteen bytes.");
        var localFile = Path.Combine(temporaryDirectory, "restored", remoteFile);
        Directory.CreateDirectory(Path.GetDirectoryName(localFile));
        File.WriteAllText(localFile, previous);

        using var storage = CreateStorage();

        Assert.Throws<IOException>(() =>
            StoragePath.CopyFromStorageByType(storage, FileTypeKind.Encrypted, localFile, remoteFile, "wrong-password"));

        if (File.Exists(localFile))
        {
            Assert.That(File.ReadAllText(localFile), Is.EqualTo(previous));
        }

        foreach (var entry in Directory.EnumerateFiles(Path.GetDirectoryName(localFile)))
        {
            Assert.That(entry, Is.EqualTo(localFile));
        }
    }

    [Test]
    public void CopyFileFromStorageEncrypted_WhenPasswordMatches_RestoresPlaintext()
    {
        const string remoteFile = "payload.bin";
        const string password = "password";
        const string content = "secret content that spans more than one AES block of sixteen bytes.";
        var localFile = Path.Combine(temporaryDirectory, "restored", remoteFile);
        WriteEncryptedPayload(remoteFile, password, content);

        using var storage = CreateStorage();

        Assert.That(storage.CopyFileFromStorageEncrypted(localFile, remoteFile, password, EncryptionFormat.Legacy), Is.True);
        Assert.That(File.ReadAllText(localFile), Is.EqualTo(content));

        StoragePath.CopyFromStorageByType(storage, FileTypeKind.Encrypted, localFile, remoteFile, password);
        Assert.That(File.ReadAllText(localFile), Is.EqualTo(content));
    }

    private string WriteEncryptedPayload(string remoteFile, string password, string content)
    {
        var sourceFile = Path.Combine(temporaryDirectory, "source.bin");
        var encryptedFile = Path.Combine(temporaryDirectory, remoteFile + ".enc");
        File.WriteAllText(sourceFile, content);
        LegacyFormat.Encode(sourceFile, encryptedFile, password);
        return encryptedFile;
    }

    private static void AssertNoRestoredFile(string localFile)
    {
        Assert.That(File.Exists(localFile), Is.False);
        var restoreDirectory = Path.GetDirectoryName(localFile);
        if (Directory.Exists(restoreDirectory))
        {
            Assert.That(Directory.EnumerateFileSystemEntries(restoreDirectory), Is.Empty);
        }
    }
}
