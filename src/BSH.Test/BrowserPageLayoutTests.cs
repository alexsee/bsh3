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
        var document = XDocument.Load(Path.Combine(WinUiResourceParityTests.MainAppRoot, "Views", "BrowserPage.xaml"));
        var filesList = document.Descendants().Single(element =>
            element.Attributes().Any(x => x.Name.LocalName == "Name" && x.Value == "FilesListView"));

        Assert.That(
            filesList.Ancestors().Any(x => x.Name.LocalName == "ScrollViewer"),
            Is.False,
            "FilesListView must scroll itself so a folder with thousands of files stays virtualized.");
    }
}
