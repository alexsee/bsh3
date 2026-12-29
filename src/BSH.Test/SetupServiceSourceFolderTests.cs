// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Services.FileCollector;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

public class SetupServiceSourceFolderTests
{
    [Test]
    public void AddingFolderNamedLikeTopLevelFolderOfWholeDriveSourceIsRejected()
    {
        var driveRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        var configuration = new FakeConfigurationManager();
        var topLevelFolder = SourceFolders.Expand([driveRoot], configuration).FirstOrDefault();
        Assume.That(topLevelFolder, Is.Not.Null, "The system drive has no top-level folder to back up.");
        var setupService = new SetupService(configuration, new FakeQueryManager(), null!);
        var sources = new List<string> { driveRoot };

        var added = setupService.TryAddSourceFolder(sources, Path.Combine(@"Q:\Elsewhere", Path.GetFileName(topLevelFolder)!), out var error);

        Assert.That(added, Is.False);
        Assert.That(error, Is.Not.Null.And.Not.Empty);
        Assert.That(sources, Is.EqualTo(new[] { driveRoot }));
    }
}
