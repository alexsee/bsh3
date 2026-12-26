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

    public bool CanPersist { get; private init; }

    /// <summary>
    /// A new password is typed twice, because a typo would lock the user out of the backups.
    /// </summary>
    public bool IsNewPassword { get; private init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; private set; }

    public bool HasError => ErrorMessage != null;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string? Password { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string? RepeatedPassword { get; set; }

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
        return new RequestPasswordViewModel("Password_New_Title", "Password_New_Text", "Password_New_Confirm")
        {
            IsNewPassword = true
        };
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
        if (IsNewPassword && Password != RepeatedPassword)
        {
            ErrorMessage = "Password_New_Mismatch".GetLocalizedOrKey();
            return;
        }

        TaskCompletionSource.TrySetResult(true);
    }

    private bool CanConfirm() => !string.IsNullOrEmpty(Password) && (!IsNewPassword || !string.IsNullOrEmpty(RepeatedPassword));

    partial void OnPasswordChanged(string? value) => ClearMismatch();

    partial void OnRepeatedPasswordChanged(string? value) => ClearMismatch();

    private void ClearMismatch()
    {
        if (IsNewPassword)
        {
            ErrorMessage = null;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }
}
