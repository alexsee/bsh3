// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Utils;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers how source folders map to stored roots (#787).
/// </summary>
public class SourceRootTests
{
    [TestCase(@"B:\", true)]
    [TestCase("B:", true)]
    [TestCase(@"B:\Eigene Bilder", false)]
    [TestCase(@"\\server\share", false)]
    [TestCase("", false)]
    public void IsDriveRoot(string source, bool expected)
    {
        Assert.That(SourceRoot.IsDriveRoot(source), Is.EqualTo(expected));
    }

    [TestCase(@"\\server\share\data", "data")]
    [TestCase(@"D:\Docs\", "Docs")]
    [TestCase("Docs", "Docs")]
    public void GetFolderName(string source, string expected)
    {
        Assert.That(SourceRoot.GetFolderName(source), Is.EqualTo(expected));
    }

    [Test]
    public void StoredRootNamesOfAWholeDriveAreItsTopLevelFoldersInTheBackup()
    {
        string[] backupFolders = [@"D:\Photos", @"d:\Music", @"D:\Work\Docs", @"E:\Videos", ""];

        Assert.That(SourceRoot.GetStoredRootNames(@"D:\", backupFolders), Is.EqualTo(new[] { "Photos", "Music" }));
        Assert.That(SourceRoot.GetStoredRootNames(@"D:\Work\Docs", []), Is.EqualTo(new[] { "Docs" }));
        Assert.That(SourceRoot.GetStoredRootNames(@"D:\Docs\", []), Is.Empty);
    }

    [Test]
    public void FindCollisionsGroupsFoldersWithTheSameNameIgnoringCase()
    {
        var collisions = SourceRoot.FindCollisions([@"B:\Eigene Bilder", @"D:\Docs", @"E:\eigene bilder"]);

        Assert.That(collisions, Has.Count.EqualTo(1));
        Assert.That(collisions[0], Is.EqualTo(new[] { @"B:\Eigene Bilder", @"E:\eigene bilder" }));
    }

    [Test]
    public void FindCollisionsUsesTheRootTheBackupStores()
    {
        // BackupJob stores below Path.GetFileName(source), which is empty with a trailing separator.
        var collisions = SourceRoot.FindCollisions([@"B:\Eigene Bilder\", @"D:\Docs\", @"E:\Eigene Bilder"]);

        Assert.That(collisions, Has.Count.EqualTo(1));
        Assert.That(collisions[0], Is.EqualTo(new[] { @"B:\Eigene Bilder\", @"D:\Docs\" }));
    }

    [Test]
    public void FindCollisionsIgnoresTheSameFolderListedTwice()
    {
        Assert.That(SourceRoot.FindCollisions([@"B:\Eigene Bilder", @"b:\eigene bilder"]), Is.Empty);
    }

    [Test]
    public void OriginalFolderCandidatesMatchNamedSourceAndWholeDrive()
    {
        var candidates = SourceRoot.GetOriginalFolderCandidates([@"D:\Docs", @"E:\"], @"\Docs\Letters\");

        Assert.That(candidates, Is.EqualTo(new[] { @"D:\Docs\Letters", @"E:\Docs\Letters" }));
    }

    [Test]
    public void OriginalFolderCandidatesAreEmptyForUnknownRoot()
    {
        Assert.That(SourceRoot.GetOriginalFolderCandidates([@"D:\Docs"], @"\Other\"), Is.Empty);
        Assert.That(SourceRoot.GetOriginalFolderCandidates([@"D:\Docs"], @"\"), Is.Empty);
    }
}
