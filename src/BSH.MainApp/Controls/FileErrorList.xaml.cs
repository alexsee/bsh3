// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using BSH.MainApp.Models;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace BSH.MainApp.Controls;

/// <summary>
/// Shows failed files and their errors in two columns. Set the properties before the control is loaded.
/// </summary>
[ExcludeFromCodeCoverage]
public sealed partial class FileErrorList : UserControl
{
    public FileErrorList()
    {
        InitializeComponent();
    }

    public IReadOnlyList<FileErrorItem> Items { get; set; } = [];

    public string Footer { get; set; } = "";

    // Take the full width. Otherwise the dialog fits the rows on screen and changes its width while scrolling.
    protected override Size MeasureOverride(Size availableSize)
    {
        var desiredSize = base.MeasureOverride(availableSize);
        return double.IsInfinity(availableSize.Width)
            ? desiredSize
            : new Size(availableSize.Width, desiredSize.Height);
    }
}
