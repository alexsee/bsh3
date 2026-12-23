// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Main;
using NUnit.Framework;

namespace BSH.Test;

[Apartment(ApartmentState.STA)]
public class LegacyErrorDialogTests
{
    [TestCase(ActionType.Backup, "en", "Errors during backup")]
    [TestCase(ActionType.Restore, "en", "Errors during restore")]
    [TestCase(ActionType.Delete, "en", "Errors while deleting")]
    [TestCase(ActionType.Modify, "en", "Errors while changing backups")]
    [TestCase(ActionType.Check, "en", "Errors occurred")]
    [TestCase(ActionType.Backup, "de", "Fehler bei der Sicherung")]
    [TestCase(ActionType.Restore, "de", "Fehler bei der Wiederherstellung")]
    [TestCase(ActionType.Delete, "de", "Fehler beim Löschen")]
    [TestCase(ActionType.Modify, "de", "Fehler beim Ändern der Sicherungen")]
    [TestCase(ActionType.Check, "de", "Es sind Fehler aufgetreten")]
    public void TitleFitsTheAction(ActionType action, string culture, string expectedTitle)
    {
        WithUICulture(culture, () =>
        {
            using var dialog = StatusController.CreateExceptionDialog([], action);

            Assert.That(dialog.Label2.Text, Is.EqualTo(expectedTitle));
        });
    }

    [TestCase("en", "Entire operation", "The database on the backup medium could not be updated.")]
    [TestCase("de", "Gesamter Vorgang", "Die Datenbank auf dem Sicherungsmedium konnte nicht aktualisiert werden.")]
    public void EntryWithoutFileShowsReadableDatabaseError(string culture, string expectedItem, string expectedMessage)
    {
        WithUICulture(culture, () =>
        {
            using var dialog = StatusController.CreateExceptionDialog(
                [new FileExceptionEntry { Exception = new DatabaseFileNotUpdatedException() }], ActionType.Delete);

            Assert.That(dialog.lvFiles.Items, Has.Count.EqualTo(1));
            Assert.That(dialog.lvFiles.Items[0].Text, Is.EqualTo(expectedItem));
            Assert.That(dialog.lvFiles.Items[0].SubItems[1].Text, Does.StartWith(expectedMessage));
        });
    }

    [Test]
    public void EntryWithFileShowsPathAndInnerError()
    {
        var file = new FileTableRow { FileRoot = @"C:\data", FilePath = "\\", FileName = "a.txt" };
        using var dialog = StatusController.CreateExceptionDialog(
            [new FileExceptionEntry { File = file, Exception = new FileNotProcessedException(new IOException("locked")) }],
            ActionType.Backup);

        Assert.That(dialog.lvFiles.Items[0].Text, Is.EqualTo(file.FileNamePath()));
        Assert.That(dialog.lvFiles.Items[0].SubItems[1].Text, Is.EqualTo("locked"));
    }

    [TestCase(1, false)]
    [TestCase(400, true)]
    public void ProblemColumnWidensOnlyForLongMessages(int messageLength, bool expectWider)
    {
        using var dialog = StatusController.CreateExceptionDialog(
            [new FileExceptionEntry { Exception = new IOException(new string('x', messageLength)) }], ActionType.Delete);
        var initialWidth = dialog.ColumnHeader2.Width;

        dialog.Show();
        Application.DoEvents();

        Assert.That(dialog.ColumnHeader2.Width > initialWidth, Is.EqualTo(expectWider));
    }

    private static void WithUICulture(string culture, Action action)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
