// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class ResourceHelpersTests
{
    private const string MissingKey = "BSH_Test_ResourceKeyThatDoesNotExist";

    [Test]
    public void GetLocalizedOrKeyReturnsTheKeyForAMissingResource()
    {
        Assert.That(MissingKey.GetLocalizedOrKey(), Is.EqualTo(MissingKey));
    }

    [Test]
    public void GetLocalizedOrReturnsTheFallbackForAMissingResource()
    {
        Assert.That(MissingKey.GetLocalizedOr("Fallback text"), Is.EqualTo("Fallback text"));
    }
}
