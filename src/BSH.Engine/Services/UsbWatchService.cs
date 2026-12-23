// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Management;
using Brightbits.BSH.Engine.Providers.Ports;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

public class UsbWatchService : IMediaWatcher
{
    private ManagementEventWatcher watcher;

    public event EventHandler<string> DeviceAdded;

    public void StartWatching()
    {
        // stop a previous watcher first so repeated starts don't orphan it
        StopWatching();

        ManagementEventWatcher current = null;
        try
        {
            var arriveQuery = new WqlEventQuery("SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2");

            current = new ManagementEventWatcher
            {
                Query = arriveQuery
            };
            current.EventArrived += WatcherDeviceChange;

            current.Start();
            watcher = current;
        }
        catch (Exception ex)
        {
            if (current != null)
            {
                current.EventArrived -= WatcherDeviceChange;
                current.Dispose();
            }

            Log.Warning(ex, "USB device watcher could not be initialized.");
        }
    }

    public void StopWatching()
    {
        var current = watcher;
        watcher = null;

        if (current == null)
        {
            return;
        }

        current.EventArrived -= WatcherDeviceChange;

        try
        {
            // Dispose even when Stop fails. Otherwise the finalizer calls Stop again,
            // and an exception there would end the process.
            using (current)
            {
                current.Stop();
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB device watcher could not be stopped.");
        }
    }

    private void WatcherDeviceChange(object sender, EventArrivedEventArgs e)
    {
        try
        {
            var driveLetter = e.NewEvent.Properties["DriveName"]?.Value?.ToString();
            if (string.IsNullOrEmpty(driveLetter))
            {
                return;
            }

            DeviceAdded?.Invoke(this, driveLetter);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "USB arrival event could not be fired.");
        }
    }
}
