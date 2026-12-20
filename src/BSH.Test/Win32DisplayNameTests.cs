// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics;
using System.IO;
using Brightbits.BSH.Engine;
using NUnit.Framework;

namespace BSH.Test;

public class Win32DisplayNameTests
{
    private string root;

    [SetUp]
    public void SetUp()
    {
        root = Path.Combine(Path.GetTempPath(), "bsh-display-name-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
    }

    [TearDown]
    public void TearDown()
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        foreach (var directory in Directory.GetDirectories(root))
        {
            var attributes = File.GetAttributes(directory);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(directory);
                continue;
            }

            File.SetAttributes(directory, FileAttributes.Normal);
        }

        Directory.Delete(root, true);
    }

    [Test]
    public void OrdinaryFolderDoesNotNeedShellDisplayNameLookup()
    {
        var folder = Path.Combine(root, "plain");
        Directory.CreateDirectory(folder);

        Assert.That(Win32Stuff.DirectoryMayHaveAlternateDisplayName(folder), Is.False);
        Assert.That(Win32Stuff.GetDisplayName(folder), Is.EqualTo("plain"));
    }

    [Test]
    public void DesktopIniFolderNeedsShellDisplayNameLookup()
    {
        var folder = Path.Combine(root, "PlainFolder");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "desktop.ini"), "[.ShellClassInfo]\r\nLocalizedResourceName=Localized Folder Name\r\n");
        File.SetAttributes(Path.Combine(folder, "desktop.ini"), FileAttributes.Hidden | FileAttributes.System);
        File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.ReadOnly);

        Assert.That(Win32Stuff.DirectoryMayHaveAlternateDisplayName(folder), Is.True);
        Assert.That(Win32Stuff.GetDisplayName(folder), Is.EqualTo("Localized Folder Name"));
    }

    [Test]
    public void JunctionNeedsShellDisplayNameLookup()
    {
        var target = Path.Combine(root, "target");
        var junction = Path.Combine(root, "junction");
        Directory.CreateDirectory(target);

        var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start);
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.EqualTo(0), process.StandardError.ReadToEnd());

        Assert.That(Win32Stuff.DirectoryMayHaveAlternateDisplayName(junction), Is.True);
    }

    [Test]
    public void MissingFolderFallsBackToShellDisplayNameLookup()
    {
        var missing = Path.Combine(root, "missing");

        Assert.That(Win32Stuff.DirectoryMayHaveAlternateDisplayName(missing), Is.True);
    }
}
