// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Brightbits.BSH.Engine;
using NUnit.Framework;

namespace BSH.Test;

public class Win32StuffTests
{
    [Test]
    public void SleepRequestIsAcceptedAndCanBeReleasedOnAnotherThread()
    {
        var request = Win32Stuff.KeepSystemAwake();
        Assert.That(request, Is.Not.Null);

        var thread = new Thread(request.Dispose);
        thread.Start();
        thread.Join();

        Assert.That(((SafeHandle)request).IsClosed, Is.True);
    }

    [Test]
    public void VolumeSerialIsReadOnlyFromExistingVolumes()
    {
        Assert.That(Win32Stuff.GetVolumeSerial(Path.GetPathRoot(Environment.SystemDirectory)), Is.Not.Empty);
        Assert.That(Win32Stuff.GetVolumeSerial(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\"), Is.Null);
    }
}
