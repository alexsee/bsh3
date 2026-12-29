// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Providers.Ports;

namespace BSH.Test.Fakes;

public sealed class FakeMediaWatcher : IMediaWatcher
{
    public event EventHandler<string> DeviceAdded;

    public int StartWatchingCount { get; private set; }
    public int StopWatchingCount { get; private set; }
    public int DeviceAddedSubscriberCount => DeviceAdded?.GetInvocationList().Length ?? 0;

    public void StartWatching() => StartWatchingCount++;

    public void StopWatching() => StopWatchingCount++;

    public void Arrive(string driveLetter) => DeviceAdded?.Invoke(this, driveLetter);
}
