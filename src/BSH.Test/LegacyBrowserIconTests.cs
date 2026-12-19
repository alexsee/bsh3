// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Main;
using BSH.Main.Utils;
using NUnit.Framework;

namespace BSH.Test;

[Apartment(ApartmentState.STA)]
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

    [Test]
    public void GetImageKey_ReusesCachedExtensionIconWithoutAFreshShellLookup()
    {
        using var browser = new frmBrowser();
        using var icon = new Bitmap(16, 16);
        browser.ilBigIcons.Images.Add(".TXT", icon);

        var item = CreateFileItem();
        InvokeGetImageKey(browser, "notes.txt", item);

        Assert.That(item.ImageKey, Is.EqualTo(".TXT"));
        Assert.That(item.SubItems[2].Text, Is.EqualTo(BrowserFileIcons.GetTypeName("notes.txt")));
        Assert.That(BrowserFileIcons.TypeNameLookupCount, Is.EqualTo(1));
    }

    [Test]
    public void GetImageKey_OfflineFirstFileResolvesTypeNameOnce()
    {
        using var browser = new frmBrowser();
        var first = CreateFileItem();
        var second = CreateFileItem();

        InvokeGetImageKey(browser, "notes.txt", first);
        InvokeGetImageKey(browser, "other.txt", second);

        Assert.That(first.ImageKey, Is.EqualTo(".TXT"));
        Assert.That(second.ImageKey, Is.EqualTo(".TXT"));
        Assert.That(first.SubItems[2].Text, Is.Not.Empty);
        Assert.That(second.SubItems[2].Text, Is.EqualTo(first.SubItems[2].Text));
        Assert.That(BrowserFileIcons.TypeNameLookupCount, Is.EqualTo(1));
        Assert.That(browser.ilBigIcons.Images.ContainsKey(".TXT"), Is.True);
    }

    [Test]
    public void GetImageKey_LaterExeReusesTheCachedExtensionIcon()
    {
        using var browser = new frmBrowser();
        var first = CreateFileItem();
        var second = CreateFileItem();

        InvokeGetImageKey(browser, "setup.exe", first);
        InvokeGetImageKey(browser, "tool.exe", second);

        Assert.That(first.ImageKey, Is.EqualTo(".EXE"));
        Assert.That(second.ImageKey, Is.EqualTo(".EXE"));
        Assert.That(second.SubItems[2].Text, Is.EqualTo(first.SubItems[2].Text));
        Assert.That(browser.ilBigIcons.Images.ContainsKey(".EXE"), Is.True);
    }

    private static ListViewItem CreateFileItem()
    {
        var item = new ListViewItem("file");
        item.SubItems.Add(string.Empty);
        item.SubItems.Add(string.Empty);
        return item;
    }

    private static void InvokeGetImageKey(frmBrowser browser, string fileName, ListViewItem item)
    {
        var method = typeof(frmBrowser).GetMethod("GetImageKey", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null);
        method!.Invoke(browser, [new FileTableRow { FileName = fileName, FileType = "1" }, item]);
    }
}
