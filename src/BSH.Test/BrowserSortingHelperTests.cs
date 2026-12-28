// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using NUnit.Framework;

namespace BSH.Test;

public class BrowserSortingHelperTests
{
    [TestCase("", ExpectedResult = "")]
    [TestCase("a", ExpectedResult = "0+1")]
    [TestCase("bcf", ExpectedResult = "1+2 5+1")]
    [TestCase("abcdef", ExpectedResult = "0+6")]
    [TestCase("x", ExpectedResult = "")]
    public string FindRangesGroupsNeighboringItems(string wanted)
    {
        var items = "abcdefx".Select(x => new FileOrFolderItem { Name = x.ToString() }).ToArray();
        var listing = items.Take(6).ToArray();

        var ranges = BrowserItemSorter.FindRanges(listing, items.Where(x => wanted.Contains(x.Name)));

        return string.Join(" ", ranges.Select(x => $"{x.Start}+{x.Length}"));
    }

    [Test]
    public void ColumnHeaderShowsAnArrowOnlyOnTheSortedColumn()
    {
        Assert.That(BrowserColumnHeader.GetSortGlyph(BrowserSortColumn.Name, BrowserSortColumn.Size, false), Is.Empty);
        Assert.That(
            BrowserColumnHeader.GetSortGlyph(BrowserSortColumn.Size, BrowserSortColumn.Size, false),
            Is.EqualTo(BrowserColumnHeader.AscendingGlyph));
        Assert.That(
            BrowserColumnHeader.GetSortGlyph(BrowserSortColumn.Size, BrowserSortColumn.Size, true),
            Is.EqualTo(BrowserColumnHeader.DescendingGlyph));
    }

    [Test]
    public void ColumnHeaderTellsScreenReadersTheSortOrder()
    {
        const string key = "Browser_Column_Size";
        var plain = BrowserColumnHeader.GetAccessibleName(key, BrowserSortColumn.Size, BrowserSortColumn.Name, false);
        var ascending = BrowserColumnHeader.GetAccessibleName(key, BrowserSortColumn.Size, BrowserSortColumn.Size, false);
        var descending = BrowserColumnHeader.GetAccessibleName(key, BrowserSortColumn.Size, BrowserSortColumn.Size, true);

        Assert.That(plain, Is.Not.Empty);
        Assert.That(ascending, Does.StartWith(plain + ","));
        Assert.That(descending, Does.StartWith(plain + ","));
        Assert.That(ascending, Is.Not.EqualTo(descending));
    }
}
