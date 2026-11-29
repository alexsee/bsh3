// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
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

public class FtpStorage : Storage, IStorageProvider
{
    private static readonly ILogger _logger = Log.ForContext<FtpStorage>();

    private readonly int currentStorageVersion;

    private readonly string serverAddress;

    private readonly int serverPort;

    private readonly string userName;

    private readonly string password;

    private readonly string encoding;

    private readonly string folderPath;

    private readonly bool encryption;

    private readonly bool allowUntrustedCertificate;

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
        this.currentStorageVersion = int.TryParse(configurationManager.OldBackupPrevent, out var storageVersion) ? storageVersion : 0;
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
        this.currentStorageVersion = currentStorageVersion;
    }

    public StorageProviderKind Kind => StorageProviderKind.Ftp;

    private static string Combine(string path1, string path2)
    {
        return path1 + @"/" + path2;
    }

    private static string CreateUniqueTempFile(string suffix)
    {
        return Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + suffix);
    }

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not delete temporary file {TemporaryFile}.", path);
        }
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

    private static void ConfigureClientLogger(BaseFtpClient client, ILogger logger)
    {
        var ftpLogger = new SerilogLoggerFactory(logger).CreateLogger("FtpClient");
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
        ConfigureClientLogger(client, _logger);
        Connect(client);

        if (!client.IsConnected)
        {
            return false;
        }

        // check if folder exists
        if (!client.DirectoryExists(GetFtpPath(folderPath)))
        {
            client.Disconnect();
            return false;
        }

        return true;
    }

    public async Task<bool> CheckMedium(bool quickCheck = false)
    {
        try
        {
            var credentials = new NetworkCredential(userName, password);
            var config = CreateConnectionConfig(serverPort, encryption, allowUntrustedCertificate, quickCheck);
            using var client = new AsyncFtpClient(serverAddress, credentials, serverPort, config);
            client.Encoding = GetEncoding(encoding);
            ConfigureClientLogger(client, _logger);
            await ConnectAsync(client);

            if (!client.IsConnected)
            {
                return false;
            }

            // check if folder exists
            if (!await client.DirectoryExists(GetFtpPath(folderPath)))
            {
                _logger.Warning("FTP server does not have the specified folder.");
                return false;
            }

            // check if backup.bshv file exists
            var remoteBackupVersionFile = GetFtpPath(Combine(folderPath, "backup.bshv"));
            var localBackupVersionFile = CreateUniqueTempFile(".bshv");

            if (await client.FileExists(remoteBackupVersionFile))
            {
                try
                {
                    await client.DownloadFile(localBackupVersionFile, remoteBackupVersionFile, FtpLocalExists.Overwrite);

                    var versionId = await File.ReadAllTextAsync(localBackupVersionFile);

                    if (!string.IsNullOrEmpty(versionId)
                        && (!int.TryParse(versionId, out var remoteVersion)
                            || remoteVersion != currentStorageVersion))
                    {
                        _logger.Warning("FTP server contains an inconsistent state. Version file is invalid or differs from the computer's backup version.");
                        throw new DeviceContainsWrongStateException();
                    }
                }
                finally
                {
                    TryDeleteTempFile(localBackupVersionFile);
                }
            }

            return true;
        }
        catch (DeviceContainsWrongStateException)
        {
            throw;
        }
        catch (FtpException ex)
        {
            _logger.Error(ex, "FTP Client Exception");
            return false;
        }
        catch (Exception ex)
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
        // create directory if not exists
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        var result = ftpClient.UploadFile(GetLocalFileName(localFile), remoteFilePath, FtpRemoteExists.Overwrite, true);
        return result == FtpStatus.Success;
    }

    public bool CopyFileToStorageCompressed(string localFile, string remoteFile)
    {
        // create directory if not exists
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".zip"));
        var tmpFile = CreateUniqueTempFile(".zip");

        try
        {
            // create zip file
            using (var zipFile = ZipFile.Open(tmpFile, ZipArchiveMode.Create))
            {
                zipFile.CreateEntryFromFile(GetLocalFileName(localFile), Path.GetFileName(localFile), CompressionLevel.Optimal);
            }

            var result = ftpClient.UploadFile(tmpFile, remoteFilePath, FtpRemoteExists.Overwrite, true);
            return result == FtpStatus.Success;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password)
    {
        // create directory if not exists
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".enc"));

        var tmpFile = CreateUniqueTempFile(".enc");

        try
        {
            // encrypt file
            if (!new Encryption().Encode(GetLocalFileName(localFile), tmpFile, password))
            {
                return false;
            }

            var file = new FileInfo(tmpFile);
            if (file.Length == 0)
            {
                return false;
            }

            var result = ftpClient.UploadFile(tmpFile, remoteFilePath, FtpRemoteExists.Overwrite, true);
            return result == FtpStatus.Success;
        }
        finally
        {
            TryDeleteTempFile(tmpFile);
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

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
        // create instance
        if (ftpClient == null)
        {
            var credentials = new NetworkCredential(userName, password);
            var config = CreateConnectionConfig(serverPort, encryption, allowUntrustedCertificate);
            ftpClient = new FtpClient(serverAddress, credentials, serverPort, config);
            ftpClient.Encoding = GetEncoding(encoding);
            ConfigureClientLogger(ftpClient, _logger);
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

    public bool UploadDatabaseFile(string databaseFile)
    {
        var result = ftpClient.UploadFile(databaseFile, GetFtpPath(Combine(folderPath, "backup.bshdb")));
        return result == FtpStatus.Success;
    }

    public bool CopyFileFromStorage(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));

        // create directory if not exists
        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var result = ftpClient.DownloadFile(GetLocalFileName(localFile), remoteFilePath, FtpLocalExists.Overwrite);
        return result == FtpStatus.Success;
    }

    public bool CopyFileFromStorageCompressed(string localFile, string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".zip"));

        // create directory if not exists
        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var tmpFile = CreateUniqueTempFile(".zip");

        try
        {
            // download zip file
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

        // create directory if not exists
        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var tmpFile = CreateUniqueTempFile(".enc");
        var decryptedFile = CreateUniqueTempFile(".tmp");

        try
        {
            // download encrypted file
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

    public bool DeleteFileFromStorage(string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        ftpClient.DeleteFile(remoteFilePath);

        return true;
    }

    public bool DeleteFileFromStorageCompressed(string remoteFile)
    {
        return DeleteFileFromStorage(remoteFile + ".zip");
    }

    public bool DeleteFileFromStorageEncrypted(string remoteFile)
    {
        return DeleteFileFromStorage(remoteFile + ".enc");
    }

    public bool DeleteDirectory(string remoteDirectory)
    {
        ftpClient.DeleteDirectory(GetFtpPath(Combine(folderPath, remoteDirectory)));
        return true;
    }

    public bool RenameDirectory(string remoteDirectorySource, string remoteDirectoryTarget)
    {
        return ftpClient.MoveDirectory(GetFtpPath(Combine(folderPath, remoteDirectorySource)),
            GetFtpPath(Combine(folderPath, remoteDirectoryTarget)));
    }

    public bool DecryptOnStorage(string remoteFile, string password)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile + ".enc"));
        var remoteFilePathDecrypted = GetFtpPath(Combine(folderPath, remoteFile));

        var temporaryDirectory = Path.Combine(Path.GetTempPath(), "bsh-decrypt-" + Guid.NewGuid().ToString("N"));
        var encryptedTemporaryFile = Path.Combine(temporaryDirectory, "payload.enc");
        var decryptedTemporaryFile = Path.Combine(temporaryDirectory, "payload");

        Directory.CreateDirectory(temporaryDirectory);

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

            result = ftpClient.UploadFile(decryptedTemporaryFile, remoteFilePathDecrypted, FtpRemoteExists.Overwrite);
            if (result != FtpStatus.Success)
            {
                return false;
            }

            ftpClient.DeleteFile(remoteFilePath);
            return true;
        }
        finally
        {
            TryDeleteTemporaryDirectory(temporaryDirectory);
        }
    }

    private static void TryDeleteTemporaryDirectory(string temporaryDirectory)
    {
        try
        {
            Directory.Delete(temporaryDirectory, true);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not delete temporary decryption directory {TemporaryDirectory}.", temporaryDirectory);
        }
    }

    public bool FileExists(string remoteFile)
    {
        var remoteFilePath = GetFtpPath(Combine(folderPath, remoteFile));
        return ftpClient.FileExists(remoteFilePath);
    }

    public bool IsPathTooLong(string path, bool compression, bool encryption)
    {
        return false;
    }

    public long GetFreeSpace()
    {
        return 0L;
    }

    public long GetStoredBackupSize(IReadOnlySet<string> backupDirectories)
    {
        Open();
        var root = GetFtpPath(folderPath);
        if (!ftpClient.DirectoryExists(root))
        {
            throw new DirectoryNotFoundException("The FTP backup folder is unavailable.");
        }

        long total = 0;
        foreach (var directory in ftpClient.GetListing(root))
        {
            if (directory.Type != FtpObjectType.Directory || !backupDirectories.Contains(directory.Name))
            {
                continue;
            }

            foreach (var item in ftpClient.GetListing(directory.FullName, FtpListOption.Recursive | FtpListOption.Size))
            {
                if (item.Type != FtpObjectType.File)
                {
                    continue;
                }

                if (item.Size < 0)
                {
                    throw new IOException($"The FTP server did not report a size for '{item.FullName}'.");
                }

                total = checked(total + item.Size);
            }
        }

        return total;
    }

    public static string GetFtpPath(string path)
    {
        return SanitizerModule.SanitizeSlashes(path);
    }
}
