// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts.Services;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Windows;
using CommunityToolkit.WinUI;

namespace BSH.MainApp.Services;

public class WaitForMediaService : IWaitForMediaService
{
    private const int PollIntervalMilliseconds = 5000;

    private readonly IBackupService backupService;

    private WaitForMediumWindow? window;

    public WaitForMediaService(IBackupService backupService)
    {
        this.backupService = backupService;
    }

    public async Task<bool> ExecuteAsync(CancellationTokenSource cancellationTokenSource, bool requireWriteAccess)
    {
        await ShowWindowAsync(cancellationTokenSource);
        var result = await PollForMediaAsync(PollIntervalMilliseconds, requireWriteAccess, cancellationTokenSource.Token);
        await CloseWindowAsync(cancellationTokenSource);
        return result;
    }

    private async Task ShowWindowAsync(CancellationTokenSource cancellationTokenSource)
    {
        await App.MainWindow.DispatcherQueue.EnqueueAsync(() =>
        {
            window = new WaitForMediumWindow();
            window.ViewModel.OnCancelRequested += cancellationTokenSource.Cancel;
            window.CenterOnMainWindow();
            window.Activate();
        });
    }

    internal async Task<bool> PollForMediaAsync(int pollIntervalMilliseconds, bool requireWriteAccess, CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(pollIntervalMilliseconds, cancellationToken);
                    var mediaAvailable = await backupService.CheckMedia(requireWriteAccess: requireWriteAccess);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (mediaAvailable)
                    {
                        return true;
                    }
                }
            }, cancellationToken);
        }
        catch
        {
            return false;
        }
    }

    private async Task CloseWindowAsync(CancellationTokenSource cancellationTokenSource)
    {
        if (window == null)
        {
            return;
        }

        await App.MainWindow.DispatcherQueue.EnqueueAsync(() =>
        {
            window.ViewModel.OnCancelRequested -= cancellationTokenSource.Cancel;
            window.Close();
            window = null;
        });
    }
}
