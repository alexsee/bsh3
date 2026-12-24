// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading.Tasks;
using BSH.MainApp.Utils;
using BSH.Test.Helpers;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Controls;
using NUnit.Framework;
using Windows.Foundation;

namespace BSH.Test;

public class BrowserListingScrollTests
{
    [Test]
    public async Task CaptureOffset_WithoutAScrollViewer_ReturnsZero()
    {
        await XamlThread.RunAsync(() =>
        {
            var list = new ListView();

            Assert.That(BrowserListingScroll.CaptureOffset(list), Is.EqualTo(0));
        });
    }

    [Test]
    public async Task RestoreOffset_AtTheTop_LeavesTheListWhereItIs()
    {
        await XamlThread.RunAsync(() =>
        {
            var list = CreateLaidOutList();

            BrowserListingScroll.RestoreOffset(list, 0);

            Assert.That(BrowserListingScroll.CaptureOffset(list), Is.EqualTo(0));
        });
    }

    [Test]
    public async Task RestoreOffset_AfterAReload_AppliesTheCapturedOffset()
    {
        await XamlThread.RunAsync(() =>
        {
            var list = CreateLaidOutList();
            var viewer = list.FindDescendant<ScrollViewer>();
            double captured = 80;
            if (viewer != null)
            {
                viewer.ChangeView(null, 80, null, disableAnimation: true);
                list.UpdateLayout();
                captured = BrowserListingScroll.CaptureOffset(list);
                Assert.That(captured, Is.GreaterThan(0));
                viewer.ChangeView(null, 0, null, disableAnimation: true);
                list.UpdateLayout();
            }

            BrowserListingScroll.RestoreOffset(list, captured);

            if (viewer != null)
            {
                Assert.That(BrowserListingScroll.CaptureOffset(list), Is.EqualTo(captured).Within(1));
            }
            else
            {
                Assert.That(BrowserListingScroll.CaptureOffset(list), Is.EqualTo(0));
            }
        });
    }

    private static ListView CreateLaidOutList()
    {
        var list = new ListView
        {
            Width = 240,
            Height = 120
        };
        for (var i = 0; i < 40; i++)
        {
            list.Items.Add($"row {i}");
        }

        list.Measure(new Size(240, 120));
        list.Arrange(new Rect(0, 0, 240, 120));
        list.UpdateLayout();
        return list;
    }
}
