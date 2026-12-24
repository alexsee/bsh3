// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using BSH.MainApp.Utils;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Hosting;

namespace BSH.Test.Helpers;

/// <summary>
/// Runs icon tests on a dedicated XAML thread and clears the icon cache before that thread ends.
/// </summary>
internal static class XamlThread
{
    public static Task RunAsync(Action action) => RunAsync(() =>
    {
        action();
        return Task.CompletedTask;
    });

    public static async Task RunAsync(Func<Task> action)
    {
        var controller = DispatcherQueueController.CreateOnDedicatedThread();
        try
        {
            await InvokeAsync(controller.DispatcherQueue, async () =>
            {
                using var xaml = WindowsXamlManager.InitializeForCurrentThread();
                try
                {
                    await action();
                }
                finally
                {
                    FileSystemIconHelpers.ClearIconCache();
                }
            });
        }
        finally
        {
            await controller.ShutdownQueueAsync();
        }
    }

    private static Task InvokeAsync(DispatcherQueue queue, Func<Task> action)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(async () =>
            {
                try
                {
                    await action();
                    source.SetResult();
                }
                catch (Exception ex)
                {
                    source.SetException(ex);
                }
            }))
        {
            source.SetException(new InvalidOperationException("Could not enqueue the test on the XAML thread."));
        }

        return source.Task;
    }
}
