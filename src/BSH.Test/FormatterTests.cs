// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using BSH.Main.Utils;
using BSH.MainApp.Helpers;
using CommunityToolkit.WinUI;
using NUnit.Framework;

namespace BSH.Test;

public class FormatterTests
{
    [Test]
    public void WinUiHumanizeDateLabelsYesterdayWithNonMidnightTime()
    {
        var yesterday = DateTime.Today.AddDays(-1).AddHours(9).AddMinutes(41);
        var yesterdayFormat = "Formatter_Yesterday".GetLocalized() ?? "Formatter_Yesterday";

        Assert.That(Formatter.HumanizeDate(yesterday),
            Is.EqualTo(string.Format(yesterdayFormat, yesterday.ToShortTimeString())));
    }

    [Test]
    public void WinFormsHumanizeDateLabelsYesterdayWithNonMidnightTime()
    {
        var yesterday = DateTime.Today.AddDays(-1).AddHours(9).AddMinutes(41);

        Assert.That(UiFormatUtils.HumanizeDate(yesterday), Is.EqualTo("Gestern " + yesterday.ToShortTimeString()));
    }

    [Test]
    public void ShortenPathMiddleReturnsEmptyForNull()
    {
        Assert.That(Formatter.ShortenPathMiddle(null, 20), Is.EqualTo(string.Empty));
    }

    [Test]
    public void ShortenPathMiddleKeepsShortPathsIntact()
    {
        const string path = @"C:\docs\file.txt";
        Assert.That(Formatter.ShortenPathMiddle(path, 70), Is.EqualTo(path));
    }

    [Test]
    public void ShortenPathMiddleKeepsFileNameAndInsertsEllipsis()
    {
        var path = @"C:\Users\alex\Documents\Projects\Backup\very-long-folder\report.pdf";
        var shortened = Formatter.ShortenPathMiddle(path, 40);

        Assert.That(shortened, Does.StartWith(@"C:\"));
        Assert.That(shortened, Does.Contain("..."));
        Assert.That(shortened, Does.EndWith("report.pdf"));
        Assert.That(shortened.Length, Is.EqualTo(40));
    }

    [Test]
    public void ShortenPathMiddleTruncatesWhenFileNameAloneDoesNotFit()
    {
        var path = @"C:\dir\a-very-long-file-name-that-cannot-fit.txt";
        var shortened = Formatter.ShortenPathMiddle(path, 15);

        Assert.That(shortened, Does.Contain("..."));
        Assert.That(shortened.Length, Is.EqualTo(15));
    }

    [Test]
    public void ShortenPathMiddleTruncatesBareFileNameWithoutDirectory()
    {
        var path = "a-very-long-bare-file-name-without-any-directory.txt";
        var shortened = Formatter.ShortenPathMiddle(path, 20);

        Assert.That(shortened, Does.Contain("..."));
        Assert.That(shortened.Length, Is.EqualTo(20));
    }

    [Test]
    public void ShortenPathMiddleSafeFallsBackToOriginalOnNull()
    {
        Assert.That(Formatter.ShortenPathMiddleSafe(null, 10), Is.EqualTo(string.Empty));
    }

    [Test]
    public void ShortenPathMiddleSafeMatchesShortenPathMiddleForValidInput()
    {
        var path = @"C:\Users\alex\Documents\Projects\Backup\very-long-folder\report.pdf";

        Assert.That(
            Formatter.ShortenPathMiddleSafe(path, 40),
            Is.EqualTo(Formatter.ShortenPathMiddle(path, 40)));
    }
}
