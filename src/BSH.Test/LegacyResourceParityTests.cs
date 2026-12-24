// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace BSH.Test;

public class LegacyResourceParityTests
{
    [Test]
    public void EveryWinFormsMessageHasAnEnglishTranslation()
    {
        var folder = Path.Combine(GetSourceRoot(), "BSH.Main", "Properties");

        Assert.That(GetTextKeys(Path.Combine(folder, "Resources.en.resx")),
            Is.EquivalentTo(GetTextKeys(Path.Combine(folder, "Resources.resx"))));
    }

    // Entries with a type are images and icons, which both languages share.
    private static string[] GetTextKeys(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .Where(data => data.Attribute("type") == null)
            .Select(data => data.Attribute("name")!.Value)
            .ToArray();

    private static string GetSourceRoot()
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Backup Service Home 3.sln")))
        {
            folder = folder.Parent ?? throw new DirectoryNotFoundException("The solution folder was not found.");
        }

        return folder.FullName;
    }
}
