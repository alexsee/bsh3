// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Microsoft.UI.Xaml.Data;

namespace BSH.MainApp.Converters;

/// <summary>
/// Converts an item's dimmed state to the opacity of its content.
/// </summary>
public sealed class DimmedOpacityConverter : IValueConverter
{
    private const double DimmedOpacity = 0.45;

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is true ? DimmedOpacity : 1.0;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}
