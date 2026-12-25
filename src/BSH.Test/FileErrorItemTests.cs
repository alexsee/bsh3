// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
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

    [TestCase("locked", @"C:\source\apple.txt, locked")]
    [TestCase("", @"C:\source\apple.txt")]
    public void ToString_ReadsPathAndProblemForScreenReaders(string problem, string expected)
    {
        Assert.That(new FileErrorItem(@"C:\source\apple.txt", problem).ToString(), Is.EqualTo(expected));
    }

    [Test]
    public void JobErrorsShowThePathAndTheInnerMessage()
    {
        var file = new FileTableRow { FileRoot = @"C:\source", FilePath = @"\", FileName = "apple.txt" };

        var items = PresentationService.CreateFileErrorItems(
        [
            new FileExceptionEntry { File = file, Exception = new FileNotProcessedException(new IOException("locked")) },
            new FileExceptionEntry { Exception = new IOException("no connection") },
        ]);

        Assert.That(items.Select(item => (item.File, item.Problem)), Is.EqualTo(new[]
        {
            ("Status_Errors_WholeOperation".GetLocalizedOrKey(), "no connection"),
            (@"C:\source\apple.txt", "locked"),
        }));
    }

    [Test]
    public void StoredFailedFilesAreSortedByPath()
    {
        var result = new LastBackupResult
        {
            FailedFiles =
            [
                new LastBackupFailedFile { Path = @"C:\source\zeta.txt", Message = "locked" },
                new LastBackupFailedFile { Path = @"C:\source\nested\ant.txt", Message = "denied" },
            ]
        };

        var items = PresentationService.CreateFileErrorItems(result);

        Assert.That(items.Select(item => (item.File, item.Problem)), Is.EqualTo(new[]
        {
            (@"C:\source\nested\ant.txt", "denied"),
            (@"C:\source\zeta.txt", "locked"),
        }));
    }

    [Test]
    public async Task NoDialogOpensWithoutErrors()
    {
        // Tests cannot create the main window, so opening a dialog would throw.
        var presentation = new PresentationService(null, null, null);

        await presentation.ShowFileExceptionsAsync([], ActionType.Backup);
        await presentation.ShowLastBackupFailedFilesAsync(new LastBackupResult());
    }
}
