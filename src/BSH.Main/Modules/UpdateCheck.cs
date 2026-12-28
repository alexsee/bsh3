// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Windows.Forms;
using AutoUpdaterDotNET;
using BSH.Main.Properties;
using Serilog;

namespace Brightbits.BSH.Main;

/// <summary>
/// Looks for updates, either because the user asked for it or once at start.
/// </summary>
internal sealed class UpdateCheck(Action<string> start, Action<UpdateInfoEventArgs> showUpdate, Action showNoUpdate)
{
    private const string FeedUrl = "https://updates.brightbits.de/backup_service_home/v3/auto_updater.xml";
    private const string BetaFeedUrl = "https://updates.brightbits.de/backup_service_home/v3/auto_updater_beta.xml";

    // The user can ask while the check at start still runs. That check then answers the user.
    private bool requestedByUser;

    public static UpdateCheck Current { get; } = new(
        url => AutoUpdater.Start(url),
        AutoUpdater.ShowUpdateForm,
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

    private void Start()
    {
        start(Settings.Default.DownloadBeta ? BetaFeedUrl : FeedUrl);
    }
}
