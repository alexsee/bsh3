// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using NUnit.Framework;

namespace BSH.Test;

public class FileErrorItemTests
{
    [Test]
    public void CreateSorted_OrdersByFullPathInsteadOfFolderWalkOrder()
    {
        var items = FileErrorItem.CreateSorted(
        [
            (@"C:\source\apple.txt", "locked"),
            (@"C:\source\Mango.txt", "locked"),
            (@"C:\source\zeta-last.txt", "locked"),
            (@"C:\source\nested\yak-nested.txt", "locked"),
            (@"C:\source\nested\ant-nested.txt", "denied"),
        ]);

        Assert.That(items.Select(item => item.File), Is.EqualTo(new[]
        {
            @"C:\source\apple.txt",
            @"C:\source\Mango.txt",
            @"C:\source\nested\ant-nested.txt",
            @"C:\source\nested\yak-nested.txt",
            @"C:\source\zeta-last.txt",
        }));
        Assert.That(items[2].Problem, Is.EqualTo("denied"));
    }

    [TestCase(null)]
    [TestCase("")]
    public void CreateSorted_PutsErrorsOfTheWholeJobFirst(string? path)
    {
        var items = FileErrorItem.CreateSorted([(@"C:\source\apple.txt", "locked"), (path, "database error")]);

        Assert.That(items[0].File, Is.EqualTo("Status_Errors_WholeOperation".GetLocalizedOrKey()));
        Assert.That(items[0].Problem, Is.EqualTo("database error"));
        Assert.That(items[1].File, Is.EqualTo(@"C:\source\apple.txt"));
    }
}
