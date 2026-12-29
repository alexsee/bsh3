// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Globalization;
using System.IO;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Providers.Ports;
using Brightbits.BSH.Engine.Security;

namespace Brightbits.BSH.Engine.Storage;

/// <summary>
/// Shared helpers for remote (device-side) file paths and
/// type-dispatched copy operations.
/// </summary>
public static class StoragePath
{
    private const string LongFilesDirectoryName = "_LONGFILES_";

    /// <summary>
    /// Builds the remote path of a backed-up file version.
    /// </summary>
    public static string BuildRemoteFilePath(string folder, string filePath, string fileName, string longFileName)
    {
        if (!string.IsNullOrEmpty(longFileName))
        {
            return folder + "\\" + LongFilesDirectoryName + "\\" + longFileName;
        }

        return folder + filePath + fileName;
    }

    public static string BuildRemoteFilePath(IDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return BuildRemoteFilePath(
            reader.GetString("fileFolder"),
            reader.GetString("filePath"),
            reader.GetString("fileName"),
            reader.GetString("longfilename"));
    }

    /// <summary>
    /// Builds the version-qualified long-file storage path.
    /// </summary>
    public static string BuildLongFilePath(string versionFolder, string longFileName)
    {
        return Path.Combine(versionFolder, LongFilesDirectoryName, longFileName);
    }

    /// <summary>
    /// Returns true if the name is the version date that every backup uses for its folder on the medium.
    /// </summary>
    public static bool IsVersionFolder(string folderName)
    {
        return DateTime.TryParseExact(folderName, "dd-MM-yyyy HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    /// <summary>
    /// Copies a single file from the backup device to the local file system,
    /// dispatching on the file type. Unknown types are a no-op.
    /// </summary>
    public static void CopyFromStorageByType(IStorageProvider storage, FileTypeKind kind, string localFilePath, string remoteFilePath, string password)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var copied = kind switch
        {
            FileTypeKind.RegularCopy or FileTypeKind.StoredCopy =>
                storage.CopyFileFromStorage(localFilePath, remoteFilePath),
            FileTypeKind.Compressed or FileTypeKind.StoredCompressed =>
                storage.CopyFileFromStorageCompressed(localFilePath, remoteFilePath),
            _ when kind.GetEncryptionFormat() is { } format =>
                storage.CopyFileFromStorageEncrypted(localFilePath, remoteFilePath, password, format),
            _ => true,
        };

        if (!copied)
        {
            throw new IOException($"Storage failed to copy '{remoteFilePath}' to '{localFilePath}'.");
        }
    }

    /// <summary>
    /// Returns whether the backup device has the file with the size that a complete copy has. The size of
    /// an archive is not known in advance, so an archive only must not be empty.
    /// </summary>
    /// <param name="fileSize">The size of the original file.</param>
    public static bool IsStoredCompletely(IStorageProvider storage, FileTypeKind kind, string remoteFile, long fileSize)
    {
        ArgumentNullException.ThrowIfNull(storage);

        const int encryptionBlockSize = 16;
        return kind switch
        {
            FileTypeKind.RegularCopy or FileTypeKind.StoredCopy =>
                storage.GetFileSize(remoteFile) == fileSize,
            FileTypeKind.Compressed or FileTypeKind.StoredCompressed =>
                storage.GetFileSize(remoteFile + ".zip") > 0,
            FileTypeKind.StoredEncrypted or FileTypeKind.Encrypted =>
                storage.GetFileSize(remoteFile + ".enc") == ((fileSize / encryptionBlockSize) + 1) * encryptionBlockSize,
            FileTypeKind.StoredAuthenticated or FileTypeKind.Authenticated =>
                storage.GetFileSize(remoteFile + ".enc") == FileEncryption.GetEncryptedSize(fileSize),
            _ => false,
        };
    }

    /// <summary>
    /// Deletes a single file from the backup device, dispatching on the file type.
    /// Unknown types are a no-op.
    /// </summary>
    public static void DeleteFromStorageByType(IStorageProvider storage, FileTypeKind kind, string remoteFile)
    {
        ArgumentNullException.ThrowIfNull(storage);

        switch (kind)
        {
            case FileTypeKind.RegularCopy:
            case FileTypeKind.StoredCopy:
                storage.DeleteFileFromStorage(remoteFile);
                break;
            case FileTypeKind.Compressed:
            case FileTypeKind.StoredCompressed:
                storage.DeleteFileFromStorageCompressed(remoteFile);
                break;
            case FileTypeKind.StoredEncrypted:
            case FileTypeKind.Encrypted:
            case FileTypeKind.StoredAuthenticated:
            case FileTypeKind.Authenticated:
                storage.DeleteFileFromStorageEncrypted(remoteFile);
                break;
        }
    }
}
