// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using CommunityToolkit.Mvvm.ComponentModel;

namespace BSH.MainApp.ViewModels.Windows;

public partial class RequestPasswordViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string? Password { get; set; }

    [ObservableProperty]
    public partial bool? Persist { get; set; } = false;
}
