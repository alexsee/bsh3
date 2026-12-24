// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using BSH.MainApp.Models;
using BSH.MainApp.Utils;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class BrowserIconAssignmentTests
{
    [Test]
    public async Task AssignAsync_ReusesIconsPerExtensionAndClearsFilesWithoutOne()
    {
        await XamlThread.RunAsync(async () =>
        {
            FileSystemIconHelpers.ClearIconCache();
            var firstTxt = File("notes.txt");
            var secondTxt = File("OTHER.TXT");
            var png = File("photo.png");
            var noExtension = File("README");
            noExtension.Icon16 = await FileSystemIconHelpers.GetFileIconAsync("stale.txt");
            noExtension.Icon64 = noExtension.Icon16;
            var folder = new FileOrFolderItem { Name = "docs", IsFile = false };

            await BrowserIconAssignment.AssignAsync([folder, firstTxt, secondTxt, png, noExtension]);

            Assert.That(folder.Icon16, Is.Null);
            Assert.That(folder.Icon64, Is.Null);
            Assert.That(firstTxt.Icon16, Is.Not.Null);
            Assert.That(firstTxt.Icon64, Is.Not.Null);
            Assert.That(secondTxt.Icon16, Is.SameAs(firstTxt.Icon16));
            Assert.That(secondTxt.Icon64, Is.SameAs(firstTxt.Icon64));
            Assert.That(png.Icon16, Is.Not.SameAs(firstTxt.Icon16));
            Assert.That(noExtension.Icon16, Is.Null);
            Assert.That(noExtension.Icon64, Is.Null);
        });
    }

    [Test]
    public async Task AssignAsync_WithDisplayDpi_ReusesIconsPerExtension()
    {
        await XamlThread.RunAsync(async () =>
        {
            FileSystemIconHelpers.ClearIconCache();
            var first = File("notes.txt");
            var second = File("copy.txt");

            await BrowserIconAssignment.AssignAsync([first, second], displayDpi: 144);

            Assert.That(first.Icon16, Is.Not.Null);
            Assert.That(first.Icon64, Is.Not.Null);
            Assert.That(second.Icon16, Is.SameAs(first.Icon16));
            Assert.That(second.Icon64, Is.SameAs(first.Icon64));
        });
    }

    [Test]
    public async Task AssignForDisplayScaleAsync_ReusesIconsPerExtension()
    {
        await XamlThread.RunAsync(async () =>
        {
            FileSystemIconHelpers.ClearIconCache();
            var first = File("notes.txt");
            var second = File("copy.txt");

            await BrowserIconAssignment.AssignForDisplayScaleAsync([first, second], scale: 1.5);

            Assert.That(first.Icon16, Is.Not.Null);
            Assert.That(first.Icon64, Is.Not.Null);
            Assert.That(second.Icon16, Is.SameAs(first.Icon16));
            Assert.That(second.Icon64, Is.SameAs(first.Icon64));
        });
    }

    private static FileOrFolderItem File(string name) => new() { Name = name, IsFile = true };
}
