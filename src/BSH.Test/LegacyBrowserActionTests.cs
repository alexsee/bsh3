// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Main;
using NUnit.Framework;

namespace BSH.Test;

[Apartment(ApartmentState.STA)]
public class LegacyBrowserActionTests
{
    [Test]
    public async Task PropertiesRestoresTheSelectedRevision()
    {
        using var properties = new frmFileProperties();
        _ = properties.lvVersions.Handle;
        properties.lvVersions.Items.Add(new ListViewItem { Tag = new FileTableRow { FilePackage = "43" } });
        var revision = new ListViewItem
        {
            Tag = new FileTableRow { FilePackage = "42", FilePath = @"\Documents\", FileName = "report.txt" }
        };
        properties.lvVersions.Items.Add(revision);
        revision.Selected = true;

        (string Version, string File, string Destination) restored = default;
        await properties.RestoreSelectedFileAsync(@"C:\Restore", (version, file, destination) =>
        {
            restored = (version, file, destination);
            return Task.CompletedTask;
        });

        Assert.That(restored, Is.EqualTo(("42", @"\Documents\report.txt", @"C:\Restore")));
    }

    [Test]
    public async Task DecliningBulkDeleteLeavesTheBrowserEnabled()
    {
        using var browser = new frmBrowser();
        bool? enabledDuringConfirmation = null;
        var confirmed = await browser.DeleteSelectedVersionsAsync(["42", "43"], () =>
        {
            enabledDuringConfirmation = browser.Enabled;
            return DialogResult.No;
        });

        Assert.Multiple(() =>
        {
            Assert.That(enabledDuringConfirmation, Is.True);
            Assert.That(confirmed, Is.False);
            Assert.That(browser.Enabled, Is.True);
        });
    }
}
