// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class RequestPasswordViewModel : ObservableObject
{
    private RequestPasswordViewModel(string titleKey, string descriptionKey, string confirmKey)
    {
        Title = titleKey.GetLocalizedOrKey();
        Description = descriptionKey.GetLocalizedOrKey();
        ConfirmText = confirmKey.GetLocalizedOrKey();
    }

    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Title { get; }

    /// <summary>
    /// Says what needs the password. A scheduled backup can open the prompt without any user action.
    /// </summary>
    public string Description { get; }

    public string ConfirmText { get; }

    public string? ErrorMessage { get; private init; }

    public bool HasError => ErrorMessage != null;

    public bool CanPersist { get; private init; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string? Password { get; set; }

    [ObservableProperty]
    public partial bool? Persist { get; set; } = false;

    public static RequestPasswordViewModel ForAction(ActionType action, bool previousWasWrong)
    {
        return new RequestPasswordViewModel("Password_Title", GetDescriptionKey(action), "Password_Continue")
        {
            CanPersist = true,
            ErrorMessage = previousWasWrong ? "MSG_PASSWORD_WRONG_TEXT".GetLocalizedOrKey() : null
        };
    }

    public static RequestPasswordViewModel ForNewPassword()
    {
        return new RequestPasswordViewModel("Password_New_Title", "Password_New_Text", "Password_New_Confirm");
    }

    internal static string GetDescriptionKey(ActionType action) => action switch
    {
        ActionType.Backup => "Password_Backup_Text",
        ActionType.Restore => "Password_Restore_Text",
        ActionType.Preview => "Password_Preview_Text",
        // The only modify job removes the encryption.
        ActionType.Modify => "Password_RemoveEncryption_Text",
        _ => "Password_Required_Text"
    };

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        TaskCompletionSource.TrySetResult(true);
    }

    private bool CanConfirm() => !string.IsNullOrEmpty(Password);

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }
}
