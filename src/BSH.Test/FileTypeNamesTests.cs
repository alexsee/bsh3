// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using BSH.MainApp.Utils;
using NUnit.Framework;

namespace BSH.Test;

public class FileTypeNamesTests
{
    [Test]
    public void GetTypeName_DependsOnlyOnTheExtension()
    {
        var text = FileTypeNames.GetTypeName("notes.txt");

        Assert.That(text, Is.Not.Empty);
        Assert.That(FileTypeNames.GetTypeName(@"D:\Docs\OTHER.TXT"), Is.EqualTo(text));
        Assert.That(FileTypeNames.GetTypeName("photo.jpg"), Is.Not.EqualTo(text));
    }

    [TestCase("README")]
    [TestCase("")]
    [TestCase(null)]
    public void GetTypeName_WithoutExtension_ReturnsGenericName(string fileName)
    {
        Assert.That(FileTypeNames.GetTypeName(fileName), Is.Not.Empty);
    }
}
