// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using Microsoft.UI.Xaml.Controls;
using NUnit.Framework;
using Windows.UI.Popups;

namespace BSH.Test;

public class MessageViewModelTests
{
    [Test]
    public void WithoutCommands_ShowsOneButton()
    {
        var viewModel = new MessageViewModel("Title", "Text", null);

        Assert.That(viewModel.DefaultText, Is.Not.Empty);
        Assert.That(viewModel.HasSecondary, Is.False);
        Assert.That(viewModel.HasCancel, Is.False);
        Assert.That(viewModel.HasError, Is.False);
    }

    [Test]
    public void ThreeCommands_UseTheGivenIndexes()
    {
        var viewModel = new MessageViewModel("Title", "Text", Commands("Use", "Move", "Cancel"), 0, 2);

        Assert.That(viewModel.DefaultText, Is.EqualTo("Use"));
        Assert.That(viewModel.SecondaryText, Is.EqualTo("Move"));
        Assert.That(viewModel.CancelText, Is.EqualTo("Cancel"));
    }

    [Test]
    public void MoreThanThreeCommands_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => _ = new MessageViewModel("Title", "Text", Commands("1", "2", "3", "4")));
    }

    [TestCase(ContentDialogResult.Primary, "Use")]
    [TestCase(ContentDialogResult.Secondary, "Move")]
    [TestCase(ContentDialogResult.None, "Cancel")]
    public void InvokeCommand_RunsOnlyTheChosenHandler(ContentDialogResult result, string expected)
    {
        var invoked = new List<string>();
        var commands = Commands("Use", "Move", "Cancel");
        foreach (var command in commands)
        {
            command.Invoked = chosen => invoked.Add(chosen.Label);
        }

        new MessageViewModel("Title", "Text", commands, 0, 2).InvokeCommand(result);

        Assert.That(invoked, Is.EqualTo(new[] { expected }));
    }

    [TestCase(MessageSeverity.Information, OverviewSeverity.Information)]
    [TestCase(MessageSeverity.Success, OverviewSeverity.Protected)]
    [TestCase(MessageSeverity.Warning, OverviewSeverity.Warning)]
    [TestCase(MessageSeverity.Error, OverviewSeverity.Error)]
    public void Severity_SelectsTheIcon(MessageSeverity severity, OverviewSeverity expected)
    {
        Assert.That(new MessageViewModel("Title", "Text", null, severity: severity).IconSeverity, Is.EqualTo(expected));
    }

    [Test]
    public async Task ClosingAfterConfirm_KeepsTheAnswer()
    {
        var viewModel = new MessageViewModel("Title", "Text", null);

        viewModel.ConfirmCommand.Execute(null);
        viewModel.CancelCommand.Execute(null);

        Assert.That(await viewModel.TaskCompletionSource.Task, Is.EqualTo(ContentDialogResult.Primary));
    }

    [Test]
    public async Task UnexpectedError_OnlyTheExitButtonReturnsSecondary()
    {
        var exit = CreateUnexpectedError();
        var closed = CreateUnexpectedError();

        exit.SecondaryCommand.Execute(null);
        closed.CancelCommand.Execute(null);

        Assert.That(exit.HasCancel, Is.False);
        Assert.That(await exit.TaskCompletionSource.Task, Is.EqualTo(ContentDialogResult.Secondary));
        Assert.That(await closed.TaskCompletionSource.Task, Is.EqualTo(ContentDialogResult.None));
    }

    [Test]
    public void UnexpectedError_ShowsTheErrorAndHidesTheDetailsAtFirst()
    {
        var viewModel = CreateUnexpectedError();

        Assert.That(viewModel.Severity, Is.EqualTo(MessageSeverity.Error));
        Assert.That(viewModel.ErrorText, Is.EqualTo("boom"));
        Assert.That(viewModel.Details, Does.Contain("InvalidOperationException"));
        Assert.That(viewModel.AreDetailsVisible, Is.False);

        viewModel.ToggleDetailsCommand.Execute(null);

        Assert.That(viewModel.AreDetailsVisible, Is.True);
    }

    [Test]
    public void StartupError_OffersOnlyExit()
    {
        var report = new UnexpectedErrorReport(new InvalidOperationException("boom"), null, "4.0.0.0", new DateTime(2026, 12, 26))
        {
            CanContinue = false
        };

        var viewModel = MessageViewModel.ForUnexpectedError(report);

        Assert.That(viewModel.HasSecondary, Is.False);
        Assert.That(viewModel.HasCancel, Is.False);
        Assert.That(viewModel.ErrorText, Is.EqualTo("boom"));
    }

    private static MessageViewModel CreateUnexpectedError() => MessageViewModel.ForUnexpectedError(
        new UnexpectedErrorReport(new InvalidOperationException("boom"), null, "4.0.0.0", new DateTime(2026, 12, 26)));

    private static List<IUICommand> Commands(params string[] labels) => labels.Select(label => (IUICommand)new UICommand(label)).ToList();
}
