// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Properties;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;
using FluentFTP;
using FluentFTP.Client.BaseClient;
using FluentFTP.Exceptions;
using FluentFTP.Helpers;
using FluentFTP.Logging;
using Serilog;
using Serilog.Extensions.Logging;

namespace Brightbits.BSH.Engine.Storage;

public sealed class FtpStorage : Storage, IStorageProvider
{
    private static readonly ILogger _logger = Log.ForContext<FtpStorage>();

    private readonly StorageVersion storageVersion;

    private readonly string serverAddress;

    private readonly int serverPort;

    private readonly string userName;

    private readonly string password;

    private readonly string encoding;

    private readonly string folderPath;

    private readonly bool encryption;

    private readonly bool allowUntrustedCertificate;

    private readonly HashSet<string> knownDirectories = new(StringComparer.Ordinal);

    private FtpClient ftpClient;

    public FtpStorage(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        this.serverAddress = configurationManager.FtpHost;
        this.serverPort = int.TryParse(configurationManager.FtpPort, out var parsedPort) ? parsedPort : 21;
        this.userName = configurationManager.FtpUser;
        this.password = configurationManager.FtpPass;
        this.folderPath = configurationManager.FtpFolder;
        this.encoding = configurationManager.FtpCoding;
        this.encryption = configurationManager.FtpEncryptionMode == "3";
        this.allowUntrustedCertificate = configurationManager.FtpAllowUntrustedCertificate;
        this.storageVersion = StorageVersion.FromConfiguration(configurationManager);
    }

    public FtpStorage(
        string serverAddress, int serverPort, string userName, string password, string folderPath, string encoding,
        bool encryption, int currentStorageVersion, bool allowUntrustedCertificate = false)
    {
        this.serverAddress = serverAddress;
        this.serverPort = serverPort;
        this.userName = userName;
        this.password = password;
        this.folderPath = folderPath;
        this.encoding = encoding;
        this.encryption = encryption;
        this.allowUntrustedCertificate = allowUntrustedCertificate;
        this.storageVersion = new StorageVersion(currentStorageVersion, null);
    }

    public StorageProviderKind Kind => StorageProviderKind.Ftp;

    public int? AcceptedVersion { get; private set; }

    private static string Combine(string path1, string path2)
    {
        return path1 + @"/" + path2;
    }

    private static string CreateUniqueTempFile(string suffix)
    {
        return Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + suffix);
    }

    private static Encoding GetEncoding(string encoding)
    {
        return string.Equals(encoding, "UTF-8", StringComparison.OrdinalIgnoreCase)
            || string.Equals(encoding, "UTF8", StringComparison.OrdinalIgnoreCase)
            ? new UTF8Encoding(false)
            : Encoding.GetEncoding(encoding);
    }

    private static FtpConfig CreateConnectionConfig(int port, bool encryption, bool allowUntrustedCertificate, bool quickCheck = false)
    {
        var timeout = quickCheck ? 15000 : 60000;
        var encryptionMode = FtpEncryptionMode.None;
        if (encryption)
        {
            encryptionMode = port == 990 ? FtpEncryptionMode.Implicit : FtpEncryptionMode.Explicit;
        }

        return new FtpConfig
        {
            ConnectTimeout = timeout,
            ReadTimeout = timeout,
            DataConnectionConnectTimeout = timeout,
            DataConnectionReadTimeout = timeout,
            RetryAttempts = 1,
            EncryptionMode = encryptionMode,
            ValidateAnyCertificate = encryption && allowUntrustedCertificate
        };
    }

    private static void ConfigureClientLogger(BaseFtpClient client)
    {
        var ftpLogger = new SerilogLoggerFactory(_logger).CreateLogger("FtpClient");
        client.Logger = new FtpLogAdapter(ftpLogger);
        client.Config.LogHost = false;
        client.Config.LogDurations = false;
    }

    private static bool ShouldTryImplicitTls(BaseFtpClient client, Exception exception)
    {
        // An implicit FTPS server waits for the TLS ClientHello before sending its greeting.
        return client.Port is not (21 or 990)
            && client.Config.EncryptionMode == FtpEncryptionMode.Explicit
            && !client.IsEncrypted
            && exception is TimeoutException
                or IOException { InnerException: SocketException { SocketErrorCode: SocketError.TimedOut } };
    }

    private static void Connect(FtpClient client)
    {
        try
        {
            client.Connect();
        }
        catch (Exception ex) when (ShouldTryImplicitTls(client, ex))
        {
            client.Config.EncryptionMode = FtpEncryptionMode.Implicit;
            client.Connect();
        }
    }

    private static async Task ConnectAsync(AsyncFtpClient client)
    {
        try
        {
            await client.Connect();
        }
        catch (Exception ex) when (ShouldTryImplicitTls(client, ex))
        {
            client.Config.EncryptionMode = FtpEncryptionMode.Implicit;
            await client.Connect();
        }
    }

    public static bool CheckConnection(
        string host, int port, string userName, string password, string folderPath, string encoding,
        bool encryption, bool allowUntrustedCertificate = false)
    {
        var credentials = new NetworkCredential(userName, password);
        var config = CreateConnectionConfig(port, encryption, allowUntrustedCertificate);
        using var client = new FtpClient(host, credentials, port, config);
        client.Encoding = GetEncoding(encoding);
        ConfigureClientLogger(client);
        Connect(client);

        if (!client.IsConnected)
        {
            return false;
        }

        if (!client.DirectoryExists(GetFtpPath(folderPath)))
        {
            client.Disconnect();
            return false;
        }

        return true;
    }

    public async Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true)
    {
        AcceptedVersion = null;

        try
        {
            var credentials = new NetworkCredential(userName, password);
            var config = CreateConnectionConfig(serverPort, encryption, allowUntrustedCertificate, quickCheck);
            using var client = new AsyncFtpClient(serverAddress, credentials, serverPort, config);
            client.Encoding = GetEncoding(encoding);
            ConfigureClientLogger(client);
            await ConnectAsync(client);

            if (!client.IsConnected)
            {
                return false;
            }

            if (!await client.DirectoryExists(GetFtpPath(folderPath)))
            {
                _logger.Warning("FTP server does not have the specified folder.");
                return false;
            }

            var remoteBackupVersionFile = GetFtpPath(Combine(folderPath, "backup.bshv"));
            var localBackupVersionFile = CreateUniqueTempFile(".bshv");

            if (await client.FileExists(remoteBackupVersionFile))
            {
                try
                {
                    await client.DownloadFile(localBackupVersionFile, remoteBackupVersionFile, FtpLocalExists.Overwrite);

                    var versionId = await File.ReadAllTextAsync(localBackupVersionFile);

                    if (!string.IsNullOrEmpty(versionId))
                    {
                        if (!int.TryParse(versionId, out var remoteVersion) || !storageVersion.Accepts(remoteVersion))
                        {
                            _logger.Warning("FTP server contains an inconsistent state. Version file is invalid or differs from the computer's backup version.");
                            throw new DeviceContainsWrongStateException();
                        }

                        AcceptedVersion = remoteVersion;
                    }
                }
                finally
                {
                    TryDeleteTempFile(localBackupVersionFile);
                }
            }

            return true;
        }
        catch (Exception ex) when (ex is not DeviceContainsWrongStateException)
        {
            _logger.Error(ex, "Exception during connecting to ftp server");
            return false;
        }
    }

    public bool CanWriteToStorage()
    {
        if (this.ftpClient != null)
        {
            return this.ftpClient.IsConnected;
        }

        return false;
    }

    public bool CopyFileToStorage(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        var result = UploadToBackup(GetLocalFileName(localFile), remoteFilePath);
        return result == FtpStatus.Success;
    }

    public bool CopyFileToStorageCompressed(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".zip"));
        var tmpFile = CreateUniqueTempFile(".zip");

        try
        {
            using (var zipFile = ZipFile.Open(tmpFile, ZipArchiveMode.Create))
            {
                zipFile.CreateEntryFromFile(GetLocalFileName(localFile), Path.GetFileName(localFile), CompressionLevel.Optimal);
            }

            var result = UploadToBackup(tmpFile, remoteFilePath);
            return result == FtpStatus.Success;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".enc"));

        var tmpFile = CreateUniqueTempFile(".enc");

        try
        {
            if (!new Encryption().Encode(GetLocalFileName(localFile), tmpFile, password))
            {
                return false;
            }

            var file = new FileInfo(tmpFile);
            if (file.Length == 0)
            {
                return false;
            }

            var result = UploadToBackup(tmpFile, remoteFilePath);
            return result == FtpStatus.Success;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    /// <summary>
    /// Uploads a file and creates its directory when needed. FluentFTP checks the directory with two
    /// extra commands per file, so this is skipped after a successful upload into the same directory.
    /// </summary>
    private FtpStatus UploadToBackup(string localFile, string remoteFilePath)
    {
        // Only a successful upload makes the directory known (again).
        var directory = remoteFilePath.GetFtpDirectoryName();
        var isKnown = knownDirectories.Remove(directory);

        FtpStatus result;
        try
        {
            result = ftpClient.UploadFile(localFile, remoteFilePath, FtpRemoteExists.Overwrite, createRemoteDir: !isKnown);
        }
        catch (FtpException ex) when (isKnown && ex.InnerException is FtpCommandException)
        {
            _logger.Debug(ex, "Could not upload {RemoteFile}; trying again after checking its directory.", remoteFilePath);
            result = ftpClient.UploadFile(localFile, remoteFilePath, FtpRemoteExists.Overwrite, createRemoteDir: true);
        }

        if (result == FtpStatus.Success)
        {
            knownDirectories.Add(directory);
        }

        return result;
    }

    public void Dispose()
    {
        knownDirectories.Clear();

        if (ftpClient != null)
        {
            if (ftpClient.IsConnected)
            {
                ftpClient.Disconnect();
            }

            ftpClient.Dispose();
            ftpClient = null;
        }
    }

    public void Open()
    {
        knownDirectories.Clear();

        if (ftpClient == null)
        {
            var credentials = new NetworkCredential(userName, password);
            var config = CreateConnectionConfig(serverPort, encryption, allowUntrustedCertificate);
            ftpClient = new FtpClient(serverAddress, credentials, serverPort, config);
            ftpClient.Encoding = GetEncoding(encoding);
            ConfigureClientLogger(ftpClient);
        }

        Connect(ftpClient);
    }

    public void UpdateStorageVersion(int versionId)
    {
        var tmpFile = CreateUniqueTempFile(".bshv");

        try
        {
            File.WriteAllText(tmpFile, versionId.ToString());

            var result = ftpClient.UploadFile(tmpFile, GetFtpPath(Combine(folderPath, "backup.bshv")), FtpRemoteExists.Overwrite);
            if (result != FtpStatus.Success)
            {
                throw new IOException("The backup version file could not be uploaded to the FTP server.");
            }
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    public string FindDatabaseFile()
    {
        return BackupDatabaseFile.FindName(FileExists);
    }

    public void UploadDatabaseFile(string databaseFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, BackupDatabaseFile.Name));
        var previousRemoteFilePath = GetFtpPath(Combine(folderPath, BackupDatabaseFile.PreviousName));
        var temporaryRemoteFilePath = remoteFilePath + ".tmp";

        if (FindDatabaseFile() == BackupDatabaseFile.PreviousName)
        {
            _logger.Warning("The last update of the database on the FTP server was interrupted; restoring the previous database.");
            ftpClient.Rename(previousRemoteFilePath, remoteFilePath);
        }

        // Upload next to the existing database, so an interrupted transfer leaves it intact.
        var result = ftpClient.UploadFile(databaseFile, temporaryRemoteFilePath, FtpRemoteExists.Overwrite);
        if (result != FtpStatus.Success)
        {
            throw new IOException("The database file could not be uploaded to the FTP server.");
        }

        try
        {
            // Most servers replace the existing file in one step.
            ftpClient.Rename(temporaryRemoteFilePath, remoteFilePath);
        }
        catch (FtpCommandException ex)
        {
            _logger.Information(ex, "The FTP server does not replace files on rename; moving the old database aside first.");
            ReplaceRemoteFileInSteps(temporaryRemoteFilePath, remoteFilePath, previousRemoteFilePath);
        }
    }

    private void ReplaceRemoteFileInSteps(string newFilePath, string remoteFilePath, string previousFilePath)
    {
        // Without the current file, the previous one is the only complete copy.
        if (ftpClient.FileExists(remoteFilePath))
        {
            TryDeleteRemoteFile(previousFilePath);
        }

        ftpClient.Rename(remoteFilePath, previousFilePath);

        try
        {
            ftpClient.Rename(newFilePath, remoteFilePath);
        }
        catch
        {
            ftpClient.Rename(previousFilePath, remoteFilePath);
            throw;
        }

        TryDeleteRemoteFile(previousFilePath);
    }

    private void TryDeleteRemoteFile(string remoteFilePath)
    {
        try
        {
            ftpClient.DeleteFile(remoteFilePath);
        }
        catch (FtpException ex)
        {
            _logger.Debug(ex, "Could not delete {RemoteFile} on the FTP server.", remoteFilePath);
        }
    }

    public bool CopyFileFromStorage(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var result = ftpClient.DownloadFile(GetLocalFileName(localFile), remoteFilePath, FtpLocalExists.Overwrite);
        return result == FtpStatus.Success;
    }

    public bool CopyFileFromStorageCompressed(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".zip"));

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var tmpFile = CreateUniqueTempFile(".zip");

        try
        {
            var result = ftpClient.DownloadFile(tmpFile, remoteFilePath, FtpLocalExists.Overwrite);

            if (result != FtpStatus.Success)
            {
                return false;
            }

            using (var zipFile = ZipFile.OpenRead(tmpFile))
            {
                var entry = zipFile.GetEntry(Path.GetFileName(localFile));
                if (entry == null)
                {
                    _logger.Warning("Zip archive {Archive} does not contain entry {Entry}.", tmpFile, Path.GetFileName(localFile));
                    return false;
                }

                entry.ExtractToFile(GetLocalFileName(localFile), true);
            }

            return true;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    public bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".enc"));

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var tmpFile = CreateUniqueTempFile(".enc");
        var decryptedFile = CreateUniqueTempFile(".tmp");

        try
        {
            var result = ftpClient.DownloadFile(tmpFile, remoteFilePath, FtpLocalExists.Overwrite);

            if (result != FtpStatus.Success)
            {
                return false;
            }

            if (!new Encryption().Decode(tmpFile, decryptedFile, password))
            {
                return false;
            }

            File.Copy(decryptedFile, GetLocalFileName(localFile), true);
            return true;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
            TryDeleteTempFile(decryptedFile);
        }
    }

    public void DeleteFileFromStorage(string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        try
        {
            ftpClient.DeleteFile(remoteFilePath);
        }
        catch (FtpCommandException ex) when (!FileExists(remoteFile))
        {
            // An interrupted deletion can be repeated, like on a local medium.
            _logger.Warning(ex, "File {RemoteFile} was already deleted from the FTP server.", remoteFilePath);
        }
    }

    public void DeleteFileFromStorageCompressed(string remoteFile)
    {
        DeleteFileFromStorage(remoteFile + ".zip");
    }

    public void DeleteFileFromStorageEncrypted(string remoteFile)
    {
        DeleteFileFromStorage(remoteFile + ".enc");
    }

    public long? GetFileSize(string remoteFile)
    {
        var size = ftpClient.GetFileSize(GetFtpPath(Combine(folderPath, remoteFile)), -1);
        return size >= 0 ? size : null;
    }

    public void FlushToDisk(string remoteFile)
    {
        // FTP has no command for this.
    }

    public bool DeleteDirectory(string remoteDirectory)
    {
        // An empty name would delete the whole backup folder.
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteDirectory);
        knownDirectories.Clear();

        var remotePath = GetFtpPath(Combine(folderPath, remoteDirectory));
        if (ftpClient.DirectoryExists(remotePath))
        {
            ftpClient.DeleteDirectory(remotePath);
        }

        return true;
    }

    public bool DecryptOnStorage(string remoteFile, string password, Func<DecryptedFileSize, bool> verify)
    {
        ArgumentNullException.ThrowIfNull(verify);

        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".enc"));
        var remoteFilePathDecrypted = GetFtpPath(Combine(folderPath, remoteFile));

        if (!ftpClient.FileExists(remoteFilePath) && ftpClient.FileExists(remoteFilePathDecrypted))
        {
            _logger.Information("File {File} was already decrypted by an earlier run.", remoteFilePathDecrypted);
            return verify(new DecryptedFileSize(MeasureFile(remoteFile), null));
        }

        var encryptedTemporaryFile = CreateUniqueTempFile(".enc");
        var decryptedTemporaryFile = CreateUniqueTempFile(".tmp");

        try
        {
            var result = ftpClient.DownloadFile(encryptedTemporaryFile, remoteFilePath, FtpLocalExists.Overwrite);
            if (result != FtpStatus.Success)
            {
                return false;
            }

            var crypto = new Encryption();
            if (!crypto.Decode(encryptedTemporaryFile, decryptedTemporaryFile, password))
            {
                return false;
            }

            var decryptedSize = new FileInfo(decryptedTemporaryFile).Length;
            if (!verify(new DecryptedFileSize(decryptedSize, new FileInfo(encryptedTemporaryFile).Length)))
            {
                return false;
            }

            result = ftpClient.UploadFile(decryptedTemporaryFile, remoteFilePathDecrypted, FtpRemoteExists.Overwrite);
            if (result != FtpStatus.Success)
            {
                return false;
            }

            if (MeasureFile(remoteFile) != decryptedSize)
            {
                TryDeleteRemoteFile(remoteFilePathDecrypted);
                throw new IOException(Resources.ERROR_DECRYPTED_SIZE_MISMATCH);
            }

            return true;
        }
        finally
        {
            TryDeleteTempFile(encryptedTemporaryFile);
            TryDeleteTempFile(decryptedTemporaryFile);
        }
    }

    /// <summary>
    /// Returns the size of an existing file. Downloads the file if the server does not report sizes.
    /// </summary>
    private long MeasureFile(string remoteFile)
    {
        if (GetFileSize(remoteFile) is { } size)
        {
            return size;
        }

        var temporaryFile = CreateUniqueTempFile(".tmp");
        try
        {
            var result = ftpClient.DownloadFile(temporaryFile, GetFtpPath(Combine(folderPath, remoteFile)), FtpLocalExists.Overwrite);
            return result == FtpStatus.Success
                ? new FileInfo(temporaryFile).Length
                : throw new IOException($"The size of '{remoteFile}' could not be checked on the FTP server.");
        }
        finally
        {
            TryDeleteTempFile(temporaryFile);
        }
    }

    public bool FileExists(string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        if (ftpClient.FileExists(remoteFilePath))
        {
            return true;
        }

        // The server can be reachable although the disk with the backups is not.
        return ftpClient.DirectoryExists(GetFtpPath(folderPath))
            ? false
            : throw new DirectoryNotFoundException($"Backup folder '{folderPath}' is not available on the FTP server.");
    }

    public bool IsPathTooLong(string path, bool compression, bool encryption)
    {
        return false;
    }

    public long GetFreeSpace()
    {
        return 0L;
    }

    public bool ContainsBackups()
    {
        return FindDatabaseFile() != null
            || (FileExists("backup.bshv")
                && ftpClient.GetListing(GetFtpPath(folderPath))
                    .Any(entry => entry.Type == FtpObjectType.Directory && StoragePath.IsVersionFolder(entry.Name)));
    }

    public static string GetFtpPath(string path)
    {
        return SanitizerModule.SanitizeSlashes(path);
    }
}
