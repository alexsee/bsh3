// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Utils;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using Windows.UI.Popups;
using Serilog;

namespace BSH.MainApp.Services;

public class BrowserPreviewService : IBrowserPreviewService
{
    private readonly IJobService jobService;
    private readonly IBackupService backupService;
    private readonly IQueryManager queryManager;
    private readonly IPresentationService presentationService;
    private readonly ISmartPreviewHost smartPreviewHost;

    public BrowserPreviewService(
        IJobService jobService,
        IBackupService backupService,
        IQueryManager queryManager,
        IPresentationService presentationService,
        ISmartPreviewHost smartPreviewHost)
    {
        this.jobService = jobService;
        this.backupService = backupService;
        this.queryManager = queryManager;
        this.presentationService = presentationService;
        this.smartPreviewHost = smartPreviewHost;
    }

    public async Task PreviewFileAsync(string versionId, string fileName, string filePath)
    {
        if (!await jobService.CheckMediaAsync(ActionType.Restore))
        {
            return;
        }

        if (!await jobService.RequestPassword(ActionType.Preview))
        {
            return;
        }

        string? localFilePath = null;
        var isTemporary = false;

        try
        {
            var password = backupService.GetPassword();
            (localFilePath, isTemporary) = await queryManager.GetFileNameFromDriveAsync(
                int.Parse(versionId),
                fileName,
                filePath,
                password);

            if (string.IsNullOrEmpty(localFilePath))
            {
                await presentationService.ShowMessageBoxAsync(
                    "Browser_PreviewRetrieveFailed_Title".GetLocalizedOrKey(),
                    "Browser_PreviewRetrieveFailed_Text".GetLocalizedOrKey(),
                    [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
                    severity: MessageSeverity.Error);
                return;
            }

            await smartPreviewHost.ShowAsync(localFilePath);
        }
        catch
        {
            await presentationService.ShowMessageBoxAsync(
                "Browser_FeatureNotAvailable_Title".GetLocalizedOrKey(),
                "Browser_FeatureNotAvailable_Text".GetLocalizedOrKey(),
                [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
                severity: MessageSeverity.Warning);
        }
        finally
        {
            if (isTemporary && !string.IsNullOrEmpty(localFilePath))
            {
                TryDeleteTemporaryFile(localFilePath);
            }
        }
    }

    private static void TryDeleteTemporaryFile(string filePath)
    {
        for (var i = 0; i < 5; i++)
        {
            try
            {
                TemporaryCopy.Delete(filePath);
                break;
            }
            catch (Exception ex)
            {
                // Preview process may still be releasing the file; retry.
                Log.Warning(ex, "BrowserPreviewService.TryDeleteTemporaryFile ignored an exception.");
            }
        }
    }
}
