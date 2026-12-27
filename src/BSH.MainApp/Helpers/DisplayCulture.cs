// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace BSH.MainApp.Helpers;

/// <summary>
/// Chooses the date and number formats that fit the language of the app.
/// </summary>
public static class DisplayCulture
{
    /// <summary>
    /// Returns the Windows region of the user if it has the language of the app, for example British dates for
    /// the English app. Otherwise, English texts would contain dates and month names of another language.
    /// </summary>
    public static CultureInfo Resolve(string appLanguage, CultureInfo windowsRegion)
    {
        var appCulture = CultureInfo.GetCultureInfo(appLanguage);
        return windowsRegion.TwoLetterISOLanguageName == appCulture.TwoLetterISOLanguageName ? windowsRegion : appCulture;
    }

    /// <summary>
    /// The clock for time pickers. By default, they use the Windows region even if the texts have another language.
    /// </summary>
    public static string ClockIdentifier =>
        CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "24HourClock" : "12HourClock";

    /// <summary>
    /// The date with the month as a word and without the day of the week, in the order of the current culture.
    /// </summary>
    public static string ToWrittenDate(DateTime date)
    {
        var culture = CultureInfo.CurrentCulture;
        var pattern = culture.DateTimeFormat.LongDatePattern.Replace("dddd", string.Empty).Trim(' ', ',', '.');
        return date.ToString(pattern, culture);
    }
}
