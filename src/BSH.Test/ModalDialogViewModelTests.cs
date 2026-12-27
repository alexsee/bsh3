// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using BSH.MainApp.Windows;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

[TestFixture]
public class ModalDialogViewModelTests
{
    [Test]
    public void OverwriteFiles_ShowReadableValuesForBackupAndCurrentFile()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var viewModel = new RequestFileOverwriteViewModel();
            var localFile = new FileTableRow { FileName = "a.txt", FileSize = 1536, FileDateModified = new DateTime(2026, 5, 30, 16, 0, 42) };
            var remoteFile = new FileTableRow { FileName = "a.txt", FileSize = 5 * 1024 * 1024, FileDateModified = new DateTime(2026, 5, 29, 8, 15, 7) };

            viewModel.SetFiles(localFile, remoteFile);

            Assert.That(viewModel.FileName, Is.EqualTo("a.txt"));
            Assert.That(viewModel.BackupFileSize, Is.EqualTo("5 MB"));
            Assert.That(viewModel.BackupLastModified, Is.EqualTo("29.05.2026 08:15:07"));
            Assert.That(viewModel.CurrentFileSize, Is.EqualTo("1,5 KB"));
            Assert.That(viewModel.CurrentLastModified, Is.EqualTo("30.05.2026 16:00:42"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [TestCase(true, 5000, 1000, true)]
    [TestCase(true, 0, 1000, false)]
    [TestCase(true, 5000, 0, false)]
    [TestCase(true, 1000, 5000, false)]
    [TestCase(false, 5000, 1000, false)]
    public void InsufficientDiskSpace_ShowsSizesOnlyWhenTheyExplainTheError(bool locationFull, long required, long free, bool expected)
    {
        var viewModel = new InsufficientDiskSpaceViewModel(new DiskSpaceShortage(locationFull, required, free));

        Assert.That(viewModel.HasSizes, Is.EqualTo(expected));
        Assert.That(viewModel.IsBackupLocationFull, Is.EqualTo(locationFull));
    }

    [Test]
    public async Task InsufficientDiskSpace_OnlyManageBackupsOpensTheBackups()
    {
        var shortage = new DiskSpaceShortage(true, 5000, 1000);
        var manage = new InsufficientDiskSpaceViewModel(shortage);
        var close = new InsufficientDiskSpaceViewModel(shortage);

        manage.ManageBackupsCommand.Execute(null);
        close.CloseCommand.Execute(null);

        Assert.That(await manage.TaskCompletionSource.Task, Is.True);
        Assert.That(await close.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task ChangeBackupFolder_EachChoiceCompletesWithItsAnswer()
    {
        var move = new ChangeBackupFolderViewModel(@"D:\Backups", @"E:\New");
        var use = new ChangeBackupFolderViewModel(@"D:\Backups", @"E:\New");
        var cancel = new ChangeBackupFolderViewModel(@"D:\Backups", @"E:\New");

        move.MoveBackupsCommand.Execute(null);
        use.UseFolderCommand.Execute(null);
        cancel.CancelCommand.Execute(null);

        Assert.That(await move.TaskCompletionSource.Task, Is.EqualTo(BackupFolderChange.MoveBackups));
        Assert.That(await use.TaskCompletionSource.Task, Is.EqualTo(BackupFolderChange.UseFolder));
        Assert.That(await cancel.TaskCompletionSource.Task, Is.EqualTo(BackupFolderChange.None));
    }

    [Test]
    public async Task OverwriteCommand_CompletesWaitWithOverwrite()
    {
        var viewModel = new RequestFileOverwriteViewModel();

        viewModel.OverwriteFileCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(RequestOverwriteResult.Overwrite));
    }

    [Test]
    public async Task SkipCommand_CompletesWaitWithNoOverwrite()
    {
        var viewModel = new RequestFileOverwriteViewModel();

        viewModel.SkipFileCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(RequestOverwriteResult.NoOverwrite));
    }

    [Test]
    public async Task CancelCommand_CompletesWaitWithNone()
    {
        var viewModel = new RequestFileOverwriteViewModel();

        viewModel.CancelCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(RequestOverwriteResult.None));
    }

    [Test]
    public async Task OverwriteWindowClosed_HasSameOutcomeAsCancel()
    {
        var viewModel = new RequestFileOverwriteViewModel();

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(RequestOverwriteResult.None));
    }

    [Test]
    public async Task OverwriteWindowClosed_AfterCancel_StillCompletesWait()
    {
        var viewModel = new RequestFileOverwriteViewModel();

        viewModel.CancelCommand.Execute(null);
        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(RequestOverwriteResult.None));
    }

    [Test]
    public async Task NewBackupWindowClosed_CompletesWaitAsCanceled()
    {
        var viewModel = new NewBackupViewModel(new FakeConfigurationManager());

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task NewBackupWindowClosed_AfterCancel_StillCompletesWait()
    {
        var viewModel = new NewBackupViewModel(new FakeConfigurationManager());

        viewModel.CancelCommand.Execute(null);
        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public void NewBackup_SelectsAllSourceFoldersByDefault()
    {
        var viewModel = CreateNewBackupViewModel(@"C:\Documents|D:\Photos");

        Assert.That(viewModel.HasSourceFolders, Is.True);
        Assert.That(viewModel.SelectedSourceFolders, Is.EqualTo(@"C:\Documents|D:\Photos"));
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.True);
    }

    [Test]
    public void NewBackup_ExcludesDeselectedSourceFolders()
    {
        var viewModel = CreateNewBackupViewModel(@"C:\Documents|D:\Photos|E:\Music");

        viewModel.SourceFolders[1].IsSelected = false;

        Assert.That(viewModel.SelectedSourceFolders, Is.EqualTo(@"C:\Documents|E:\Music"));
    }

    [Test]
    public void NewBackup_CannotStartWithoutASelectedSourceFolder()
    {
        var viewModel = CreateNewBackupViewModel(@"C:\Documents|D:\Photos");
        var notifications = 0;
        viewModel.StartBackupCommand.CanExecuteChanged += (_, _) => notifications++;

        viewModel.SourceFolders[0].IsSelected = false;
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.True);

        viewModel.SourceFolders[1].IsSelected = false;
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.False);

        viewModel.SourceFolders[0].IsSelected = true;
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.True);
        Assert.That(notifications, Is.EqualTo(3));
    }

    [Test]
    public void NewBackup_WithoutConfiguredSourceFolders_LetsTheEngineReportIt()
    {
        var viewModel = CreateNewBackupViewModel("");

        Assert.That(viewModel.HasSourceFolders, Is.False);
        Assert.That(viewModel.SelectedSourceFolders, Is.Empty);
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.True);
    }

    [Test]
    public void NewBackup_SelectAllReflectsAndChangesEverySourceFolder()
    {
        var viewModel = CreateNewBackupViewModel(string.Join("|", Enumerable.Range(1, 50).Select(i => $@"C:\Folder{i}")));
        Assert.That(viewModel.AreAllSourceFoldersSelected, Is.True);

        viewModel.SourceFolders[10].IsSelected = false;
        Assert.That(viewModel.AreAllSourceFoldersSelected, Is.Null);

        viewModel.AreAllSourceFoldersSelected = null;
        Assert.That(viewModel.SourceFolders.Count(folder => folder.IsSelected), Is.EqualTo(49));

        var changes = new List<string>();
        viewModel.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        viewModel.AreAllSourceFoldersSelected = false;
        Assert.That(viewModel.SelectedSourceFolders, Is.Empty);
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.False);
        Assert.That(changes, Is.EqualTo(new[]
        {
            nameof(NewBackupViewModel.AreAllSourceFoldersSelected),
            nameof(NewBackupViewModel.SourceFolderSelectionText)
        }));

        viewModel.AreAllSourceFoldersSelected = true;
        Assert.That(viewModel.SourceFolders.All(folder => folder.IsSelected), Is.True);
        Assert.That(viewModel.StartBackupCommand.CanExecute(null), Is.True);
    }

    private static NewBackupViewModel CreateNewBackupViewModel(string sourceFolders)
    {
        return new NewBackupViewModel(new FakeConfigurationManager { SourceFolder = sourceFolders });
    }

    [Test]
    public void DeleteBackups_ShowsDateTitleAndLockOfEachBackup()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var viewModel = new DeleteBackupsViewModel(
            [
                new VersionDetails { Id = "2", CreationDate = new DateTime(2020, 5, 3, 16, 5, 42), Title = "Before the update", Description = "All photos", Stable = true },
                new VersionDetails { Id = "1", CreationDate = new DateTime(2020, 5, 2, 8, 0, 0), Title = "" }
            ]);

            var titled = viewModel.Backups[0];
            var untitled = viewModel.Backups[1];
            Assert.Multiple(() =>
            {
                Assert.That(titled.Date, Is.EqualTo("3. Mai 2020 16:05"));
                Assert.That(titled.Title, Is.EqualTo("Before the update"));
                Assert.That(titled.IsLocked, Is.True);
                Assert.That(titled.Details, Is.EqualTo("Before the update" + Environment.NewLine + "All photos"));
                Assert.That(titled.ToString(), Does.StartWith("3. Mai 2020 16:05, Before the update, "));
                Assert.That(untitled.HasTitle, Is.False);
                Assert.That(untitled.Details, Is.Null);
                Assert.That(untitled.ToString(), Is.EqualTo("2. Mai 2020 08:00"));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Test]
    public void DeleteBackups_NeedsASelectionAndKeepsTheListOrder()
    {
        var viewModel = CreateDeleteBackupsViewModel(200);
        Assert.That(viewModel.AreAllSelected, Is.False);
        Assert.That(viewModel.DeleteCommand.CanExecute(null), Is.False);

        viewModel.SetSelection([viewModel.Backups[150], viewModel.Backups[3]]);
        Assert.That(viewModel.AreAllSelected, Is.Null);
        Assert.That(viewModel.DeleteCommand.CanExecute(null), Is.True);
        Assert.That(viewModel.GetSelectedIds(), Is.EqualTo(new[] { "3", "150" }));

        viewModel.SetSelection(viewModel.Backups);
        Assert.That(viewModel.AreAllSelected, Is.True);

        viewModel.SetSelection([]);
        Assert.That(viewModel.DeleteCommand.CanExecute(null), Is.False);
    }

    [Test]
    public async Task DeleteBackups_CompletesOnlyAfterTheConfirmation()
    {
        var viewModel = CreateDeleteBackupsViewModel(3);
        viewModel.SetSelection([viewModel.Backups[1]]);

        viewModel.ConfirmAsync = _ => Task.FromResult(false);
        await viewModel.DeleteCommand.ExecuteAsync(null);
        Assert.That(viewModel.TaskCompletionSource.Task.IsCompleted, Is.False);
        Assert.That(viewModel.GetSelectedIds(), Is.EqualTo(new[] { "1" }));

        viewModel.ConfirmAsync = _ => Task.FromResult(true);
        await viewModel.DeleteCommand.ExecuteAsync(null);
        Assert.That(await viewModel.TaskCompletionSource.Task, Is.True);
    }

    [Test]
    public async Task DeleteBackupsWindowClosed_CompletesWaitAsCanceled()
    {
        var viewModel = CreateDeleteBackupsViewModel(1);

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [TestCase(new[] { 1 }, "Browser_DeleteBackups_ConfirmOne")]
    [TestCase(new[] { 1, 2 }, "Browser_DeleteBackups_Confirm")]
    [TestCase(new[] { 0 }, "Browser_DeleteBackups_ConfirmOne", "Browser_DeleteBackups_ConfirmLocked")]
    [TestCase(new[] { 0, 1, 2 }, "Browser_DeleteBackups_Confirm", "Browser_DeleteBackups_ConfirmLocked", "Browser_DeleteBackups_ConfirmAll")]
    public void DeleteBackups_ConfirmationNamesTheRisks(int[] selected, params string[] expectedKeys)
    {
        var viewModel = CreateDeleteBackupsViewModel(3);

        viewModel.SetSelection(selected.Select(index => viewModel.Backups[index]));

        // Without the app's resources, the texts are the resource keys.
        var lines = viewModel.ConfirmationText.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.That(lines, Is.EqualTo(expectedKeys));
    }

    private static DeleteBackupsViewModel CreateDeleteBackupsViewModel(int count)
    {
        return new DeleteBackupsViewModel(Enumerable.Range(0, count).Select(index => new VersionDetails
        {
            Id = index.ToString(CultureInfo.InvariantCulture),
            CreationDate = new DateTime(2020, 12, 31).AddDays(-index),
            Title = "Automatic backup",
            Stable = index == 0
        }));
    }

    [Test]
    public async Task EditBackupWindowClosed_CompletesWaitAsCanceled()
    {
        var viewModel = new EditBackupViewModel();

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task EditBackupCancel_CompletesWaitOnTheInstanceThatHoldsEditedFields()
    {
        var viewModel = new EditBackupViewModel();
        viewModel.Title = "Edited title";
        viewModel.Description = "Edited description";

        viewModel.CancelCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
        Assert.That(viewModel.Title, Is.EqualTo("Edited title"));
        Assert.That(viewModel.Description, Is.EqualTo("Edited description"));
    }

    [Test]
    public async Task PasswordConfirm_CompletesWaitAsConfirmed()
    {
        var viewModel = RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: false);
        viewModel.Password = "secret";

        viewModel.ConfirmCommand.Execute(null);
        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.True);
    }

    [Test]
    public void PasswordConfirm_NeedsAPassword()
    {
        var viewModel = RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: false);
        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.False);

        viewModel.Password = "secret";

        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task NewPassword_IsAcceptedOnlyWhenTypedTwiceTheSame()
    {
        var viewModel = RequestPasswordViewModel.ForNewPassword();
        viewModel.Password = "secret";
        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.False);

        viewModel.RepeatedPassword = "secrte";
        viewModel.ConfirmCommand.Execute(null);

        Assert.That(viewModel.HasError, Is.True);
        Assert.That(viewModel.TaskCompletionSource.Task.IsCompleted, Is.False);

        viewModel.RepeatedPassword = "secret";
        Assert.That(viewModel.HasError, Is.False);
        viewModel.ConfirmCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.True);
    }

    [TestCase(ActionType.Backup, "Password_Backup_Text")]
    [TestCase(ActionType.Restore, "Password_Restore_Text")]
    [TestCase(ActionType.Preview, "Password_Preview_Text")]
    [TestCase(ActionType.Modify, "Password_RemoveEncryption_Text")]
    public void PasswordPrompt_NamesTheActionThatNeedsIt(ActionType action, string expectedKey)
    {
        Assert.That(RequestPasswordViewModel.GetDescriptionKey(action), Is.EqualTo(expectedKey));
    }

    [Test]
    public void PasswordPrompt_ShowsAnErrorOnlyAfterAWrongPassword()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: false).ErrorMessage, Is.Null);
            Assert.That(RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: true).ErrorMessage, Is.Not.Empty);
        });
    }

    [Test]
    public void PasswordPrompt_OffersToRememberOnlyAnExistingPassword()
    {
        Assert.Multiple(() =>
        {
            Assert.That(RequestPasswordViewModel.ForAction(ActionType.Restore, previousWasWrong: false).CanPersist, Is.True);
            Assert.That(RequestPasswordViewModel.ForNewPassword().CanPersist, Is.False);
        });
    }

    [Test]
    public async Task PasswordCancel_CompletesWaitAsCanceled()
    {
        var viewModel = RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: false);

        viewModel.CancelCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task PasswordWindowClosed_CompletesWaitAsCanceled()
    {
        var viewModel = RequestPasswordViewModel.ForAction(ActionType.Backup, previousWasWrong: false);

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task FilterWindowClosed_CompletesWaitAsCanceled()
    {
        var viewModel = new FilterViewModel(new FakeConfigurationManager());

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task DismissingDialog_CompletesWaitWithoutClosingTwice()
    {
        var handler = new ModalCloseHandler();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closeCalled = false;

        var wait = handler.AwaitThenCloseAsync(completion.Task, () => closeCalled = true);
        handler.HandleClosed(() => completion.TrySetResult(false));

        Assert.That(await wait, Is.False);
        Assert.That(closeCalled, Is.False);
    }

    [Test]
    public async Task ConfirmingDialog_ClosesWindowAfterWaitCompletes()
    {
        var handler = new ModalCloseHandler();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closeCalled = false;

        var wait = handler.AwaitThenCloseAsync(completion.Task, () => closeCalled = true);
        completion.TrySetResult(true);

        Assert.That(await wait, Is.True);
        Assert.That(closeCalled, Is.True);
    }
}
