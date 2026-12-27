// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BSH.MainApp.ViewModels.Windows;

public partial class DeleteBackupsViewModel : ObservableObject
{
    private HashSet<DeletableBackup> selection = [];

    public DeleteBackupsViewModel(IEnumerable<VersionDetails> versions)
    {
        Backups = versions.Select(version => new DeletableBackup(version)).ToList();
    }

    public TaskCompletionSource<bool> TaskCompletionSource { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<DeletableBackup> Backups { get; }

    /// <summary>
    /// Shows the text to the user and returns true if the backups should be deleted.
    /// </summary>
    public Func<string, Task<bool>> ConfirmAsync { get; set; } = _ => Task.FromResult(false);

    /// <summary>
    /// True or false when all or none of the backups are selected, otherwise null.
    /// </summary>
    public bool? AreAllSelected
    {
        get
        {
            if (selection.Count == 0)
            {
                return false;
            }

            return selection.Count == Backups.Count ? true : null;
        }
    }

    public string SelectionText => Format("Browser_DeleteBackups_Selected", selection.Count, Backups.Count);

    public string ConfirmationText
    {
        get
        {
            var lines = new List<string>
            {
                selection.Count == 1
                    ? Format("Browser_DeleteBackups_ConfirmOne", selection.Single().Date)
                    : Format("Browser_DeleteBackups_Confirm", selection.Count)
            };

            if (selection.Any(backup => backup.IsLocked))
            {
                lines.Add("Browser_DeleteBackups_ConfirmLocked".GetLocalizedOrKey());
            }

            if (AreAllSelected == true)
            {
                lines.Add("Browser_DeleteBackups_ConfirmAll".GetLocalizedOrKey());
            }

            return string.Join(Environment.NewLine + Environment.NewLine, lines);
        }
    }

    /// <summary>
    /// Returns the selected backups in the order of the list.
    /// </summary>
    public IReadOnlyList<string> GetSelectedIds() => Backups.Where(selection.Contains).Select(backup => backup.Id).ToList();

    public void SetSelection(IEnumerable<DeletableBackup> backups)
    {
        selection = backups.ToHashSet();
        OnPropertyChanged(nameof(AreAllSelected));
        OnPropertyChanged(nameof(SelectionText));
        DeleteCommand.NotifyCanExecuteChanged();
    }

    public void OnWindowClosed()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    private bool CanDelete() => selection.Count > 0;

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        // Without a confirmation, the window stays open and keeps the selection.
        if (await ConfirmAsync(ConfirmationText))
        {
            TaskCompletionSource.TrySetResult(true);
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        OnWindowClosed();
    }

    private static string Format(string resourceKey, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, resourceKey.GetLocalizedOrKey(), arguments);
}
