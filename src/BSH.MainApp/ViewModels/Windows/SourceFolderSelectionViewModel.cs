// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.Mvvm.ComponentModel;

namespace BSH.MainApp.ViewModels.Windows;

public partial class SourceFolderSelectionViewModel(string path) : ObservableObject
{
    public string Path { get; } = path;

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}
