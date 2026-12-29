// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

#nullable enable

using System;
using System.IO;
using System.Security.Cryptography;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Security;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

public static class MediaTargetApplier
{
    private static readonly ILogger _logger = Log.ForContext(typeof(MediaTargetApplier));

    public static bool IsUncPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var normalized = path.Replace('/', '\\');
        return normalized.StartsWith(@"\\", StringComparison.Ordinal) && normalized.Length > 2;
    }

    public static string? GetVolumeSerialRoot(string path)
    {
        if (string.IsNullOrEmpty(path) || IsUncPath(path) || path.Length < 3)
        {
            return null;
        }

        return path[..3];
    }

    public static string ResolveVolumeSerial(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "";
        }

        var root = GetVolumeSerialRoot(path);
        if (root is null)
        {
            return "";
        }

        var serial = Win32Stuff.GetVolumeSerial(root);
        return string.IsNullOrEmpty(serial) || serial == "0" ? "" : serial;
    }

    public static string BuildLocalBackupFolder(string driveRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(driveRoot);

        var root = driveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return Path.Combine(root, "Backups", Environment.MachineName, Environment.UserName);
    }

    public static void ApplyEmptyLocalTarget(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        configurationManager.MediumType = MediaType.LocalDevice;
        configurationManager.BackupFolder = "";
        configurationManager.MediaVolumeSerial = "";
        ClearUncCredentials(configurationManager);
        ClearFtpFields(configurationManager);
    }

    public static void ApplyLocalTarget(
        IConfigurationManager configurationManager,
        string? backupFolder,
        string? mediaVolumeSerial = null)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        if (string.IsNullOrWhiteSpace(backupFolder))
        {
            throw new ArgumentException("Local backup folder is required.", nameof(backupFolder));
        }

        configurationManager.MediumType = MediaType.LocalDevice;
        configurationManager.BackupFolder = backupFolder;
        configurationManager.MediaVolumeSerial = NormalizeVolumeSerial(mediaVolumeSerial);
        ClearUncCredentials(configurationManager);
        ClearFtpFields(configurationManager);
    }

    public static void ApplyUncTarget(
        IConfigurationManager configurationManager,
        string? uncPath,
        string? username,
        string? password)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        if (string.IsNullOrWhiteSpace(uncPath))
        {
            throw new ArgumentException("UNC path is required.", nameof(uncPath));
        }

        var normalized = uncPath.Replace('/', '\\');
        if (!IsUncPath(normalized))
        {
            throw new ArgumentException("Path must be a UNC path (\\\\server\\share).", nameof(uncPath));
        }

        configurationManager.MediumType = MediaType.LocalDevice;
        configurationManager.BackupFolder = normalized;
        configurationManager.MediaVolumeSerial = "";
        configurationManager.UNCUsername = username ?? "";
        configurationManager.UNCPassword = string.IsNullOrEmpty(password)
            ? ""
            : Crypto.EncryptString(password, DataProtectionScope.LocalMachine);
        ClearFtpFields(configurationManager);
    }

    public static void ApplyFolderTarget(
        IConfigurationManager configurationManager,
        string? folder,
        string? username,
        string? password)
    {
        if (IsUncPath(folder))
        {
            ApplyUncTarget(configurationManager, folder, username, password);
        }
        else
        {
            ApplyLocalTarget(configurationManager, folder, ResolveVolumeSerial(folder));
        }
    }

    public static void ApplyImportedFolder(IConfigurationManager configurationManager, string folder)
    {
        configurationManager.MediumType = MediaType.LocalDevice;
        configurationManager.BackupFolder = folder;
    }

    internal static Action CaptureFolderTarget(IConfigurationManager configurationManager)
    {
        var backupFolder = configurationManager.BackupFolder;
        var mediaVolumeSerial = configurationManager.MediaVolumeSerial;
        var uncUsername = configurationManager.UNCUsername;
        var uncPassword = configurationManager.UNCPassword;

        return () =>
        {
            Restore(() => configurationManager.BackupFolder = backupFolder);
            Restore(() => configurationManager.MediaVolumeSerial = mediaVolumeSerial);
            Restore(() => configurationManager.UNCUsername = uncUsername);
            Restore(() => configurationManager.UNCPassword = uncPassword);
        };

        static void Restore(Action setValue)
        {
            try
            {
                setValue();
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "The old backup target could not be saved again.");
            }
        }
    }

    public static void ApplyFtpTarget(
        IConfigurationManager configurationManager,
        string? host,
        string? port,
        string? user,
        string? password,
        string? folder,
        string? encoding,
        string? encryptionMode = null,
        bool allowUntrustedCertificate = false)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        configurationManager.MediumType = MediaType.FileTransferServer;
        configurationManager.BackupFolder = "";
        configurationManager.MediaVolumeSerial = "";
        ClearUncCredentials(configurationManager);
        configurationManager.FtpHost = host ?? "";
        configurationManager.FtpPort = string.IsNullOrEmpty(port) ? "21" : port;
        configurationManager.FtpUser = user ?? "";
        configurationManager.FtpPass = password ?? "";
        configurationManager.FtpFolder = folder ?? "";
        configurationManager.FtpCoding = encoding ?? "UTF8";

        if (encryptionMode is not null)
        {
            configurationManager.FtpEncryptionMode = encryptionMode;
        }

        configurationManager.FtpAllowUntrustedCertificate = allowUntrustedCertificate;
    }

    public static void ClearUnusedTargetSettings(IConfigurationManager configurationManager)
    {
        ArgumentNullException.ThrowIfNull(configurationManager);

        if (configurationManager.MediumType == MediaType.FileTransferServer)
        {
            configurationManager.BackupFolder = "";
            configurationManager.MediaVolumeSerial = "";
            ClearUncCredentials(configurationManager);
        }
        else if (configurationManager.MediumType == MediaType.LocalDevice)
        {
            ClearFtpFields(configurationManager);
            if (IsUncPath(configurationManager.BackupFolder))
            {
                configurationManager.MediaVolumeSerial = "";
            }
            else
            {
                ClearUncCredentials(configurationManager);
            }
        }
    }

    private static void ClearUncCredentials(IConfigurationManager configurationManager)
    {
        configurationManager.UNCUsername = "";
        configurationManager.UNCPassword = "";
    }

    private static void ClearFtpFields(IConfigurationManager configurationManager)
    {
        configurationManager.FtpHost = "";
        configurationManager.FtpPort = "";
        configurationManager.FtpUser = "";
        configurationManager.FtpPass = "";
        configurationManager.FtpFolder = "";
        configurationManager.FtpCoding = "";
        configurationManager.FtpEncryptionMode = "";
        configurationManager.FtpAllowUntrustedCertificate = false;
    }

    private static string NormalizeVolumeSerial(string? mediaVolumeSerial)
    {
        return string.IsNullOrEmpty(mediaVolumeSerial) || mediaVolumeSerial == "0"
            ? ""
            : mediaVolumeSerial;
    }
}
