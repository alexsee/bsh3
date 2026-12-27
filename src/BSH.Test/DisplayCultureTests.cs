// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using BSH.MainApp.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class DisplayCultureTests
{
    [TestCase("en-US", "de-DE", "en-US")]
    [TestCase("en-US", "en-GB", "en-GB")]
    [TestCase("de-DE", "en-US", "de-DE")]
    [TestCase("de-DE", "de-AT", "de-AT")]
    [TestCase("en-US", "fr-FR", "en-US")]
    public void FormatsUseTheLanguageOfTheAppAndTheRegionIfItFits(string appLanguage, string windowsRegion, string expected)
    {
        var culture = DisplayCulture.Resolve(appLanguage, CultureInfo.GetCultureInfo(windowsRegion));

        Assert.That(culture.Name, Is.EqualTo(expected));
    }

    [Test]
    [SetCulture("en-US")]
    public void EnglishDatesHaveEnglishMonths()
    {
        Assert.That(DisplayCulture.ClockIdentifier, Is.EqualTo("12HourClock"));
        Assert.That(DisplayCulture.ToWrittenDate(new DateTime(2020, 12, 5)), Is.EqualTo("December 5, 2020"));
    }

    [Test]
    [SetCulture("de-DE")]
    public void GermanDatesHaveGermanMonths()
    {
        var date = new DateTime(2020, 12, 5, 9, 14, 0);

        Assert.That(DisplayCulture.ToWrittenDate(date), Is.EqualTo("5. Dezember 2020"));
        Assert.That(DisplayCulture.ClockIdentifier, Is.EqualTo("24HourClock"));
        Assert.That(date.HumanizeDate(), Is.EqualTo("5. Dezember 2020 09:14"));
    }
}
