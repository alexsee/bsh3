// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace BSH.MainApp.Converters;

public class BrowserDateTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not DateTime date)
        {
            return string.Empty;
        }

        return parameter is "Version"
            ? FormatVersionDate(date)
            : ToLocalTime(date).ToString("g", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// The date of a backup as the backup browser shows it.
    /// </summary>
    public static string FormatVersionDate(DateTime value)
    {
        var date = ToLocalTime(value);
        var time = date.ToString("HH:mm", CultureInfo.CurrentCulture);
        if (date.Date == DateTime.Today)
        {
            return string.Format("Browser_Date_Today".GetLocalizedOr("Today, {0}"), time);
        }

        if (date.Date == DateTime.Today.AddDays(-1))
        {
            return string.Format("Browser_Date_Yesterday".GetLocalizedOr("Yesterday, {0}"), time);
        }

        return date.ToString("d. MMMM yyyy HH:mm", CultureInfo.CurrentCulture);
    }

    private static DateTime ToLocalTime(DateTime date) => date.Kind == DateTimeKind.Utc ? date.ToLocalTime() : date;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
