// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.Main.Utils;
using NUnit.Framework;

namespace BSH.Test;

public class LegacyBrowserIconTests
{
    [SetUp]
    public void SetUp()
    {
        BrowserFileIcons.ResetCache();
    }

    [Test]
    public void GetTypeName_CachesByExtensionAndIgnoresCase()
    {
        var first = BrowserFileIcons.GetTypeName("notes.txt");
        var second = BrowserFileIcons.GetTypeName(@"D:\Docs\OTHER.TXT");

        Assert.That(first, Is.Not.Empty);
        Assert.That(second, Is.EqualTo(first));
        Assert.That(BrowserFileIcons.TypeNameLookupCount, Is.EqualTo(1));
    }

    [Test]
    public void GetTypeName_WithoutExtension_ReturnsEmptyAndSkipsTheShell()
    {
        Assert.That(BrowserFileIcons.GetTypeName("README"), Is.Empty);
        Assert.That(BrowserFileIcons.GetTypeName("README."), Is.Empty);
        Assert.That(BrowserFileIcons.GetTypeName(string.Empty), Is.Empty);
        Assert.That(BrowserFileIcons.TypeNameLookupCount, Is.Zero);
    }

    [Test]
    public void GetTypeName_DifferentExtensions_QueryOnceEach()
    {
        var text = BrowserFileIcons.GetTypeName("notes.txt");
        var image = BrowserFileIcons.GetTypeName("photo.jpg");
        _ = BrowserFileIcons.GetTypeName("copy.txt");
        _ = BrowserFileIcons.GetTypeName("other.jpg");

        Assert.That(text, Is.Not.Empty);
        Assert.That(image, Is.Not.Empty);
        Assert.That(BrowserFileIcons.TypeNameLookupCount, Is.EqualTo(2));
    }
}
