// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Controls;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace BSH.MainApp.Windows;

[ExcludeFromCodeCoverage]
public sealed partial class FileErrorWindow : WinUIEx.WindowEx
{
    private static FileErrorWindow? current;

    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly FileErrorList errorList;

    public FileErrorReport Report { get; }

    private FileErrorWindow(FileErrorReport report)
    {
        Report = report;
        InitializeComponent();
        Title = report.Title;
        errorList = new FileErrorList(report);
        ErrorListHost.Child = errorList;
        Closed += (_, _) => closed.TrySetResult();
    }

    public static Task ShowAsync(FileErrorReport report)
    {
        current?.Close();

        var window = new FileErrorWindow(report);
        window.Closed += (_, _) =>
        {
            if (current == window)
            {
                current = null;
            }
        };
        current = window;
        return window.ShowDialogAsync();
    }

    private Task ShowDialogAsync()
    {
        if (App.MainWindow.IsOnScreen() && !App.MainWindow.IsBlockedByDialog())
        {
            this.MakeModalToMainWindow();
        }
        else
        {
            IsAlwaysOnTop = true;
            IsMinimizable = true;
        }

        Activate();
        this.CenterOnMainWindow();
        return closed.Task;
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        this.FitHeightToContent(RootGrid);
        errorList.FillAvailableHeight();
        this.CenterOnMainWindow();
        CloseButton.Focus(FocusState.Programmatic);
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (ClipboardHelper.TryCopy(Report.ToText()))
        {
            CopyButton.Content = "Status_FailedFiles_Copied".GetLocalizedOrKey();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }
}
