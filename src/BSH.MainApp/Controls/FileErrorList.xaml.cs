// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Models;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp.Controls;

[ExcludeFromCodeCoverage]
public sealed partial class FileErrorList : UserControl
{
    public FileErrorList(FileErrorReport report)
    {
        Report = report;
        InitializeComponent();
    }

    public FileErrorReport Report { get; }

    public void FillAvailableHeight()
    {
        ErrorList.MaxHeight = double.PositiveInfinity;
    }
}
