// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers the hardened <see cref="RestoreJob"/> destination mapping,
/// including unmatched source roots (no <c>NullReferenceException</c>),
/// whole-drive sources, and sources that share a stored root (#787).
/// </summary>
public class RestoreJobDestinationTests
{
    [Test]
    public void MultiDestinationFallsBackToFirstDestinationForUnknownRoot()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"D:\Dest", @"E:\Other" },
            @"\Unknown\file");

        Assert.That(result, Is.EqualTo(@"D:\Dest\Unknown\file" + Path.DirectorySeparatorChar));
    }

    [Test]
    public void MultiDestinationRemapsKnownSourceRoot()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"D:\Data\A", @"D:\Data\B" },
            @"\A\sub");

        Assert.That(result, Is.EqualTo(@"D:\Data\A\sub" + Path.DirectorySeparatorChar));
    }

    [Test]
    public void SingleWholeDriveSourceKeepsTopLevelFolder()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"B:\" },
            @"\Eigene Bilder\RAW\");

        Assert.That(result, Is.EqualTo(@"B:\Eigene Bilder\RAW\"));
    }

    [Test]
    public void WholeDriveSourceRestoresNextToNamedSource()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"D:\Data\A", @"B:\" },
            @"\Eigene Bilder\RAW\");

        Assert.That(result, Is.EqualTo(@"B:\Eigene Bilder\RAW\"));
    }

    [Test]
    public void SingleNamedSourceStripsStoredRootEvenWhenRenamed()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"D:\Renamed" },
            @"\Original\sub\");

        Assert.That(result, Is.EqualTo(@"D:\Renamed\sub\"));
    }

    [TestCase(@"B:\Eigene Bilder", @"E:\Eigene Bilder", TestName = "SameNamedSourcesAreAmbiguous")]
    [TestCase(@"B:\", @"E:\", TestName = "TwoWholeDriveSourcesAreAmbiguous")]
    [TestCase(@"B:\", @"E:\Eigene Bilder", TestName = "WholeDriveAndSameNamedSourceAreAmbiguous")]
    public void AmbiguousOriginalLocationIsRejected(string first, string second)
    {
        var exception = Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(
            new List<string> { first, second },
            @"\Eigene Bilder\RAW\"));

        var ambiguous = exception.InnerException as AmbiguousRestoreLocationException;
        Assert.That(ambiguous, Is.Not.Null);
        Assert.That(ambiguous.Candidates, Is.EquivalentTo(new[] { @"B:\Eigene Bilder\RAW", @"E:\Eigene Bilder\RAW" }));
    }

    [Test]
    public void ChosenDestinationStripsStoredRootForSameNamedSources()
    {
        var result = InvokeGetFileDestination(
            new List<string> { @"D:\Restore" },
            @"\Eigene Bilder\RAW\",
            toOriginalLocation: false);

        Assert.That(result, Is.EqualTo(@"D:\Restore\RAW\"));
    }

    [Test]
    public void NullArgumentsAreRejected()
    {
        Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(null!, @"\A\"));
        Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(new List<string> { @"D:\Dest" }, null!));
    }

    private static string InvokeGetFileDestination(List<string> destFolders, string fileDest, bool toOriginalLocation = true)
    {
        var method = typeof(RestoreJob).GetMethod("GetFileDestination", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);

        return (string)method.Invoke(null, [destFolders, toOriginalLocation, fileDest]);
    }
}
