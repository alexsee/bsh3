// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace BSH.Test.Helpers;

public sealed class TestClock
{
    private DateTime now = DateTime.Now;

    public DateTime Now() => now;

    public void Advance() => now = now.AddMinutes(1);
}
