// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using BSH.Test.Helpers;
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
            new List<string> { TestPath.Native(@"D:\Dest"), TestPath.Native(@"E:\Other") },
            TestPath.Native(@"\Unknown\file"));

        Assert.That(result, Is.EqualTo(TestPath.Native(@"D:\Dest\Unknown\file") + Path.DirectorySeparatorChar));
    }

    [Test]
    public void MultiDestinationRemapsKnownSourceRoot()
    {
        var result = InvokeGetFileDestination(
            new List<string> { TestPath.Native(@"D:\Data\A"), TestPath.Native(@"D:\Data\B") },
            TestPath.Native(@"\A\sub"));

        Assert.That(result, Is.EqualTo(TestPath.Native(@"D:\Data\A\sub") + Path.DirectorySeparatorChar));
    }

    [Test]
    public void SingleWholeDriveSourceKeepsTopLevelFolder()
    {
        var result = InvokeGetFileDestination(
            new List<string> { TestPath.Native(@"B:\") },
            TestPath.Native(@"\Eigene Bilder\RAW\"));

        Assert.That(result, Is.EqualTo(TestPath.Native(@"B:\Eigene Bilder\RAW\")));
    }

    [Test]
    public void WholeDriveSourceRestoresNextToNamedSource()
    {
        var result = InvokeGetFileDestination(
            new List<string> { TestPath.Native(@"D:\Data\A"), TestPath.Native(@"B:\") },
            TestPath.Native(@"\Eigene Bilder\RAW\"));

        Assert.That(result, Is.EqualTo(TestPath.Native(@"B:\Eigene Bilder\RAW\")));
    }

    [Test]
    public void SingleNamedSourceStripsStoredRootEvenWhenRenamed()
    {
        var result = InvokeGetFileDestination(
            new List<string> { TestPath.Native(@"D:\Renamed") },
            TestPath.Native(@"\Original\sub\"));

        Assert.That(result, Is.EqualTo(TestPath.Native(@"D:\Renamed\sub\")));
    }

    [TestCase(@"B:\Eigene Bilder", @"E:\Eigene Bilder", TestName = "SameNamedSourcesAreAmbiguous")]
    [TestCase(@"B:\", @"E:\", TestName = "TwoWholeDriveSourcesAreAmbiguous")]
    [TestCase(@"B:\", @"E:\Eigene Bilder", TestName = "WholeDriveAndSameNamedSourceAreAmbiguous")]
    public void AmbiguousOriginalLocationIsRejected(string first, string second)
    {
        first = TestPath.Native(first);
        second = TestPath.Native(second);

        var exception = Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(
            new List<string> { first, second },
            TestPath.Native(@"\Eigene Bilder\RAW\")));

        var ambiguous = exception.InnerException as AmbiguousRestoreLocationException;
        Assert.That(ambiguous, Is.Not.Null);
        Assert.That(ambiguous.Candidates, Is.EquivalentTo(new[] { TestPath.Native(@"B:\Eigene Bilder\RAW"), TestPath.Native(@"E:\Eigene Bilder\RAW") }));
    }

    [Test]
    public void ChosenDestinationStripsStoredRootForSameNamedSources()
    {
        var result = InvokeGetFileDestination(
            new List<string> { TestPath.Native(@"D:\Restore") },
            TestPath.Native(@"\Eigene Bilder\RAW\"),
            toOriginalLocation: false);

        Assert.That(result, Is.EqualTo(TestPath.Native(@"D:\Restore\RAW\")));
    }

    [Test]
    public void NullArgumentsAreRejected()
    {
        Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(null!, TestPath.Native(@"\A\")));
        Assert.Throws<TargetInvocationException>(() => InvokeGetFileDestination(new List<string> { TestPath.Native(@"D:\Dest") }, null!));
    }

    private static string InvokeGetFileDestination(List<string> destFolders, string fileDest, bool toOriginalLocation = true)
    {
        var method = typeof(RestoreJob).GetMethod("GetFileDestination", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);

        return (string)method.Invoke(null, [destFolders, toOriginalLocation, fileDest]);
    }
}
