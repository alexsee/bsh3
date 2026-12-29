// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Windows.Forms;
using AutoUpdaterDotNET;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

internal sealed class UpdateCheck(Action<string> start, Action<UpdateInfoEventArgs> showUpdate, Action showNoUpdate)
{
    private const string FeedUrl = "https://updates.brightbits.de/backup_service_home/v3/auto_updater.xml";
    private const string BetaFeedUrl = "https://updates.brightbits.de/backup_service_home/v3/auto_updater_beta.xml";

    private bool requestedByUser;

    public static UpdateCheck Current { get; } = new(
        StartCheck,
        args => Current.CreateUpdater(FeedUrl).ShowUpdateDialog(args),
        () => MessageBox.Show(Resources.MSG_NO_UPDATE_FOUND_TEXT, Resources.MSG_NO_UPDATE_FOUND_TITLE, MessageBoxButtons.OK, MessageBoxIcon.Information));

    public void CheckAtStart()
    {
        if (Settings.Default.AutoSearchUpdates)
        {
            Start();
        }
    }

    public void CheckForUser()
    {
        requestedByUser = true;
        Start();
    }

    public void OnChecked(UpdateInfoEventArgs args)
    {
        var tellUser = requestedByUser;
        requestedByUser = false;

        if (args.IsUpdateAvailable)
        {
            showUpdate(args);
            return;
        }

        if (args.Error != null)
        {
            Log.Warning(args.Error, "Update check failed.");
        }
        else
        {
            Log.Information("No updates found; Current version: {CurrentVersion}", Program.CurrentVersion);
        }

        if (tellUser)
        {
            showNoUpdate();
        }
    }

    internal AutoUpdaterBuilder CreateUpdater(string feedUrl)
    {
        return AutoUpdater.Create(feedUrl)
            .WithUserAgent($"{Program.APP_TITLE}/{Program.CurrentVersion} {Program.GetUniqueUserId()}")
            .WithTopMostDialogs()
            .OnCheckForUpdate(OnChecked)
            .OnApplicationExit(Program.ExitForUpdate);
    }

    private static void StartCheck(string feedUrl)
    {
        // The updater passes the result or the failure of the check to OnChecked.
        _ = Current.CreateUpdater(feedUrl).StartAsync();
    }

    private void Start()
    {
        start(Settings.Default.DownloadBeta ? BetaFeedUrl : FeedUrl);
    }
}
