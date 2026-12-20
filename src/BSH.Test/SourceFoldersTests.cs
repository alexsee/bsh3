// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Services.FileCollector;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers the settings-time check for sources that would share a stored root (#787).
/// Whole-drive cases read the top-level folders of the system drive without changing them.
/// </summary>
public class SourceFoldersTests
{
    private readonly FakeConfigurationManager configuration = new();

    [Test]
    public void NewFolderConflictsWithSameNamedSource()
    {
        var conflicts = SourceFolders.FindConflictsWithNewSource([@"B:\Eigene Bilder", @"D:\Docs"], @"E:\eigene bilder", configuration);

        Assert.That(conflicts, Is.EqualTo(new[] { @"B:\Eigene Bilder" }));
    }

    [Test]
    public void ExistingCollisionsDoNotBlockAnUnrelatedFolder()
    {
        var conflicts = SourceFolders.FindConflictsWithNewSource([@"B:\A\Docs", @"C:\B\Docs"], @"D:\Photos", configuration);

        Assert.That(conflicts, Is.Empty);
    }

    [Test]
    public void NewFolderConflictsWithTopLevelFolderOfWholeDriveSource()
    {
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();

        var conflicts = SourceFolders.FindConflictsWithNewSource(
            [driveRoot],
            Path.Combine(@"Q:\Elsewhere", Path.GetFileName(topLevelFolder)),
            configuration);

        Assert.That(conflicts, Is.EqualTo(new[] { topLevelFolder }));
    }

    [Test]
    public void NewWholeDriveConflictsWithSameNamedSource()
    {
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();
        var existing = Path.Combine(@"Q:\Elsewhere", Path.GetFileName(topLevelFolder));

        var conflicts = SourceFolders.FindConflictsWithNewSource([existing], driveRoot, configuration);

        Assert.That(conflicts, Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void BareDriveExpandsToTopLevelFoldersNotCurrentDirectory()
    {
        // "C:" saved by older WinUI builds is drive-relative; it must not expand to the
        // subfolders of the current directory on that drive.
        var currentDirectory = Directory.GetCurrentDirectory();
        var driveRoot = Path.GetPathRoot(currentDirectory)!;
        Assume.That(driveRoot, Has.Length.EqualTo(3), "The current directory is not on a lettered drive.");
        Assume.That(currentDirectory.TrimEnd('\\'), Is.Not.EqualTo(driveRoot.TrimEnd('\\')), "The current directory is the drive root.");

        var expanded = SourceFolders.Expand([driveRoot.TrimEnd('\\')], configuration);

        Assert.That(expanded, Is.EqualTo(SourceFolders.Expand([driveRoot], configuration)));
    }

    [Test]
    public void UnavailableWholeDriveIsSkipped()
    {
        var missingDrive = Enumerable.Range('D', 23)
            .Select(letter => $"{(char)letter}:\\")
            .FirstOrDefault(root => !Directory.Exists(root));
        Assume.That(missingDrive, Is.Not.Null, "Every drive letter is in use.");

        Assert.That(SourceFolders.FindConflictsWithNewSource([missingDrive!], @"C:\Data\Docs", configuration), Is.Empty);
    }

    private (string DriveRoot, string TopLevelFolder) GetSystemDriveTopLevelFolder()
    {
        var driveRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        var topLevelFolder = SourceFolders.Expand([driveRoot], configuration).FirstOrDefault();
        Assume.That(topLevelFolder, Is.Not.Null, "The system drive has no top-level folder to back up.");
        return (driveRoot, topLevelFolder!);
    }
}
