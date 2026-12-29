// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;

namespace BSH.MainApp.Helpers;

public static class DisplayCulture
{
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

    public static string ToWrittenDate(DateTime date)
    {
        var culture = CultureInfo.CurrentCulture;
        var pattern = culture.DateTimeFormat.LongDatePattern.Replace("dddd", string.Empty).Trim(' ', ',', '.');
        return date.ToString(pattern, culture);
    }
}
