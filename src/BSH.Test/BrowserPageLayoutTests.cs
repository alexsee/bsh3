// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using System.Xml.Linq;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class BrowserPageLayoutTests
{
    [Test]
    public void FilesListView_IsNotNestedInScrollViewer()
    {
        var xamlPath = Path.Combine(SourceTree.LocateMainAppRoot(), "Views", "BrowserPage.xaml");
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
}
