// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using NUnit.Framework;
using SimplePsd;

namespace BSH.Test;

public class PsdPreviewTests
{
    [TestCase(nameof(RECT.left), 0)]
    [TestCase(nameof(RECT.top), 4)]
    [TestCase(nameof(RECT.right), 8)]
    [TestCase(nameof(RECT.bottom), 12)]
    public void PsdRectangleMatchesWin32Layout(string field, int offset)
    {
        Assert.That(Marshal.OffsetOf<RECT>(field).ToInt32(), Is.EqualTo(offset));
    }
}
