// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Models;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp.Controls;

/// <summary>
/// Explains what went wrong and lists the affected files by reason.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class FileErrorList : UserControl
{
    public FileErrorList(FileErrorReport report)
    {
        Report = report;
        InitializeComponent();
    }

    public FileErrorReport Report { get; }

    /// <summary>
    /// Lets the list grow with the window. Its initial maximum height keeps the window small when it opens.
    /// </summary>
    public void FillAvailableHeight()
    {
        ErrorList.MaxHeight = double.PositiveInfinity;
    }
}
