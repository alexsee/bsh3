// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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

    [TestCase(false)]
    [TestCase(true)]
    public void ExcludedTopLevelFolderOfWholeDriveSourceIsNotExpanded(bool absoluteRule)
    {
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();
        var expected = SourceFolders.Expand([driveRoot], configuration).Where(folder => folder != topLevelFolder);
        var excluding = new FakeConfigurationManager
        {
            ExcludeFolder = absoluteRule ? topLevelFolder : @"\" + Path.GetFileName(topLevelFolder),
        };

        Assert.That(SourceFolders.Expand([driveRoot], excluding), Is.EqualTo(expected));
    }

    [Test]
    public void MaskExcludesTopLevelFolderOfWholeDriveSource()
    {
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();
        var excluding = new FakeConfigurationManager { ExcludeMask = "^" + Regex.Escape(topLevelFolder) + "$" };

        Assert.That(SourceFolders.Expand([driveRoot], excluding), Does.Not.Contain(topLevelFolder));
    }

    [TestCase(@"\Data", "")]
    [TestCase(@"C:\Data", "")]
    [TestCase("", @"^C:\\Data$")]
    public void ExclusionsDoNotDropASelectedFolder(string excludeFolder, string excludeMask)
    {
        var excluding = new FakeConfigurationManager { ExcludeFolder = excludeFolder, ExcludeMask = excludeMask };

        Assert.That(SourceFolders.Expand([@"C:\Data"], excluding), Is.EqualTo(new[] { @"C:\Data" }));
    }

    [Test]
    public void SourceRelativeRuleDoesNotHideASharedRoot()
    {
        // The rule also empties the selected folder, so dropping the drive's folder would
        // back up neither of them without an error.
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();
        var selected = Path.Combine(@"Q:\Elsewhere", Path.GetFileName(topLevelFolder));

        var relative = new FakeConfigurationManager { ExcludeFolder = @"\" + Path.GetFileName(topLevelFolder) };
        Assert.That(SourceFolders.Expand([selected, driveRoot], relative), Does.Contain(topLevelFolder));

        var absolute = new FakeConfigurationManager { ExcludeFolder = topLevelFolder };
        Assert.That(SourceFolders.Expand([selected, driveRoot], absolute), Does.Contain(selected).And.Not.Contain(topLevelFolder));
    }

    [Test]
    public void ExcludedTopLevelFolderStillConflictsWithNewSource()
    {
        var (driveRoot, topLevelFolder) = GetSystemDriveTopLevelFolder();
        var excluding = new FakeConfigurationManager { ExcludeFolder = topLevelFolder };

        var conflicts = SourceFolders.FindConflictsWithNewSource(
            [driveRoot],
            Path.Combine(@"Q:\Elsewhere", Path.GetFileName(topLevelFolder)),
            excluding);

        Assert.That(conflicts, Is.EqualTo(new[] { topLevelFolder }));
    }

    private (string DriveRoot, string TopLevelFolder) GetSystemDriveTopLevelFolder()
    {
        var driveRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
        var topLevelFolder = SourceFolders.Expand([driveRoot], configuration).FirstOrDefault();
        Assume.That(topLevelFolder, Is.Not.Null, "The system drive has no top-level folder to back up.");
        return (driveRoot, topLevelFolder!);
    }
}
