// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using System.Security.Cryptography;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Storage;
using BSH.Test.Fakes;

namespace BSH.Test.Helpers;

public enum StoredTarget
{
    Local,
    NetworkFolder,
    Ftp
}

/// <summary>
/// Settings of a user who has configured everything, for tests that open and close a settings screen.
/// New settings are covered without a change here, because every property gets a value first.
/// </summary>
internal static class ExistingSettings
{
    private const string NetworkPassword = "network-secret";

    /// <param name="optionsOn">Whether the options are switched on. Test both, because a lost value can be the default.</param>
    public static FakeConfigurationManager Create(StoredTarget target = StoredTarget.Local, bool optionsOn = true)
    {
        var configuration = new FakeConfigurationManager();
        foreach (var property in typeof(IConfigurationManager).GetProperties())
        {
            if (property.PropertyType == typeof(string))
            {
                property.SetValue(configuration, optionsOn ? "1" : "0");
            }
            else if (property.PropertyType == typeof(bool))
            {
                property.SetValue(configuration, optionsOn);
            }
        }

        configuration.TaskType = optionsOn ? TaskType.Schedule : TaskType.Manual;
        configuration.Encrypt = optionsOn ? 1 : 0;
        configuration.Compression = optionsOn ? 0 : 1;
        configuration.SourceFolder = @"C:\Data|D:\Photos";
        configuration.ExcludeCompression = ".7z|.zip";
        configuration.ExcludeFolder = optionsOn ? @"\Data\Cache" : "";
        configuration.ExcludeFile = optionsOn ? @"\Data\big.iso" : "";
        configuration.ExcludeFileTypes = optionsOn ? "iso|tmp" : "";
        configuration.ExcludeMask = optionsOn ? @"\.bak$|\.old$" : "";
        configuration.ExcludeFileBigger = optionsOn ? "20480" : "";
        configuration.RemindSpace = optionsOn ? "2048" : "-1";
        configuration.RemindAfterDays = optionsOn ? "7" : "";
        configuration.IntervallDelete = optionsOn ? "week|3" : "";
        configuration.IntervallAutoHourBackups = "12";
        configuration.ScheduleFullBackup = optionsOn ? "day|14" : "";

        switch (target)
        {
            case StoredTarget.Local:
                MediaTargetApplier.ApplyLocalTarget(configuration, @"D:\Backups", "ABCDEF12");
                break;

            case StoredTarget.NetworkFolder:
                MediaTargetApplier.ApplyUncTarget(configuration, @"\\nas\backups", "network-user", NetworkPassword);
                break;

            case StoredTarget.Ftp:
                MediaTargetApplier.ApplyFtpTarget(
                    configuration, "ftp.example", "2121", "ftp-user", "ftp-secret", FtpStorage.GetFtpPath("backups"),
                    optionsOn ? "UTF-8" : "ISO-8859-1",
                    encryptionMode: optionsOn ? "3" : "0",
                    allowUntrustedCertificate: optionsOn);
                break;
        }

        return configuration;
    }

    /// <summary>
    /// Copies all settings into a form that shows every difference by name.
    /// </summary>
    public static string[] Read(IConfigurationManager configuration) =>
        typeof(IConfigurationManager).GetProperties()
            .Select(property => $"{property.Name} = {ReadValue(property.Name, property.GetValue(configuration))}")
            .ToArray();

    // Encrypting the same password again gives a different text.
    private static object ReadValue(string name, object value) =>
        name == nameof(IConfigurationManager.UNCPassword) && value is string { Length: > 0 } password
            ? Crypto.DecryptString(password, DataProtectionScope.LocalMachine)
            : value;
}
