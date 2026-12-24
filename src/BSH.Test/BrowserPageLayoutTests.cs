// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Xml.Linq;
using NUnit.Framework;

namespace BSH.Test;

public class BrowserPageLayoutTests
{
    [Test]
    public void FilesListView_IsNotNestedInScrollViewer()
    {
        var xamlPath = Path.Combine(LocateMainAppRoot(), "Views", "BrowserPage.xaml");
        var document = XDocument.Load(xamlPath);
        var filesList = document
            .Descendants()
            .Single(element => element.Attributes().Any(attribute =>
                attribute.Name.LocalName == "Name" && attribute.Value == "FilesListView"));

        Assert.That(
            filesList.Ancestors().Any(ancestor => ancestor.Name.LocalName == "ScrollViewer"),
            Is.False,
            "FilesListView must scroll itself so a folder with thousands of files stays virtualized.");
    }

    private static string LocateMainAppRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "BSH.MainApp");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            var sibling = Path.GetFullPath(Path.Combine(dir.FullName, "..", "BSH.MainApp"));
            if (Directory.Exists(sibling))
            {
                return sibling;
            }

            dir = dir.Parent;
        }

        var fromCwd = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "BSH.MainApp"));
        if (Directory.Exists(fromCwd))
        {
            return fromCwd;
        }

        throw new DirectoryNotFoundException("Could not locate BSH.MainApp directory for browser layout tests.");
    }
}
