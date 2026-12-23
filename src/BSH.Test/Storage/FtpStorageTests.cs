// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using FluentFTP;
using FluentFTP.Exceptions;
using NUnit.Framework;

namespace BSH.Test.Storage;

/// <summary>
/// Covers the hardened <see cref="FtpStorage"/> construction and temporary-file
/// handling without requiring a live FTP server.
/// </summary>
public class FtpStorageTests
{
    private string temporaryDirectory;

    [SetUp]
    public void SetUp()
    {
        temporaryDirectory = Path.Combine(Path.GetTempPath(), "bsh-ftp-tests-" + Guid.NewGuid().ToString("N"));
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
    public void DeleteDirectory_WithoutAName_IsRefused([Values("", " ", null)] string name)
    {
        using var storage = new FtpStorage("127.0.0.1", 21, "user", "pass", "/backups", "UTF-8",
            encryption: false, currentStorageVersion: 7);

        Assert.That(() => storage.DeleteDirectory(name), Throws.InstanceOf<ArgumentException>());
    }

    [Test]
    public async Task CheckMediumRejectsPlainFtpWhenTlsIsRequired()
    {
        await using var server = new VersionMarkerFtpServer("7");
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8",
            encryption: true, currentStorageVersion: 7, allowUntrustedCertificate: true);

        Assert.That(await storage.CheckMedium(quickCheck: true), Is.False);
        Assert.That(server.LoggedIn, Is.False);
    }

    [TestCase("gone.txt", false)]
    [TestCase("backup.bshv", true)]
    public async Task DeleteOnlyFailsWhenTheFileIsStillThere(string fileName, bool fails)
    {
        await using var server = new VersionMarkerFtpServer("7") { RejectDelete = true };
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8",
            encryption: false, currentStorageVersion: 7);
        storage.Open();

        if (fails)
        {
            Assert.Throws<FtpCommandException>(() => storage.DeleteFileFromStorage(fileName));
        }
        else
        {
            Assert.DoesNotThrow(() => storage.DeleteFileFromStorage(fileName));
        }

        Assert.That(server.FileChanges, Is.EqualTo(new[] { "DELE /backups/" + fileName }));
    }

    [TestCase("UTF8")]
    [TestCase("UTF-8")]
    public async Task ConnectionAcceptsPersistedUtf8EncodingNames(string encoding)
    {
        await using var server = new VersionMarkerFtpServer("7");

        Assert.That(FtpStorage.CheckConnection(
            "127.0.0.1", server.Port, "user", "pass", "/", encoding, encryption: false), Is.True);
        Assert.That(server.LoggedIn, Is.True);
    }

    [Test]
    public async Task ConnectionTestRequiresConsentToAcceptSelfSignedCertificate()
    {
        using var certificate = CreateServerCertificate();

        await using (var server = new VersionMarkerFtpServer("7", certificate: certificate))
        {
            Assert.Throws<AuthenticationException>(() => FtpStorage.CheckConnection(
                "localhost", server.Port, "user", "pass", "/", "UTF-8", encryption: true));
            Assert.That(server.TlsUpgradeCommand, Is.EqualTo("AUTH TLS"));
            Assert.That(server.LoggedIn, Is.False);
        }

        await using (var server = new VersionMarkerFtpServer("7", certificate: certificate))
        {
            Assert.That(FtpStorage.CheckConnection(
                "localhost", server.Port, "user", "pass", "/", "UTF-8",
                encryption: true, allowUntrustedCertificate: true), Is.True);
            Assert.That(server.TlsUpgradeCommand, Is.EqualTo("AUTH TLS"));
            Assert.That(server.LoggedIn, Is.True);
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ExplicitGreetingTimeoutRetriesWithImplicitTls(bool useAsyncClient)
    {
        using var certificate = CreateServerCertificate();
        await using var server = new VersionMarkerFtpServer([7], certificate: certificate, implicitTls: true);
        var config = new FtpConfig
        {
            EncryptionMode = FtpEncryptionMode.Explicit,
            ValidateAnyCertificate = true,
            ReadTimeout = 1000
        };
        var credentials = new System.Net.NetworkCredential("user", "pass");
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;

        if (useAsyncClient)
        {
            using var client = new AsyncFtpClient("127.0.0.1", credentials, server.Port, config);
            var connect = typeof(FtpStorage).GetMethod("ConnectAsync", flags)!;
            await (Task)connect.Invoke(null, [client])!;
            Assert.That(client.IsEncrypted, Is.True);
        }
        else
        {
            using var client = new FtpClient("127.0.0.1", credentials, server.Port, config);
            var connect = typeof(FtpStorage).GetMethod("Connect", flags)!;
            connect.Invoke(null, [client]);
            Assert.That(client.IsEncrypted, Is.True);
        }

        Assert.That(server.LoggedIn, Is.True);
    }

    private static X509Certificate2 CreateServerCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generatedCertificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        // Schannel needs a server certificate with a non-ephemeral private key.
        return X509CertificateLoader.LoadPkcs12(generatedCertificate.Export(X509ContentType.Pkcs12), password: null);
    }

    [Test]
    public async Task CheckMediumValidatesDownloadedVersionMarker()
    {
        // Exercise the real FTP transport, including controls that prove validation
        // reached the downloaded marker rather than failing during connection setup.
        foreach (var marker in new[] { "7", "", "8", "corrupt", "2147483648" })
        {
            await using var server = new VersionMarkerFtpServer(marker);
            using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
            if (marker is "7" or "")
            {
                Assert.That(await storage.CheckMedium(), Is.True, marker);
            }
            else
            {
                Assert.ThrowsAsync<DeviceContainsWrongStateException>(async () => await storage.CheckMedium(), marker);
            }
            Assert.That(storage.AcceptedVersion, Is.EqualTo(marker == "7" ? 7 : null), marker);
            Assert.That(server.MarkerDownloaded, Is.True, "The check must reach the remote version marker.");
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task EncryptedRestoreReportsInvalidEncryptedData(bool destinationExists)
    {
        await using var server = new VersionMarkerFtpServer("invalid encrypted data");
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();
        var destination = Path.Combine(temporaryDirectory, "restored.txt");
        if (destinationExists)
        {
            await File.WriteAllTextAsync(destination, "original contents");
        }

        var restored = storage.CopyFileFromStorageEncrypted(destination, "file", "password");

        Assert.That(server.MarkerDownloaded, Is.True, "The encrypted payload must reach the decryption step.");
        Assert.That(restored, Is.False);
        if (destinationExists)
        {
            Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo("original contents"));
        }
        else
        {
            Assert.That(File.Exists(destination), Is.False);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task VersionUpdateReportsTransferResult(bool rejectUpload)
    {
        await using var server = new VersionMarkerFtpServer("7", rejectUploads: rejectUpload);
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        if (rejectUpload)
        {
            Assert.Throws<IOException>(() => storage.UpdateStorageVersion(8));
        }
        else
        {
            Assert.DoesNotThrow(() => storage.UpdateStorageVersion(8));
        }
        Assert.That(server.UploadReceived, Is.True, "The version marker must reach the FTP server.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DatabaseUploadReportsTransferResult(bool rejectUpload)
    {
        var databaseFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        await File.WriteAllTextAsync(databaseFile, "database");
        await using var server = new VersionMarkerFtpServer("7", rejectUploads: rejectUpload);
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        if (rejectUpload)
        {
            Assert.Throws<IOException>(() => storage.UploadDatabaseFile(databaseFile));
        }
        else
        {
            Assert.DoesNotThrow(() => storage.UploadDatabaseFile(databaseFile));
        }
        Assert.That(server.UploadReceived, Is.True, "The database must reach the FTP server.");
        Assert.That(server.FileChanges, Is.EqualTo(rejectUpload
            ? new[] { "STOR /backups/backup.bshdb.tmp" }
            : ["STOR /backups/backup.bshdb.tmp", "RNTO /backups/backup.bshdb"]));
    }

    [Test]
    public async Task DatabaseUploadMovesOldDatabaseAsideWhenServerCannotReplaceIt()
    {
        var databaseFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        await File.WriteAllTextAsync(databaseFile, "database");
        await using var server = new VersionMarkerFtpServer([7], remoteFileName: "backup.bshdb") { RejectRename = number => number == 1 };
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        storage.UploadDatabaseFile(databaseFile);

        Assert.That(server.FileChanges, Is.EqualTo(new[]
        {
            "STOR /backups/backup.bshdb.tmp",
            "RNTO /backups/backup.bshdb",
            "DELE /backups/backup.bshdb.old",
            "RNTO /backups/backup.bshdb.old",
            "RNTO /backups/backup.bshdb",
            "DELE /backups/backup.bshdb.old"
        }));
    }

    [Test]
    public async Task DatabaseUploadPutsOldDatabaseBackWhenItCannotBeReplaced()
    {
        var databaseFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        await File.WriteAllTextAsync(databaseFile, "database");
        await using var server = new VersionMarkerFtpServer("7") { RejectRename = number => number is 1 or 3 };
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        Assert.Throws<FluentFTP.Exceptions.FtpCommandException>(() => storage.UploadDatabaseFile(databaseFile));

        Assert.That(server.FileChanges[^2..], Is.EqualTo(new[] { "RNTO /backups/backup.bshdb", "RNTO /backups/backup.bshdb" }));
        Assert.That(server.FileChanges, Has.None.EqualTo("DELE /backups/backup.bshdb"));
    }

    [Test]
    public async Task InterruptedDatabaseUploadAlwaysLeavesACompleteDatabase([Range(1, 6)] int interruptedChange)
    {
        var databaseFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        var files = CreateRemoteFiles(("backup.bshdb", "previous"), ("backup.bshdb.old", "outdated"));

        await File.WriteAllTextAsync(databaseFile, "new");
        await using (var server = CreateServerThatDoesNotReplaceFiles(files, interruptedChange))
        using (var storage = OpenStorage(server))
        {
            Assert.Catch(() => storage.UploadDatabaseFile(databaseFile));
        }

        // Only the last step, deleting the old database, comes after the new one is in place.
        var databaseName = BackupDatabaseFile.FindName(name => files.ContainsKey("/backups/" + name));
        Assert.That(databaseName, Is.Not.Null);
        Assert.That(ReadRemoteFile(files, databaseName), Is.EqualTo(interruptedChange == 6 ? "new" : "previous"));

        await File.WriteAllTextAsync(databaseFile, "newest");
        await using (var server = CreateServerThatDoesNotReplaceFiles(files))
        using (var storage = OpenStorage(server))
        {
            storage.UploadDatabaseFile(databaseFile);
        }

        Assert.That(files.Keys, Is.EqualTo(new[] { "/backups/backup.bshdb" }));
        Assert.That(ReadRemoteFile(files, "backup.bshdb"), Is.EqualTo("newest"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task FailedDatabaseUploadRestoresThePreviousDatabase(bool rejectUpload)
    {
        var databaseFile = Path.Combine(temporaryDirectory, "backup.bshdb");
        await File.WriteAllTextAsync(databaseFile, "new");
        var files = CreateRemoteFiles(("backup.bshdb.old", "previous"), ("backup.bshdb.tmp", "incomplete"));
        var renameSource = "";
        await using var server = new VersionMarkerFtpServer("7", rejectUploads: rejectUpload)
        {
            Files = files,
            Intercept = command =>
            {
                if (command.StartsWith("RNFR", StringComparison.Ordinal))
                {
                    renameSource = command[5..];
                    return files.ContainsKey(renameSource) ? null : "550 File not found";
                }

                // The new database can never be put in place.
                return command.StartsWith("RNTO", StringComparison.Ordinal) && renameSource.EndsWith(".tmp", StringComparison.Ordinal)
                    ? "550 Permission denied"
                    : null;
            }
        };
        using var storage = OpenStorage(server);

        Assert.Catch(() => storage.UploadDatabaseFile(databaseFile));

        Assert.That(storage.FindDatabaseFile(), Is.EqualTo("backup.bshdb"));
        Assert.That(ReadRemoteFile(files, "backup.bshdb"), Is.EqualTo("previous"));
    }

    private static FtpStorage OpenStorage(VersionMarkerFtpServer server)
    {
        var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        // A lost connection must not wait for the normal timeout of one minute.
        var config = GetPrivateField<FtpClient>(storage, "ftpClient").Config;
        config.ConnectTimeout = config.ReadTimeout = 1000;
        config.DataConnectionConnectTimeout = config.DataConnectionReadTimeout = 1000;
        return storage;
    }

    private static ConcurrentDictionary<string, byte[]> CreateRemoteFiles(params (string Name, string Content)[] files)
    {
        var result = new ConcurrentDictionary<string, byte[]>();
        foreach (var (name, content) in files)
        {
            result["/backups/" + name] = Encoding.UTF8.GetBytes(content);
        }

        return result;
    }

    private static string ReadRemoteFile(ConcurrentDictionary<string, byte[]> files, string name)
    {
        return Encoding.UTF8.GetString(files["/backups/" + name]);
    }

    /// <summary>
    /// Loses the connection before the given change (STOR, RNTO or DELE) is carried out.
    /// </summary>
    private static VersionMarkerFtpServer CreateServerThatDoesNotReplaceFiles(
        ConcurrentDictionary<string, byte[]> files, int interruptedChange = 0)
    {
        var changes = 0;
        return new VersionMarkerFtpServer("7")
        {
            Files = files,
            Intercept = command =>
            {
                var argument = command[(command.IndexOf(' ') + 1)..];
                switch (command.Split(' ')[0])
                {
                    case "RNFR":
                        return files.ContainsKey(argument) ? null : "550 File not found";
                    case "STOR" or "RNTO" or "DELE" when ++changes == interruptedChange:
                        return VersionMarkerFtpServer.Disconnect;
                    case "RNTO" when files.ContainsKey(argument):
                        return "553 File exists";
                    default:
                        return null;
                }
            }
        };
    }

    [Test]
    public async Task EncryptedRestoreReplacesDestinationAfterSuccessfulDecryption()
    {
        var source = Path.Combine(temporaryDirectory, "source.txt");
        var encrypted = Path.Combine(temporaryDirectory, "source.enc");
        var destination = Path.Combine(temporaryDirectory, "restored.txt");
        await File.WriteAllTextAsync(source, "restored contents");
        await File.WriteAllTextAsync(destination, "original contents");
        Assert.That(new Encryption().Encode(source, encrypted, "password"), Is.True);
        await using var server = new VersionMarkerFtpServer(await File.ReadAllBytesAsync(encrypted));
        using var storage = new FtpStorage("127.0.0.1", server.Port, "user", "pass", "/backups", "UTF-8", false, 7);
        storage.Open();

        Assert.That(storage.CopyFileFromStorageEncrypted(destination, "file", "password"), Is.True);
        Assert.That(await File.ReadAllTextAsync(destination), Is.EqualTo("restored contents"));
    }

    [Test]
    public void ConstructorFallsBackToDefaultsOnInvalidConfig()
    {
        using var storage = new FtpStorage(new FakeConfigurationManager
        {
            FtpHost = "example.org",
            FtpPort = "not-a-port",
            OldBackupPrevent = "not-a-version"
        });

        Assert.That(GetPrivateField<int>(storage, "serverPort"), Is.EqualTo(21));
        Assert.That(GetPrivateField<object>(storage, "storageVersion").ToString(), Does.Contain("Current = 0,"));
    }

    [Test]
    public void ConstructorHonorsValidConfig()
    {
        using var storage = new FtpStorage(new FakeConfigurationManager
        {
            FtpHost = "example.org",
            FtpPort = "2121",
            OldBackupPrevent = "7"
        });

        Assert.That(GetPrivateField<int>(storage, "serverPort"), Is.EqualTo(2121));
        Assert.That(GetPrivateField<object>(storage, "storageVersion").ToString(), Does.Contain("Current = 7,"));
    }

    [Test]
    public void CreateUniqueTempFileReturnsUniqueNonExistentPaths()
    {
        var first = InvokePrivate<string>("CreateUniqueTempFile", ".zip");
        var second = InvokePrivate<string>("CreateUniqueTempFile", ".zip");

        Assert.That(first, Does.EndWith(".zip"));
        Assert.That(second, Does.EndWith(".zip"));
        Assert.That(first, Is.Not.EqualTo(second));
        Assert.That(File.Exists(first), Is.False);
        Assert.That(File.Exists(second), Is.False);
    }

    [Test]
    public void TryDeleteTempFileRemovesExistingFilesAndIgnoresMissingOnes()
    {
        var existing = Path.Combine(temporaryDirectory, "stale.tmp");
        File.WriteAllText(existing, "stale");

        Assert.DoesNotThrow(() => InvokePrivate<object>("TryDeleteTempFile", Path.Combine(temporaryDirectory, "missing.tmp")));
        Assert.DoesNotThrow(() => InvokePrivate<object>("TryDeleteTempFile", existing));
        Assert.That(File.Exists(existing), Is.False);
    }

    [Test]
    public void TryDeleteTempFileSurvivesLockedFiles()
    {
        var locked = Path.Combine(temporaryDirectory, "locked.tmp");
        File.WriteAllText(locked, "locked");

        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            // deletion fails on Windows (sharing violation); elsewhere it succeeds silently
            Assert.DoesNotThrow(() => InvokePrivate<object>("TryDeleteTempFile", locked));
        }

        TryDeleteBestEffort(locked);
    }

    [Test]
    public void DisposeWithoutOpenDoesNotThrow()
    {
        using var storage = CreateUnopenedStorage();

        Assert.DoesNotThrow(() => storage.Dispose());
    }

    [Test]
    public void CopyOperationsRequireAnOpenConnection()
    {
        var source = Path.Combine(temporaryDirectory, "source.bin");
        File.WriteAllText(source, "content");
        var localTarget = Path.Combine(temporaryDirectory, "target.bin");

        using var storage = CreateUnopenedStorage();

        // ftpClient is only created in Open(); without it every operation fails fast
        // while still cleaning up its unique temporary files via finally.
        Assert.Throws<NullReferenceException>(() => storage.CopyFileToStorageCompressed(source, "remote"));
        Assert.Throws<NullReferenceException>(() => storage.CopyFileToStorageEncrypted(source, "remote", "password"));
        Assert.Throws<NullReferenceException>(() => storage.CopyFileFromStorageCompressed(localTarget, "remote"));
        Assert.Throws<NullReferenceException>(() => storage.CopyFileFromStorageEncrypted(localTarget, "remote", "password"));
    }

    private static FtpStorage CreateUnopenedStorage()
    {
        return new FtpStorage("example.org", 21, "user", "pass", "/backups", "UTF-8", false, 0);
    }

    private static T GetPrivateField<T>(FtpStorage storage, string name)
    {
        var field = typeof(FtpStorage).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.That(field, Is.Not.Null);
        return (T)field.GetValue(storage);
    }

    private static T InvokePrivate<T>(string name, params object[] args)
    {
        var method = typeof(FtpStorage).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        Assert.That(method, Is.Not.Null);
        return (T)method.Invoke(null, args);
    }

    private static void TryDeleteBestEffort(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // ignore; teardown removes the directory
        }
    }

}
