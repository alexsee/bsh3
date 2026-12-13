// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using BSH.MainApp.Helpers;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// "C:" is drive-relative: it resolves to the current directory on C:. The drive the
/// process works on must still count as a drive root (#787).
/// </summary>
public class PathRulesTests
{
    [Test]
    public void DriveOfCurrentDirectoryIsDriveRoot()
    {
        var driveRoot = GetCurrentDriveRootWithNonRootCurrentDirectory();

        Assert.That(PathRules.IsDriveRoot(driveRoot), Is.True);
        Assert.That(PathRules.IsDriveRoot(driveRoot.TrimEnd('\\')), Is.True);
    }

    [Test]
    public void NormalizingDriveRootKeepsTheSeparator()
    {
        var driveRoot = GetCurrentDriveRootWithNonRootCurrentDirectory();

        Assert.That(PathRules.TryNormalizeFolderPath(driveRoot, out var normalized), Is.True);
        Assert.That(normalized, Is.EqualTo(driveRoot));
        Assert.That(PathRules.TryNormalizeFolderPath(driveRoot.TrimEnd('\\'), out normalized), Is.True);
        Assert.That(normalized, Is.EqualTo(driveRoot));
    }

    [Test]
    public void NormalizingFolderTrimsTrailingSeparator()
    {
        Assert.That(PathRules.TryNormalizeFolderPath(@"D:\Data\Photos\", out var normalized), Is.True);
        Assert.That(normalized, Is.EqualTo(@"D:\Data\Photos"));
        Assert.That(PathRules.IsDriveRoot(normalized), Is.False);
    }

    private static string GetCurrentDriveRootWithNonRootCurrentDirectory()
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var driveRoot = Path.GetPathRoot(currentDirectory)!;
        Assume.That(driveRoot, Has.Length.EqualTo(3), "The current directory is not on a lettered drive.");
        Assume.That(currentDirectory.TrimEnd('\\'), Is.Not.EqualTo(driveRoot.TrimEnd('\\')), "The current directory is the drive root.");
        return driveRoot;
    }
}
