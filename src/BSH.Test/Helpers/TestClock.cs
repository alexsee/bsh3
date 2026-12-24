// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace BSH.Test.Helpers;

/// <summary>
/// Clock for <see cref="Brightbits.BSH.Engine.Jobs.BackupJob.Clock"/>. Backup dates have a precision of one
/// second, so a test advances the clock to get a different date.
/// </summary>
public sealed class TestClock
{
    private DateTime now = DateTime.Now;

    public DateTime Now() => now;

    public void Advance() => now = now.AddMinutes(1);
}
