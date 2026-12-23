// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Providers.Ports;

namespace BSH.Test.Mocks
{
    public class StorageMock : IStorageProvider
    {
        private readonly bool failCheckMedium;
        private readonly bool failAllCopies;
        private readonly bool pathTooLong;
        private readonly bool throwIoOnFirstRegularCopy;
        private readonly bool throwOnDelete;
        private readonly string throwOnRemoteContaining;
        private readonly CancellationTokenSource cancelOnCopy;
        private readonly HashSet<string> decryptFailFiles;
        private readonly HashSet<string> decryptedOnce = new(StringComparer.OrdinalIgnoreCase);
        private readonly bool failSecondDecryptOfSameFile;
        private readonly int ioFailuresBeforeSuccess;
        private readonly bool throwNonIoOnFirstCopy;
        private readonly bool requireSourceExists;
        private int regularCopyAttempts;
        private int copyToStorageAttempts;

        public StorageMock(
            bool failCheckMedium = false,
            bool failAllCopies = false,
            bool pathTooLong = false,
            bool throwIoOnFirstRegularCopy = false,
            string throwOnRemoteContaining = null,
            CancellationTokenSource cancelOnCopy = null,
            bool throwOnDelete = false,
            IEnumerable<string> decryptFailFiles = null,
            bool failSecondDecryptOfSameFile = false,
            long freeSpaceBytes = 0,
            bool canWrite = true,
            int ioFailuresBeforeSuccess = 0,
            bool throwNonIoOnFirstCopy = false,
            bool requireSourceExists = false)
        {
            this.failCheckMedium = failCheckMedium;
            this.failAllCopies = failAllCopies;
            this.pathTooLong = pathTooLong;
            this.throwIoOnFirstRegularCopy = throwIoOnFirstRegularCopy;
            this.throwOnRemoteContaining = throwOnRemoteContaining;
            this.cancelOnCopy = cancelOnCopy;
            this.throwOnDelete = throwOnDelete;
            this.decryptFailFiles = decryptFailFiles == null
                ? []
                : new HashSet<string>(decryptFailFiles, StringComparer.OrdinalIgnoreCase);
            this.failSecondDecryptOfSameFile = failSecondDecryptOfSameFile;
            this.ioFailuresBeforeSuccess = ioFailuresBeforeSuccess;
            this.throwNonIoOnFirstCopy = throwNonIoOnFirstCopy;
            this.requireSourceExists = requireSourceExists;
            FreeSpaceBytes = freeSpaceBytes;
            CanWrite = canWrite;
        }

        public StorageProviderKind Kind { get; set; } = StorageProviderKind.LocalFileSystem;
        public int CopyFileToStorageCalls { get; private set; }
        public int CopyFileToStorageCompressedCalls { get; private set; }
        public int CopyFileToStorageEncryptedCalls { get; private set; }
        public List<string> CompressedSourceFiles { get; } = [];
        public List<string> EncryptedSourceFiles { get; } = [];
        public List<string> EncryptedPasswords { get; } = [];
        public int CopyFileFromStorageCalls { get; private set; }
        public int CopyFileFromStorageCompressedCalls { get; private set; }
        public int CopyFileFromStorageEncryptedCalls { get; private set; }
        public string LastRemoteFile { get; private set; }
        public List<string> CopiedFromStorageRemoteFiles { get; } = [];
        public List<string> CopiedFromStorageCompressedRemoteFiles { get; } = [];
        public List<string> CopiedFromStorageEncryptedRemoteFiles { get; } = [];
        public List<string> DeletedPlain { get; } = [];
        public List<string> DeletedCompressed { get; } = [];
        public List<string> DeletedEncrypted { get; } = [];
        public List<string> DeletedDirectories { get; } = [];
        public List<(string Source, string Target)> RenamedDirectories { get; } = [];
        public List<string> DecryptedFiles { get; } = [];
        public int UploadDatabaseFileCalls { get; private set; }
        public long FreeSpaceBytes { get; set; }
        public bool CanWrite { get; set; }
        public bool HasBackups { get; set; }
        public List<bool> CheckMediumWriteAccess { get; } = [];
        public Func<Task<bool>> CheckMediumAsync { get; set; }
        public Action<string> OnDeleteEncrypted { get; set; }
        public Action OnUploadDatabaseFile { get; set; }
        public Exception CopyToStorageFailure { get; set; }

        public bool CanWriteToStorage()
        {
            return CanWrite;
        }

        public async Task<bool> CheckMedium(bool quickCheck = false, bool requireWriteAccess = true)
        {
            CheckMediumWriteAccess.Add(requireWriteAccess);

            if (CheckMediumAsync != null)
            {
                return await CheckMediumAsync();
            }

            return !failCheckMedium;
        }

        public bool CopyFileFromStorage(string localFile, string remoteFile)
        {
            return RecordCopyFromStorage(
                CopiedFromStorageRemoteFiles,
                () => CopyFileFromStorageCalls++,
                remoteFile, localFile);
        }

        public bool CopyFileFromStorageCompressed(string localFile, string remoteFile)
        {
            return RecordCopyFromStorage(
                CopiedFromStorageCompressedRemoteFiles,
                () => CopyFileFromStorageCompressedCalls++,
                remoteFile, localFile);
        }

        public bool CopyFileFromStorageEncrypted(string localFile, string remoteFile, string password)
        {
            return RecordCopyFromStorage(
                CopiedFromStorageEncryptedRemoteFiles,
                () => CopyFileFromStorageEncryptedCalls++,
                remoteFile, localFile);
        }

        public bool CopyFileToStorage(string localFile, string remoteFile)
        {
            CopyFileToStorageCalls++;
            LastRemoteFile = remoteFile;
            regularCopyAttempts++;
            EnsureSourceExists(localFile);

            if (throwIoOnFirstRegularCopy && regularCopyAttempts == 1)
            {
                throw new IOException("Simulated IO failure");
            }

            FailScheduledCopy();
            return !failAllCopies;
        }

        public bool CopyFileToStorageCompressed(string localFile, string remoteFile)
        {
            CopyFileToStorageCompressedCalls++;
            LastRemoteFile = remoteFile;
            CompressedSourceFiles.Add(localFile);
            EnsureSourceExists(localFile);
            FailScheduledCopy();
            return !failAllCopies;
        }

        public bool CopyFileToStorageEncrypted(string localFile, string remoteFile, string password)
        {
            CopyFileToStorageEncryptedCalls++;
            LastRemoteFile = remoteFile;
            EncryptedSourceFiles.Add(localFile);
            EncryptedPasswords.Add(password);
            EnsureSourceExists(localFile);
            FailScheduledCopy();
            return !failAllCopies;
        }

        private void EnsureSourceExists(string localFile)
        {
            if (requireSourceExists && !File.Exists(localFile))
            {
                throw new FileNotFoundException("Source file is missing.", localFile);
            }
        }

        private void FailScheduledCopy()
        {
            copyToStorageAttempts++;
            if (CopyToStorageFailure != null)
            {
                throw CopyToStorageFailure;
            }

            if (throwNonIoOnFirstCopy && copyToStorageAttempts == 1)
            {
                throw new InvalidOperationException("Simulated copy failure");
            }

            if (copyToStorageAttempts <= ioFailuresBeforeSuccess)
            {
                throw new IOException("Simulated IO failure");
            }
        }

        public bool DecryptOnStorage(string remoteFile, string password, Func<DecryptedFileSize, bool> verify)
        {
            if (decryptFailFiles.Contains(remoteFile))
            {
                throw new IOException("Decrypt failed.");
            }

            if (failSecondDecryptOfSameFile && !decryptedOnce.Add(remoteFile))
            {
                throw new IOException("File already decrypted.");
            }

            // Matches the size that the seed helpers record.
            if (failAllCopies || !verify(new DecryptedFileSize(123, 128)))
            {
                return false;
            }

            DecryptedFiles.Add(remoteFile);
            return true;
        }

        public bool FileExists(string remoteFile) => true;
        public long? GetFileSize(string remoteFile) => null;

        public bool DeleteDirectory(string remoteDirectory)
        {
            DeletedDirectories.Add(remoteDirectory);
            return !failAllCopies;
        }

        public void DeleteFileFromStorage(string remoteFile)
        {
            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedPlain.Add(remoteFile);
        }

        public void DeleteFileFromStorageCompressed(string remoteFile)
        {
            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedCompressed.Add(remoteFile);
        }

        public void DeleteFileFromStorageEncrypted(string remoteFile)
        {
            OnDeleteEncrypted?.Invoke(remoteFile);

            if (throwOnDelete)
            {
                throw new IOException("Delete failed.");
            }

            DeletedEncrypted.Add(remoteFile);
        }

        public int DisposeCalls { get; private set; }

        public void Dispose()
        {
            DisposeCalls++;
        }

        public long GetFreeSpace()
        {
            return FreeSpaceBytes;
        }

        public bool IsPathTooLong(string path, bool compression, bool encryption)
        {
            return pathTooLong;
        }

        public void Open()
        {
        }

        public bool RenameDirectory(string remoteDirectorySource, string remoteDirectoryTarget)
        {
            RenamedDirectories.Add((remoteDirectorySource, remoteDirectoryTarget));
            return true;
        }

        public bool ContainsBackups()
        {
            return HasBackups;
        }

        public void UpdateStorageVersion(int versionId)
        {
        }

        public int? AcceptedVersion { get; set; }

        public string FindDatabaseFile() => "backup.bshdb";

        public void UploadDatabaseFile(string databaseFile)
        {
            UploadDatabaseFileCalls++;
            OnUploadDatabaseFile?.Invoke();
        }

        private bool RecordCopyFromStorage(List<string> remoteFiles, Action incrementCalls, string remoteFile, string localFile)
        {
            if (!string.IsNullOrEmpty(throwOnRemoteContaining) &&
                remoteFile.Contains(throwOnRemoteContaining, StringComparison.Ordinal))
            {
                throw new IOException("Simulated restore failure");
            }

            cancelOnCopy?.Cancel();
            incrementCalls();
            LastRemoteFile = remoteFile;
            remoteFiles.Add(remoteFile);
            if (!failAllCopies)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(localFile));
                File.WriteAllText(localFile, "");
            }
            return !failAllCopies;
        }
    }
}
