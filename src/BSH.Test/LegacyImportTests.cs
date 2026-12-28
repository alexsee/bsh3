// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Main;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

public class LegacyImportTests
{
    [Test]
    public void ImportFromAFolderStopsUsingTheFtpServerOfTheImportedBackup()
    {
        var configuration = new FakeConfigurationManager { MediumType = MediaType.FileTransferServer };

        ucDoConfigure.ApplyImportedFolder(configuration, @"D:\Backup");

        Assert.That(configuration.BackupFolder, Is.EqualTo(@"D:\Backup"));
        Assert.That(configuration.MediumType, Is.EqualTo(MediaType.LocalDevice));
    }
}
