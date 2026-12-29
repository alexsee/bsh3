// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AutoUpdaterDotNET;
using Brightbits.BSH.Main;
using BSH.Main.Properties;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

[NonParallelizable]
public class LegacyUpdateCheckTests
{
    private readonly List<string> startedUrls = [];
    private int shownUpdates;
    private int shownNoUpdates;
    private bool previousAutoSearch;
    private bool previousBeta;
    private string previousUserId;
    private UpdateCheck updateCheck;

    [SetUp]
    public void SetUp()
    {
        previousAutoSearch = Settings.Default.AutoSearchUpdates;
        previousBeta = Settings.Default.DownloadBeta;
        previousUserId = Settings.Default.UniqueUserId;
        Settings.Default.AutoSearchUpdates = true;
        Settings.Default.DownloadBeta = false;
        Settings.Default.UniqueUserId = "test-user";
        startedUrls.Clear();
        shownUpdates = 0;
        shownNoUpdates = 0;
        updateCheck = new UpdateCheck(startedUrls.Add, _ => shownUpdates++, () => shownNoUpdates++);
    }

    [TearDown]
    public void TearDown()
    {
        Settings.Default.AutoSearchUpdates = previousAutoSearch;
        Settings.Default.DownloadBeta = previousBeta;
        Settings.Default.UniqueUserId = previousUserId;
    }

    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void StartOnlyChecksWhenTheMenuEntryIsOn(bool autoSearch, int checks)
    {
        Settings.Default.AutoSearchUpdates = autoSearch;

        updateCheck.CheckAtStart();

        Assert.That(startedUrls, Has.Count.EqualTo(checks));
    }

    [Test]
    public void UserCanCheckWhenTheMenuEntryIsOff()
    {
        Settings.Default.AutoSearchUpdates = false;

        updateCheck.CheckForUser();

        Assert.That(startedUrls, Has.Count.EqualTo(1));
    }

    [TestCase(true, "auto_updater_beta.xml")]
    [TestCase(false, "auto_updater.xml")]
    public void CheckAtStartUsesTheChosenChannel(bool beta, string feed)
    {
        Settings.Default.DownloadBeta = beta;

        updateCheck.CheckAtStart();

        Assert.That(startedUrls, Has.One.EndsWith("/v3/" + feed));
    }

    [Test]
    public void CheckAtStartIsSilentWithoutAnUpdate()
    {
        updateCheck.CheckAtStart();
        updateCheck.OnChecked(new UpdateInfoEventArgs());
        updateCheck.CheckAtStart();
        updateCheck.OnChecked(new UpdateInfoEventArgs { Error = new InvalidOperationException("offline") });

        Assert.That(shownNoUpdates, Is.Zero);
        Assert.That(shownUpdates, Is.Zero);
    }

    [Test]
    public void CheckAtStartShowsAnUpdate()
    {
        updateCheck.CheckAtStart();
        updateCheck.OnChecked(new UpdateInfoEventArgs { IsUpdateAvailable = true });

        Assert.That(shownUpdates, Is.EqualTo(1));
        Assert.That(shownNoUpdates, Is.Zero);
    }

    [Test]
    public async Task CheckIdentifiesTheProductAndShowsTheUpdateFromTheFeed()
    {
        using var feed = new UpdateFeedServer("999.0.0.0");

        await updateCheck.CreateUpdater(feed.Url).StartAsync(typeof(LegacyUpdateCheckTests).Assembly);

        Assert.That(feed.UserAgent, Does.StartWith("Backup Service Home/").And.EndsWith(" test-user"));
        Assert.That(shownUpdates, Is.EqualTo(1));
        Assert.That(shownNoUpdates, Is.Zero);
    }

    [Test]
    public void UserIsToldOnceThatThereIsNoUpdate()
    {
        updateCheck.CheckAtStart();
        updateCheck.CheckForUser();
        updateCheck.OnChecked(new UpdateInfoEventArgs());
        updateCheck.OnChecked(new UpdateInfoEventArgs());

        Assert.That(shownNoUpdates, Is.EqualTo(1));
    }
}
