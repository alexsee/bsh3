// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections;
using System.Globalization;
using System.Linq;
using System.Resources;
using Brightbits.BSH.Engine.Jobs;
using NUnit.Framework;

namespace BSH.Test;

public class EngineResourceTests
{
    [Test]
    public void EveryEngineTextHasAnEnglishTranslation()
    {
        var resources = new ResourceManager("Brightbits.BSH.Engine.Properties.Resources", typeof(Job).Assembly);

        Assert.That(GetKeys(resources, "en"), Is.EquivalentTo(GetKeys(resources, "")));
    }

    private static string[] GetKeys(ResourceManager resources, string culture)
    {
        return resources.GetResourceSet(CultureInfo.GetCultureInfo(culture), createIfNotExists: true, tryParents: false)
            .Cast<DictionaryEntry>()
            .Select(entry => (string)entry.Key)
            .ToArray();
    }
}
