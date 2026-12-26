// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using Windows.UI.Popups;

namespace BSH.MainApp.ViewModels.Windows;

/// <summary>
/// A message with up to three buttons. An unexpected error also has the error text and technical details.
/// </summary>
public partial class MessageViewModel : ObservableObject
{
    private readonly IUICommand defaultChoice;
    private readonly IUICommand? secondaryChoice;
    private readonly IUICommand? cancelChoice;

    public MessageViewModel(
        string title,
        string content,
        IList<IUICommand>? commands,
        uint defaultCommandIndex = 0,
        uint cancelCommandIndex = 1,
        MessageSeverity severity = MessageSeverity.Information)
    {
        if (commands != null && commands.Count > 3)
        {
            throw new InvalidOperationException("A maximum of 3 commands can be specified");
        }

        Title = title;
        Content = content;
        Severity = severity;

        commands ??= [];
        defaultChoice = commands.ElementAtOrDefault((int)defaultCommandIndex)
            ?? commands.FirstOrDefault()
            ?? new UICommand("MsgBox_OK".GetLocalizedOrKey());
        cancelChoice = commands.ElementAtOrDefault((int)cancelCommandIndex);
        secondaryChoice = commands.FirstOrDefault(command => command != defaultChoice && command != cancelChoice);
    }

    public TaskCompletionSource<ContentDialogResult> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Title { get; }

    public string Content { get; }

    public MessageSeverity Severity { get; }

    public OverviewSeverity IconSeverity => Severity switch
    {
        MessageSeverity.Success => OverviewSeverity.Protected,
        MessageSeverity.Warning => OverviewSeverity.Warning,
        MessageSeverity.Error => OverviewSeverity.Error,
        _ => OverviewSeverity.Information
    };

    public string DefaultText => defaultChoice.Label;

    public string? SecondaryText => secondaryChoice?.Label;

    public bool HasSecondary => secondaryChoice != null;

    public string? CancelText => cancelChoice?.Label;

    public bool HasCancel => cancelChoice != null;

    public string ErrorText { get; private init; } = "";

    public string Details { get; private init; } = "";

    public bool HasError => ErrorText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailsToggleText))]
    public partial bool AreDetailsVisible { get; private set; }

    public string DetailsToggleText =>
        (AreDetailsVisible ? "Unhandled_HideDetails" : "Unhandled_ShowDetails").GetLocalizedOrKey();

    /// <summary>
    /// If the app can continue, only the exit button returns <see cref="ContentDialogResult.Secondary"/>, so closing
    /// the window does not end the app.
    /// </summary>
    public static MessageViewModel ForUnexpectedError(UnexpectedErrorReport report)
    {
        var exit = new UICommand("Unhandled_Exit".GetLocalizedOrKey());
        return new MessageViewModel(
            (report.CanContinue ? "Unhandled_Title" : "Unhandled_Startup_Title").GetLocalizedOrKey(),
            (report.CanContinue ? "Unhandled_Text" : "Unhandled_Startup_Text").GetLocalizedOrKey(),
            report.CanContinue ? [new UICommand("Unhandled_Continue".GetLocalizedOrKey()), exit] : [exit],
            cancelCommandIndex: uint.MaxValue >> 1,
            severity: MessageSeverity.Error)
        {
            ErrorText = report.Message,
            Details = report.Details
        };
    }

    /// <summary>
    /// Runs the handler of the chosen command. Closing the window counts as the cancel command.
    /// </summary>
    public void InvokeCommand(ContentDialogResult result)
    {
        var command = result switch
        {
            ContentDialogResult.Primary => defaultChoice,
            ContentDialogResult.Secondary => secondaryChoice,
            _ => cancelChoice
        };

        command?.Invoked?.Invoke(command);
    }

    [RelayCommand]
    private void Confirm() => TaskCompletionSource.TrySetResult(ContentDialogResult.Primary);

    [RelayCommand]
    private void Secondary() => TaskCompletionSource.TrySetResult(ContentDialogResult.Secondary);

    [RelayCommand]
    private void Cancel() => TaskCompletionSource.TrySetResult(ContentDialogResult.None);

    [RelayCommand]
    private void ToggleDetails() => AreDetailsVisible = !AreDetailsVisible;
}
