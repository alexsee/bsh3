// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Security;

namespace Brightbits.BSH.Engine.Providers.Ports;

public interface IStorageProvider : IDisposable
{
    StorageProviderKind Kind { get; }

    /// <summary>
    /// Checks if the backup medium is available and belongs to this configuration.
    /// </summary>
    /// <param name="quickCheck">Use shorter timeouts where the backend supports them.</param>
    /// <param name="requireWriteAccess">
    /// Pass <c>false</c> for actions that only read, so a write-protected medium is accepted.
    /// Not every backend can test write access up front.
    /// </param>
    Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true);

    /// <summary>
    /// The version marker that the last <see cref="CheckMedium"/> call found and accepted, or null.
    /// </summary>
    int? AcceptedVersion { get; }

    void Open();

    bool CanWriteToStorage();

    bool CopyFileToStorage(string localFile, string remoteFile);

    bool CopyFileToStorageCompressed(string localFile, string remoteFile);

    bool CopyFileToStorageEncrypted(string localFile, string remoteFile, EncryptionKey key);

    bool CopyFileFromStorage(string localFile, string remoteFile);

    bool CopyFileFromStorageCompressed(string localFile, string remoteFile);

    bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password, EncryptionFormat format);

    /// <summary>
    /// Writes a decrypted copy next to the encrypted file and keeps the encrypted file.
    /// Returns true if only the decrypted file exists, because an earlier run already finished it.
    /// </summary>
    /// <param name="verify">
    /// Checks the sizes before the decrypted file is published. If it returns false, nothing on the
    /// medium changes and the method returns false.
    /// </param>
    bool DecryptOnStorage(string remoteFile, string password, EncryptionFormat format, Func<DecryptedFileSize, bool> verify);

    void DeleteFileFromStorage(string remoteFile);

    void DeleteFileFromStorageCompressed(string remoteFile);

    void DeleteFileFromStorageEncrypted(string remoteFile);

    /// <summary>
    /// Returns whether a stored file exists. Throws if that cannot be determined, for example because
    /// the medium is not available.
    /// </summary>
    bool FileExists(string remoteFile);

    /// <summary>
    /// Returns the size of a stored file in bytes, or null if it does not exist or its size is unknown.
    /// </summary>
    long? GetFileSize(string remoteFile);

    /// <summary>
    /// Makes sure that a copied file survives a power loss. Does nothing if the backend cannot control that.
    /// </summary>
    /// <param name="remoteFile">The stored file, including the extension of an archive or encrypted file.</param>
    /// <exception cref="System.IO.IOException">The file is missing or could not be written to the medium.</exception>
    void FlushToDisk(string remoteFile);

    /// <summary>
    /// Returns true if the directory no longer exists. Returns false if it could not be deleted or
    /// the medium is not available.
    /// </summary>
    /// <exception cref="System.ArgumentException">The name is empty.</exception>
    bool DeleteDirectory(string remoteDirectory);

    /// <summary>
    /// Returns the name of the backup database on the medium, or null if there is none.
    /// </summary>
    string FindDatabaseFile();

    void UploadDatabaseFile(string databaseFile);

    void UpdateStorageVersion(int versionId);

    bool IsPathTooLong(string path, bool compression, bool encryption);

    long GetFreeSpace();

    /// <summary>
    /// Returns true if the medium has a backup database, or a version marker together with backup
    /// folders. A version marker alone is a leftover.
    /// </summary>
    bool ContainsBackups();
}
