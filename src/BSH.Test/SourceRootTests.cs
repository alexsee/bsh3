// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Utils;
using BSH.Test.Helpers;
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
        source = TestPath.Native(source);

        Assert.That(SourceRoot.IsDriveRoot(source), Is.EqualTo(expected));
    }

    [TestCase(@"\\server\share\data", "data")]
    [TestCase(@"D:\Docs\", "Docs")]
    [TestCase("Docs", "Docs")]
    public void GetFolderName(string source, string expected)
    {
        source = TestPath.Native(source);
        expected = TestPath.Native(expected);

        Assert.That(SourceRoot.GetFolderName(source), Is.EqualTo(expected));
    }

    [Test]
    public void StoredRootNamesOfAWholeDriveAreItsTopLevelFoldersInTheBackup()
    {
        string[] backupFolders = [TestPath.Native(@"D:\Photos"), TestPath.Native(@"d:\Music"), TestPath.Native(@"D:\Work\Docs"), TestPath.Native(@"E:\Videos"), ""];

        Assert.That(SourceRoot.GetStoredRootNames(TestPath.Native(@"D:\"), backupFolders), Is.EqualTo(new[] { "Photos", "Music" }));
        Assert.That(SourceRoot.GetStoredRootNames(TestPath.Native(@"D:\Work\Docs"), []), Is.EqualTo(new[] { "Docs" }));
        Assert.That(SourceRoot.GetStoredRootNames(TestPath.Native(@"D:\Docs\"), []), Is.Empty);
    }

    [Test]
    public void FindCollisionsGroupsFoldersWithTheSameNameIgnoringCase()
    {
        var collisions = SourceRoot.FindCollisions([TestPath.Native(@"B:\Eigene Bilder"), TestPath.Native(@"D:\Docs"), TestPath.Native(@"E:\eigene bilder")]);

        Assert.That(collisions, Has.Count.EqualTo(1));
        Assert.That(collisions[0], Is.EqualTo(new[] { TestPath.Native(@"B:\Eigene Bilder"), TestPath.Native(@"E:\eigene bilder") }));
    }

    [Test]
    public void FindCollisionsUsesTheRootTheBackupStores()
    {
        // BackupJob stores below Path.GetFileName(source), which is empty with a trailing separator.
        var collisions = SourceRoot.FindCollisions([TestPath.Native(@"B:\Eigene Bilder\"), TestPath.Native(@"D:\Docs\"), TestPath.Native(@"E:\Eigene Bilder")]);

        Assert.That(collisions, Has.Count.EqualTo(1));
        Assert.That(collisions[0], Is.EqualTo(new[] { TestPath.Native(@"B:\Eigene Bilder\"), TestPath.Native(@"D:\Docs\") }));
    }

    [Test]
    public void FindCollisionsIgnoresTheSameFolderListedTwice()
    {
        Assert.That(SourceRoot.FindCollisions([TestPath.Native(@"B:\Eigene Bilder"), TestPath.Native(@"b:\eigene bilder")]), Is.Empty);
    }

    [Test]
    public void OriginalFolderCandidatesMatchNamedSourceAndWholeDrive()
    {
        var candidates = SourceRoot.GetOriginalFolderCandidates([TestPath.Native(@"D:\Docs"), TestPath.Native(@"E:\")], TestPath.Native(@"\Docs\Letters\"));

        Assert.That(candidates, Is.EqualTo(new[] { TestPath.Native(@"D:\Docs\Letters"), TestPath.Native(@"E:\Docs\Letters") }));
    }

    [Test]
    public void OriginalFolderCandidatesAreEmptyForUnknownRoot()
    {
        Assert.That(SourceRoot.GetOriginalFolderCandidates([TestPath.Native(@"D:\Docs")], TestPath.Native(@"\Other\")), Is.Empty);
        Assert.That(SourceRoot.GetOriginalFolderCandidates([TestPath.Native(@"D:\Docs")], TestPath.Native(@"\")), Is.Empty);
    }
}
