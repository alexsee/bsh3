// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class UnusedCodeTests
{
    private static readonly string[] UsedElsewhere =
    [
        // Tests need a clean cache. The product offers no other way to get one.
        "BSH.Main.Utils.BrowserFileIcons.ResetCache",

        // SmartPreview is a program of its own and not part of the test output.
        "Manoli.Utils.CSharpFormat.SourceFormat.FormatCode",
        "SimplePsd.CPSD.GetHBitmap",
        "SimplePsd.CPSD.Load",
    ];

    [Test]
    public void EveryMethodIsCalled()
    {
        string[] assemblies = ["BSH.Engine", "BSH.Controls", "BSH.Main", "BSH.MainApp", "BSH.Service", "BSH.Service.Shared"];
        var files = assemblies.Select(name => Path.Combine(TestContext.CurrentContext.TestDirectory, name + ".dll"));

        var unused = UnusedMethodFinder.Find(files).Except(UsedElsewhere);

        Assert.That(string.Join(Environment.NewLine, unused), Is.Empty, "Remove these methods, or call them.");
    }

    [Test]
    public void AnUncalledMethodIsReported()
    {
        var unused = UnusedMethodFinder.Find([typeof(UnusedCodeTests).Assembly.Location]);

        Assert.That(unused, Does.Contain("BSH.Test.UnusedCodeTests.NeverCalled"));
        Assert.That(unused, Does.Not.Contain("BSH.Test.Helpers.UnusedMethodFinder.Find"));
    }

    internal static void NeverCalled()
    {
    }
}
