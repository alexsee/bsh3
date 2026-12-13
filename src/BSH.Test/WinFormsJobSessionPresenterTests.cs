// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Main;
using NUnit.Framework;

namespace BSH.Test;

[TestFixture]
public class WinFormsJobSessionPresenterTests
{
    [Test]
    public async Task RequestShowErrorInsufficientDiskSpace_FromWorkerShowsDialogOnStaUiThread()
    {
        using var controlReady = new ManualResetEventSlim();
        Control uiControl = null;
        var uiThread = new Thread(() =>
        {
            uiControl = new Control();
            _ = uiControl.Handle;
            controlReady.Set();
            Application.Run();
        });
        uiThread.SetApartmentState(ApartmentState.STA);
        uiThread.IsBackground = true;
        uiThread.Start();
        Assert.That(controlReady.Wait(TimeSpan.FromSeconds(10)), Is.True, "UI thread did not start.");

        try
        {
            Thread dialogThread = null;
            var presenter = new WinFormsJobSessionPresenter(
                () => uiControl,
                () => dialogThread = Thread.CurrentThread);

            // Backup jobs report insufficient disk space from a thread-pool (MTA) thread.
            await Task.Run(async () => await presenter.RequestShowErrorInsufficientDiskSpaceAsync());

            Assert.That(dialogThread, Is.SameAs(uiThread));
            Assert.That(dialogThread.GetApartmentState(), Is.EqualTo(ApartmentState.STA));
        }
        finally
        {
            uiControl.BeginInvoke(() =>
            {
                uiControl.Dispose();
                Application.ExitThread();
            });
            uiThread.Join(TimeSpan.FromSeconds(10));
        }
    }
}
