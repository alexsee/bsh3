// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Helpers;
using BSH.MainApp.ViewModels.Windows;
using WinUIEx;

namespace BSH.MainApp.Windows;

public sealed partial class CompressionExclusionsWindow : WindowEx
{
    public CompressionExclusionsViewModel ViewModel { get; } = App.GetService<CompressionExclusionsViewModel>();

    public CompressionExclusionsWindow()
    {
        InitializeComponent();
        this.MakeModalToMainWindow();
        Closed += (_, _) => ViewModel.CancelCommand.Execute(null);
    }

    public async Task<bool> ShowDialogAsync()
    {
        Activate();
        this.CenterOnMainWindow();
        var result = await ViewModel.TaskCompletionSource.Task;

        Close();
        return result;
    }
}
