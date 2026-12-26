// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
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
        var viewModel = new NewBackupViewModel();

        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
    }

    [Test]
    public async Task NewBackupWindowClosed_AfterCancel_StillCompletesWait()
    {
        var viewModel = new NewBackupViewModel();

        viewModel.CancelCommand.Execute(null);
        viewModel.OnWindowClosed();

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.False);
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
        var viewModel = RequestPasswordViewModel.ForNewPassword();
        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.False);

        viewModel.Password = "secret";

        Assert.That(viewModel.ConfirmCommand.CanExecute(null), Is.True);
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
