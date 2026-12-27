// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;

namespace BSH.MainApp.Services;

public class OrchestrationService : IOrchestrationService
{
    private readonly IConfigurationManager configurationManager;
    private readonly IStatusService statusService;
    private readonly IScheduledBackupService scheduledBackupService;
    private readonly IQueryManager queryManager;
    private readonly IAppNotificationService appNotificationService;
    private readonly IPowerStatusService powerStatusService;
    private readonly IJobService jobService;

    public OrchestrationService(
        IConfigurationManager configurationManager,
        IStatusService statusService,
        IScheduledBackupService scheduledBackupService,
        IQueryManager queryManager,
        IAppNotificationService appNotificationService,
        IPowerStatusService powerStatusService,
        IJobService jobService)
    {
        this.configurationManager = configurationManager;
        this.statusService = statusService;
        this.scheduledBackupService = scheduledBackupService;
        this.queryManager = queryManager;
        this.appNotificationService = appNotificationService;
        this.powerStatusService = powerStatusService;
        this.jobService = jobService;
    }

    public async Task InitializeAsync()
    {
        // check if database is configured
        if (configurationManager.IsConfigured == "0")
        {
            return;
        }

        await StartAsync();
    }

    public async Task StartAsync(bool turnOn = false)
    {
        ShowInterruptedBackupNotification();

        if (turnOn || configurationManager.DbStatus == "0")
        {
            // start system

            // is system turned on?
            if (turnOn)
            {
                configurationManager.DbStatus = "0";
            }

            await ApplyAutomationPolicyAsync(stopFirst: false);

            // check free space
            CheckFreeDiskSpaceNotification();

            // check if backup is running
            if (statusService.IsTaskRunning())
            {
                return;
            }

            await CheckOutdatedBackupNotificationAsync();
        }
        else
        {
            statusService.SetSystemStatus(SystemStatus.DEACTIVATED);
        }
    }

    public async Task StopAsync(bool turnOff = false)
    {
        if (turnOff)
        {
            configurationManager.DbStatus = "1";
        }

        // interrupt a running job first so it does not keep working while the system reports stopped
        jobService.Interrupt();

        // stop all services
        scheduledBackupService.Stop();
        if (turnOff)
        {
            StopPowerStatusMonitoring();
        }

        // set status to deactivated
        statusService.SetSystemStatus(SystemStatus.DEACTIVATED);
    }

    public async Task RefreshAutomationAsync()
    {
        if (configurationManager.DbStatus != "0")
        {
            return;
        }

        await ApplyAutomationPolicyAsync(stopFirst: true);
    }

    private async Task ApplyAutomationPolicyAsync(bool stopFirst)
    {
        if (stopFirst)
        {
            scheduledBackupService.Stop();
        }

        UpdatePowerStatusMonitoring();

        if (ShouldPauseForBattery())
        {
            statusService.SetSystemStatus(SystemStatus.PAUSED_DUE_TO_BATTERY);
            return;
        }

        statusService.SetSystemStatus(SystemStatus.ACTIVATED);
        await scheduledBackupService.StartAsync();
    }

    private void ShowInterruptedBackupNotification()
    {
        if (string.IsNullOrEmpty(configurationManager.LastVersionDate) || statusService.IsTaskRunning())
        {
            return;
        }

        var title = PreviewAppStartup.LocalizedOrFallback("INFO_BACKUP_INTERRUPTED_TITLE", "Backup interrupted");
        var text = PreviewAppStartup.LocalizedOrFallback("INFO_BACKUP_INTERRUPTED_TEXT", "The previous backup did not finish. Check your backup history and run a new backup.");
        if (!appNotificationService.Show(ToastNotificationPayload.Create(title, text, ToastNotificationActivation.ActionOverview)))
        {
            NativeMessage.Show(title, text);
        }

        configurationManager.LastVersionDate = "";
    }

    private bool ShouldPauseForBattery()
    {
        return configurationManager.DeativateAutoBackupsWhenAkku == "1" &&
            powerStatusService.IsRunningOnBattery;
    }

    private void UpdatePowerStatusMonitoring()
    {
        if (configurationManager.DeativateAutoBackupsWhenAkku == "1")
        {
            StartPowerStatusMonitoring();
        }
        else
        {
            StopPowerStatusMonitoring();
        }
    }

    private void StartPowerStatusMonitoring()
    {
        powerStatusService.StartPowerStatusMonitoring(OnPowerStatusChanged);
    }

    private void StopPowerStatusMonitoring()
    {
        powerStatusService.StopPowerStatusMonitoring(OnPowerStatusChanged);
    }

    private async void OnPowerStatusChanged(object? sender, EventArgs e)
    {
        if (configurationManager.DeativateAutoBackupsWhenAkku != "1")
        {
            StopPowerStatusMonitoring();
            return;
        }

        await RefreshAutomationAsync();
    }

    private void CheckFreeDiskSpaceNotification()
    {
        if (!double.TryParse(configurationManager.RemindSpace, NumberStyles.Float, CultureInfo.InvariantCulture, out var reminderMegabytes) ||
            reminderMegabytes < 0 ||
            !double.TryParse(configurationManager.FreeSpace, NumberStyles.Float, CultureInfo.InvariantCulture, out var freeBytes) ||
            freeBytes == 0)
        {
            return;
        }

        if (freeBytes < reminderMegabytes * 1024L * 1024L)
        {
            appNotificationService.Show(ToastNotificationPayload.Create(
                "INFO_NO_DISKSPACE_LEFT_TITLE".GetLocalizedOrKey(),
                "INFO_NO_DISKSPACE_LEFT_TEXT".GetLocalizedOrKey(),
                ToastNotificationActivation.ActionSettings));
        }
    }

    private async Task CheckOutdatedBackupNotificationAsync()
    {
        if (!int.TryParse(configurationManager.RemindAfterDays, out var remindAfterDays))
        {
            return;
        }

        var lastBackup = await queryManager.GetLastBackupAsync();
        if (lastBackup == null ||
            DateTime.Now.Subtract(lastBackup.CreationDate).Days <= remindAfterDays)
        {
            return;
        }

        var days = DateTime.Now.Subtract(lastBackup.CreationDate).Days;
        appNotificationService.Show(ToastNotificationPayload.Create(
            "INFO_BACKUP_OLD_TITLE".GetLocalizedOrKey(),
            string.Format("INFO_BACKUP_OLD_TEXT".GetLocalizedOrKey(), days),
            ToastNotificationActivation.ActionOverview));
    }
}
