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

public class FileErrorReportTests
{
    private static readonly IOException SharingViolation = new("locked", unchecked((int)0x80070020));

    [Test]
    public void GroupsFilesByReasonAndSortsThemByPath()
    {
        var report = new FileErrorReport(ActionType.Backup,
        [
            new FileErrorItem(@"C:\source\odd.txt", "odd error", FileErrorReason.Other),
            new FileErrorItem(@"C:\source\zeta-last.txt", "locked", FileErrorReason.InUse),
            new FileErrorItem(@"C:\source\private.txt", "denied", FileErrorReason.AccessDenied),
            new FileErrorItem(@"C:\source\nested\ant-nested.txt", "locked", FileErrorReason.InUse),
            new FileErrorItem(@"C:\source\Mango.txt", "locked", FileErrorReason.InUse),
        ]);

        Assert.That(report.Groups.Select(group => group.Title), Is.EqualTo(new[]
        {
            "Status_FileError_InUse_Title".GetLocalizedOrKey(),
            "Status_FileError_AccessDenied_Title".GetLocalizedOrKey(),
            "Status_FileError_Other_Title".GetLocalizedOrKey(),
        }));
        Assert.That(report.Groups[0].Select(item => item.Name), Is.EqualTo(new[] { "Mango.txt", "ant-nested.txt", "zeta-last.txt" }));
        Assert.That(report.Groups[0][1].Folder, Is.EqualTo(@"C:\source\nested"));
    }

    [Test]
    public void RowShowsTheMessageOnlyIfTheGroupDoesNotExplainIt()
    {
        Assert.That(new FileErrorItem(@"C:\a.txt", "locked", FileErrorReason.InUse).RowMessage, Is.Empty);
        Assert.That(new FileErrorItem(@"C:\a.txt", "odd error", FileErrorReason.Other).RowMessage, Is.EqualTo("odd error"));
        Assert.That(new FileErrorItem(null, "no connection", FileErrorReason.DeviceUnavailable).RowMessage, Is.EqualTo("no connection"));
    }

    [TestCase(@"C:\source\nested\", "nested", @"C:\source")]
    [TestCase(@"D:\", @"D:\", "")]
    public void UnreadableFoldersHaveAName(string path, string name, string folder)
    {
        var item = new FileErrorItem(path, "denied", FileErrorReason.AccessDenied);

        Assert.That(item.Name, Is.EqualTo(name));
        Assert.That(item.Folder, Is.EqualTo(folder));
    }

    [Test]
    public void ErrorsOfTheWholeJobComeFirst()
    {
        var file = new FileTableRow { FileRoot = @"C:\source", FilePath = @"\", FileName = "apple.txt" };

        var items = PresentationService.CreateFileErrorItems(
        [
            new FileExceptionEntry { File = file, Exception = new FileNotProcessedException(SharingViolation) },
            new FileExceptionEntry { Exception = new IOException("no connection") },
        ]);
        var report = new FileErrorReport(ActionType.Backup, items);

        Assert.That(report.Title, Is.EqualTo("Status_FailedFiles_Backup_Title".GetLocalizedOrKey()));
        Assert.That(report.Groups[0].Title, Is.EqualTo("Status_FileError_WholeOperation_Title".GetLocalizedOrKey()));
        Assert.That(report.Groups[0].Single().ToString(), Is.EqualTo("no connection"));
        Assert.That(report.Groups[1].Title, Is.EqualTo("Status_FileError_InUse_Title".GetLocalizedOrKey()));
        Assert.That(report.Groups[1].Single().ToString(), Is.EqualTo(@"C:\source\apple.txt"));
    }

    [Test]
    public void WithoutFailedFilesTheTextDoesNotMentionFiles()
    {
        var report = new FileErrorReport(ActionType.Delete, [new FileErrorItem(null, "no connection", FileErrorReason.Other)]);

        Assert.That(report.Title, Is.EqualTo("Status_Errors_Delete_Title".GetLocalizedOrKey()));
        Assert.That(report.Explanation, Is.Empty);
    }

    [Test]
    public void StoredResultKeepsTheReasonAndCountsHiddenFiles()
    {
        var stored = new LastBackupResult
        {
            FailedFileCount = 3,
            FailedFiles = [new LastBackupFailedFile { Path = @"C:\source\a.txt", Message = "locked", Reason = FileErrorReason.InUse }]
        };

        var result = LastBackupResult.FromJson(stored.ToJson());
        var report = new FileErrorReport(ActionType.Backup, PresentationService.CreateFileErrorItems(result), result.FailedFileCount);

        Assert.That(report.Groups.Single().Title, Is.EqualTo("Status_FileError_InUse_Title".GetLocalizedOrKey()));
        Assert.That(report.Footer, Is.Not.Empty);
    }

    [Test]
    public void ResultStoredByAnOlderReleaseShowsItsMessage()
    {
        var result = LastBackupResult.FromJson("""{"FailedFileCount":1,"FailedFiles":[{"Path":"C:\\a.txt","Message":"not copied"}]}""");

        var item = PresentationService.CreateFileErrorItems(result).Single();

        Assert.That(item.Reason, Is.EqualTo(FileErrorReason.Other));
        Assert.That(item.RowMessage, Is.EqualTo("not copied"));
    }

    [Test]
    public void CopiedTextContainsPathAndOriginalMessage()
    {
        var report = new FileErrorReport(ActionType.Backup,
            [new FileErrorItem(@"C:\source\a.txt", "locked", FileErrorReason.InUse)], totalFileCount: 2);

        var text = report.ToText();

        Assert.That(text, Does.Contain(@"C:\source\a.txt - locked"));
        Assert.That(text, Does.Contain(report.Footer));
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
