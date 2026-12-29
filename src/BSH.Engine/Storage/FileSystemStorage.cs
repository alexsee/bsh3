// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Storage;

public sealed class FileSystemStorage : Storage, IStorageProvider
{
    private static readonly ILogger _logger = Log.ForContext<FileSystemStorage>();

    private readonly IConfigurationManager configurationManager;

    private string backupFolder;

    private readonly string volumeSerialNumber;

    private readonly StorageVersion storageVersion;

    private readonly string networkUserName;

    private readonly string networkPassword;

    private NetworkConnection networkConnection;

    public FileSystemStorage(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        this.configurationManager = configurationManager;
        this.backupFolder = configurationManager.BackupFolder;
        this.volumeSerialNumber = configurationManager.MediaVolumeSerial;
        this.storageVersion = StorageVersion.FromConfiguration(configurationManager);
        this.networkUserName = configurationManager.UNCUsername;
        this.networkPassword = configurationManager.UNCPassword;
    }

    public StorageProviderKind Kind => StorageProviderKind.LocalFileSystem;

    public int? AcceptedVersion { get; private set; }

    public async Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true)
    {
        AcceptedVersion = null;

        try
        {
            using var networkConn = new NetworkConnection(backupFolder, networkUserName, networkPassword);

            if (Directory.Exists(backupFolder))
            {
                return await CheckExistingMediumAsync(requireWriteAccess);
            }

            return await TryFindMovedMediumAsync(requireWriteAccess);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private async Task<bool> CheckExistingMediumAsync(bool requireWriteAccess)
    {
        if (requireWriteAccess && !CanWriteToStorage(backupFolder))
        {
            return false;
        }

        // UNC paths have no meaningful drive-letter volume serial; [..3] would be wrong (e.g. "\\s").
        var serialRoot = MediaTargetApplier.GetVolumeSerialRoot(backupFolder);
        if (serialRoot is not null)
        {
            var volumeSerial = Win32Stuff.GetVolumeSerial(serialRoot);
            StoreSerialNumberIfMissing(volumeSerial);

            if (HasSerialMismatch(volumeSerial))
            {
                _logger.Information("Storage device serial number is not equal to the stored id. We are not sure if that is the same device.");
                return false;
            }
        }

        return await IsValidStorage();
    }

    private async Task<bool> TryFindMovedMediumAsync(bool requireWriteAccess)
    {
        _logger.Information("Medium directory {DirectoryName} not found; searching for device with corresponding serial number.", backupFolder);

        if (string.IsNullOrEmpty(volumeSerialNumber))
        {
            return false;
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!IsCandidateBackupDrive(drive))
            {
                continue;
            }

            if (await TrySwitchBackupFolderToDriveAsync(drive, requireWriteAccess))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCandidateBackupDrive(DriveInfo drive)
    {
        return drive.DriveType == DriveType.Fixed || drive.DriveType == DriveType.Removable;
    }

    private async Task<bool> TrySwitchBackupFolderToDriveAsync(DriveInfo drive, bool requireWriteAccess)
    {
        try
        {
            var volumeSerial = Win32Stuff.GetVolumeSerial(drive.RootDirectory.FullName[..3]);
            if (string.IsNullOrEmpty(volumeSerial) || volumeSerial != volumeSerialNumber)
            {
                return false;
            }

            _logger.Information("Drive letter updated with the serial number {VolumeSerialNumber} at {DriveLetter}.",
                volumeSerialNumber, drive.RootDirectory.FullName);

            var newBackupFolder = drive.RootDirectory.FullName[..1] + configurationManager.BackupFolder[1..];
            if (!Directory.Exists(newBackupFolder) || (requireWriteAccess && !CanWriteToStorage(newBackupFolder)))
            {
                return false;
            }

            configurationManager.BackupFolder = newBackupFolder;
            backupFolder = newBackupFolder;
            return await IsValidStorage();
        }
        catch (Exception ex) when (ex is not DeviceContainsWrongStateException)
        {
            _logger.Warning(ex, "Could not access drive {DriveLetter} while searching for the backup device.", drive.Name);
            return false;
        }
    }

    private void StoreSerialNumberIfMissing(string volumeSerial)
    {
        if (string.IsNullOrEmpty(volumeSerialNumber) && volumeSerial != null)
        {
            configurationManager.MediaVolumeSerial = volumeSerial;
        }
    }

    private bool HasSerialMismatch(string volumeSerial)
    {
        return !string.IsNullOrEmpty(volumeSerial) &&
               !string.IsNullOrEmpty(volumeSerialNumber) &&
               volumeSerial != volumeSerialNumber;
    }

    public bool CanWriteToStorage()
    {
        return CanWriteToStorage(backupFolder);
    }

    private static bool CanWriteToStorage(string folder)
    {
        try
        {
            var testFile = Path.Combine(folder, "bsh.writetest");
            File.WriteAllText(testFile, DateTime.UtcNow.ToString());
            File.Delete(testFile);

            return true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Backup device is not writable and throw an exception.");
            return false;
        }
    }

    private async Task<bool> IsValidStorage()
    {
        var file = Path.Combine(backupFolder, "backup.bshv");

        if (!File.Exists(file))
        {
            return true;
        }

        var versionId = await File.ReadAllTextAsync(file);
        if (string.IsNullOrEmpty(versionId))
        {
            return true;
        }

        if (int.TryParse(versionId, out var versionIdInt))
        {
            if (!storageVersion.Accepts(versionIdInt))
            {
                throw new DeviceContainsWrongStateException();
            }

            AcceptedVersion = versionIdInt;
        }

        return true;
    }

    public void Dispose()
    {
        networkConnection?.Dispose();
        networkConnection = null;
    }

    public void Open()
    {
        ConnectToNetwork();

        if (!Directory.Exists(backupFolder))
        {
            Directory.CreateDirectory(backupFolder);
        }
    }

    private void ConnectToNetwork()
    {
        if (networkConnection != null)
        {
            return;
        }

        try
        {
            networkConnection = new NetworkConnection(backupFolder, networkUserName, networkPassword);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not connect to network share {BackupFolder}.", backupFolder);
        }
    }

    public string FindDatabaseFile()
    {
        return BackupDatabaseFile.FindName(name => File.Exists(Path.Combine(backupFolder, name)));
    }

    public void UploadDatabaseFile(string databaseFile)
    {
        ReplaceFile(BackupDatabaseFile.Name, target =>
        {
            using var source = File.OpenRead(databaseFile);
            source.CopyTo(target);
        });
    }

    public void UpdateStorageVersion(int versionId)
    {
        ReplaceFile("backup.bshv", target => target.Write(Encoding.UTF8.GetBytes(versionId.ToString())));
    }

    /// <summary>
    /// Writes the new content next to the existing file and swaps it in when it is complete,
    /// so an interruption leaves the previous file intact.
    /// </summary>
    private void ReplaceFile(string fileName, Action<Stream> write)
    {
        var targetFile = Path.Combine(backupFolder, fileName);
        var temporaryFile = targetFile + ".tmp";

        try
        {
            using (var stream = new FileStream(temporaryFile, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }

            // The caller records the new version next. If a power loss could still undo the rename,
            // the medium would keep an older version that is no longer accepted.
            Win32Stuff.MoveFileWriteThrough(temporaryFile, targetFile);
        }
        finally
        {
            TryDeleteTempFile(temporaryFile);
        }
    }

    public bool CopyFileToStorage(string localFile, string remoteFile)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));

        Directory.CreateDirectory(Path.GetDirectoryName(remoteFilePath));
        File.Copy(GetLocalFileName(localFile), remoteFilePath);

        return true;
    }

    public bool CopyFileToStorageCompressed(string localFile, string remoteFile)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));
        Directory.CreateDirectory(Path.GetDirectoryName(remoteFilePath));

        var archivePath = remoteFilePath + ".zip";
        var zipFile = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        try
        {
            using (zipFile)
            {
                zipFile.CreateEntryFromFile(GetLocalFileName(localFile), Path.GetFileName(localFile), CompressionLevel.Optimal);
            }
        }
        catch
        {
            // Creating an archive fails if the file exists, so a leftover would block the shadow-copy retry.
            TryDeleteTempFile(archivePath);
            throw;
        }

        return true;
    }

    public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile) + ".enc");
        Directory.CreateDirectory(Path.GetDirectoryName(remoteFilePath));

        var crypto = new Encryption();
        if (!crypto.Encode(GetLocalFileName(localFile), remoteFilePath, password))
        {
            return false;
        }

        var file = new FileInfo(remoteFilePath);
        return file.Length > 0;
    }

    public bool CopyFileFromStorage(string localFile, string remoteFile)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        File.Copy(remoteFilePath, GetLocalFileName(localFile), true);

        return true;
    }

    public bool CopyFileFromStorageCompressed(string localFile, string remoteFile)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile) + ".zip");

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        using var zipFile = ZipFile.OpenRead(remoteFilePath);
        var entry = zipFile.GetEntry(Path.GetFileName(localFile));
        if (entry == null)
        {
            _logger.Warning("Zip archive {Archive} does not contain entry {Entry}.", remoteFilePath, Path.GetFileName(localFile));
            return false;
        }

        entry.ExtractToFile(GetLocalFileName(localFile), true);

        return true;
    }

    public bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile) + ".enc");

        Directory.CreateDirectory(Path.GetDirectoryName(localFile));

        var crypto = new Encryption();
        return crypto.Decode(remoteFilePath, GetLocalFileName(localFile), password);
    }

    public void DeleteFileFromStorage(string remoteFile)
    {
        if (!FileExists(remoteFile))
        {
            return;
        }

        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));
        File.SetAttributes(remoteFilePath, FileAttributes.Normal);
        File.Delete(remoteFilePath);
    }

    public void DeleteFileFromStorageCompressed(string remoteFile)
    {
        DeleteFileFromStorage(remoteFile + ".zip");
    }

    public void DeleteFileFromStorageEncrypted(string remoteFile)
    {
        DeleteFileFromStorage(remoteFile + ".enc");
    }

    public bool FileExists(string remoteFile)
    {
        try
        {
            // File.Exists also returns false if access is denied or the medium cannot be read.
            return !File.GetAttributes(Path.Combine(backupFolder, CleanRemoteFileName(remoteFile))).HasFlag(FileAttributes.Directory);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            if (!Directory.Exists(backupFolder))
            {
                throw new DirectoryNotFoundException($"Backup folder '{backupFolder}' is not available.", ex);
            }

            return false;
        }
    }

    public long? GetFileSize(string remoteFile)
    {
        var file = new FileInfo(Path.Combine(backupFolder, CleanRemoteFileName(remoteFile)));
        return file.Exists ? file.Length : null;
    }

    public void FlushToDisk(string remoteFile)
    {
        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));
        try
        {
            DiskFlush.Flush(remoteFilePath);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || DiskFlush.IsSharingViolation(ex))
        {
            // The file was copied without an error, and Windows writes it to the disk soon.
            _logger.Warning(ex, "File {File} is in use and could not be flushed to the disk.", remoteFilePath);
        }
    }

    public bool DeleteDirectory(string remoteDirectory)
    {
        // An empty name would delete the whole backup folder.
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteDirectory);

        try
        {
            Directory.Delete(Path.Combine(backupFolder, CleanRemoteFileName(remoteDirectory)), true);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            // Without the medium, the directory may still exist.
            return Directory.Exists(backupFolder);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not delete backup directory {Directory}.", remoteDirectory);
            return false;
        }
    }

    public bool DecryptOnStorage(string remoteFile, string password, Func<DecryptedFileSize, bool> verify)
    {
        ArgumentNullException.ThrowIfNull(verify);

        var remoteFilePath = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile) + ".enc");
        var remoteFilePathDecrypted = Path.Combine(backupFolder, CleanRemoteFileName(remoteFile));

        if (!File.Exists(remoteFilePath) && File.Exists(remoteFilePathDecrypted))
        {
            _logger.Information("File {File} was already decrypted by an earlier run.", remoteFilePathDecrypted);
            return verify(new DecryptedFileSize(new FileInfo(remoteFilePathDecrypted).Length, null));
        }

        var temporaryFile = Path.Combine(Path.GetDirectoryName(remoteFilePathDecrypted), Path.GetRandomFileName() + ".tmp");

        try
        {
            var crypto = new Encryption();
            if (!crypto.Decode(remoteFilePath, temporaryFile, password))
            {
                return false;
            }

            long decryptedSize;
            using (var stream = new FileStream(temporaryFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                // The encrypted file is deleted next, so the content must not only be in the cache.
                stream.Flush(flushToDisk: true);
                decryptedSize = stream.Length;
            }

            if (!verify(new DecryptedFileSize(decryptedSize, new FileInfo(remoteFilePath).Length)))
            {
                return false;
            }

            File.Move(temporaryFile, remoteFilePathDecrypted, true);
            return true;
        }
        finally
        {
            TryDeleteTempFile(temporaryFile);
        }
    }

    public bool IsPathTooLong(string path, bool compression, bool encryption)
    {
        if (!OperatingSystem.IsWindows())
        {
            // Both limits count bytes. macOS allows the shortest paths (1024 with the final zero).
            var extension = compression || encryption ? 4 : 0;
            return Encoding.UTF8.GetByteCount(Path.Combine(backupFolder, path)) + extension > 1023
                || Encoding.UTF8.GetByteCount(Path.GetFileName(path)) + extension > 255;
        }

        if (compression || encryption)
        {
            return Path.Combine(backupFolder, path).Length + 4 > 255;
        }

        return Path.Combine(backupFolder, path).Length > 255;
    }

    public long GetFreeSpace()
    {
        try
        {
            // Other volumes are mounted in folders, so only the folder itself tells its volume.
            var driveInfo = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(backupFolder) : backupFolder);
            return driveInfo.AvailableFreeSpace;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public bool ContainsBackups()
    {
        return FindDatabaseFile() != null
            || (File.Exists(Path.Combine(backupFolder, "backup.bshv"))
                && Directory.EnumerateDirectories(backupFolder).Any(folder => StoragePath.IsVersionFolder(Path.GetFileName(folder))));
    }
}
