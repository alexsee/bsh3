// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Services.FileCollector;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test.Services.FileCollector;

public class ExclusionPathTests
{
    // One source
    [TestCase(@"C:\Data\Cache", @"C:\Data", @"\Data\Cache")]
    [TestCase(@"c:\data\Cache\", @"C:\Data", @"\data\Cache", ExcludePlatform = "Linux")]
    [TestCase(@"C:\Data", @"C:\Data", null)]
    [TestCase(@"C:\Users\Me\Data\Cache", @"C:\Users\Me\Data", @"\Data\Cache")]
    [TestCase(@"\\server\share\Data\Cache", @"\\server\share\Data", @"\Data\Cache")]
    // A rule with one segment would exclude every folder with that name
    [TestCase(@"C:\Data\Cache", @"C:\Data\", @"C:\Data\Cache")]
    [TestCase(@"D:\Locked", @"D:\", @"D:\Locked")]
    // Whole drives, including "D:" from older WinUI versions
    [TestCase(@"D:\Locked\Sub", @"D:", @"\Locked\Sub")]
    [TestCase(@"D:\", @"D:\", null)]
    // Several sources
    [TestCase(@"D:\Photos\Raw", @"C:\Data|D:\Photos|E:\", @"\Photos\Raw")]
    [TestCase(@"C:\Data2\Cache", @"C:\Data|C:\Data2", @"\Data2\Cache")]
    [TestCase(@"C:\Data2\Cache", @"C:\Data", null)]
    // The source-relative rule would miss the nested source
    [TestCase(@"C:\Data\Sub\Cache", @"C:\Data|C:\Data\Sub", @"C:\Data\Sub\Cache")]
    [TestCase(@"C:\Data\Sub", @"C:\Data|C:\Data\Sub", @"C:\Data\Sub")]
    // The source-relative rule would also affect the other source
    [TestCase(@"D:\Data\Cache", @"C:\Data|D:\Data", @"D:\Data\Cache")]
    [TestCase(@"D:\Data", @"C:\Data|D:\", @"D:\Data")]
    [TestCase(@"D:\Locked", @"D:\|E:\", @"D:\Locked")]
    [TestCase(@"D:\Data", @"C:\Data|D:\Data", null)]
    public void CreateRuleUsesTheSourceRelativeFormatWhenItIsUnambiguous(string path, string sources, string expected)
    {
        path = TestPath.Native(path);
        sources = TestPath.Native(sources);
        expected = TestPath.Native(expected);

        Assert.That(ExclusionPath.CreateRule(path, sources.Split('|')), Is.EqualTo(expected));
    }

    // Remaps are written as "original>new"
    [TestCase(@"C:\Data\Cache", @"C:\Data>E:\Data", @"E:\Data\Cache")]
    [TestCase(@"c:\data\big.iso", @"C:\Data>E:\Data", @"E:\Data\big.iso", ExcludePlatform = "Linux")]
    [TestCase(@"D:\Cache|\Data\Temp", @"D:\>E:\|C:\Data>C:\New\Data", @"E:\Cache|\Data\Temp")]
    [TestCase(@"C:\Data2\Cache", @"C:\Data>E:\Data", @"C:\Data2\Cache")]
    [TestCase(@"\\old\share\Data\Cache", @"\\old\share\Data>C:\Data", @"C:\Data\Cache")]
    // Sources that swap places
    [TestCase(@"C:\Data\A|D:\Data\B", @"C:\Data>D:\Data|D:\Data>C:\Data", @"D:\Data\A|C:\Data\B")]
    // Nested sources that are no longer nested
    [TestCase(@"C:\Data\Sub\Cache", @"C:\Data>D:\Data|C:\Data\Sub>E:\Sub", @"D:\Data\Sub\Cache|E:\Sub\Cache")]
    [TestCase(@"C:\Data\Sub", @"C:\Data>D:\Data|C:\Data\Sub>E:\Sub", @"D:\Data\Sub")]
    [TestCase("", @"C:\Data>E:\Data", "")]
    public void RemapRulesMovesAbsoluteRulesWithTheirSource(string rules, string remaps, string expected)
    {
        rules = TestPath.Native(rules);
        remaps = TestPath.Native(remaps);
        expected = TestPath.Native(expected);

        var mappings = remaps.Split('|').Select(remap => remap.Split('>')).Select(parts => (parts[0], parts[1])).ToArray();

        Assert.That(ExclusionPath.RemapRules(rules, mappings), Is.EqualTo(expected));
    }

    // Source-relative rules apply to every source with that folder name
    [TestCase(@"\Data\Cache", @"C:\Data", @"C:\Data\Cache", true)]
    [TestCase(@"\data\cache", @"C:\Data", @"C:\Data\Cache\Sub", true, ExcludePlatform = "Linux")]
    [TestCase(@"\Data\Cache", @"D:\Data", @"D:\Data\Cache", true)]
    [TestCase(@"\Data\Cache", @"C:\Data", @"C:\Data\Cache2", false)]
    // Absolute rules apply to their own source
    [TestCase(@"C:\Data\Cache", @"C:\Data", @"C:\Data\Cache", true)]
    [TestCase(@"c:\data\CACHE\", @"C:\Data", @"C:\Data\Cache\Sub", true, ExcludePlatform = "Linux")]
    [TestCase(@"C:\Data\Cache", @"C:\Data\", @"C:\Data\Cache", true)]
    [TestCase(@"C:\Data\Cache", @"C:\Data", @"C:\Data\Cache2", false)]
    [TestCase(@"C:\Data\Cache", @"C:\Data", @"C:\Data\Sub\Cache", false)]
    [TestCase(@"C:\Data\Cache", @"D:\Data", @"D:\Data\Cache", false)]
    [TestCase(@"\\server\share\Data\Cache", @"\\server\share\Data", @"\\server\share\Data\Cache", true)]
    [TestCase(@"Q:\Other|C:\Data\Cache", @"C:\Data", @"C:\Data\Cache", true)]
    // Top-level folder of a whole drive, and a folder below it
    [TestCase(@"\Locked", @"D:\", @"D:\Locked", true)]
    [TestCase(@"D:\Locked", @"D:\", @"D:\Locked", true)]
    [TestCase(@"D:\Locked", @"D:\", @"D:\Locked2", false)]
    [TestCase(@"D:\Locked\Sub", @"D:\", @"D:\Locked", false)]
    [TestCase(@"D:\Locked\Sub", @"D:\Locked", @"D:\Locked\Sub", true)]
    // A source selected inside the excluded folder stays in the backup
    [TestCase(@"C:\Data\Sub", @"C:\Data", @"C:\Data\Sub", true)]
    [TestCase(@"C:\Data\Sub", @"C:\Data\Sub", @"C:\Data\Sub\Inner", false)]
    public void PathExclusionsMatchFoldersAndTheirFiles(string rules, string root, string folder, bool expected)
    {
        rules = TestPath.Native(rules);
        root = TestPath.Native(root);
        folder = TestPath.Native(folder);

        var configuration = new FakeConfigurationManager { ExcludeFolder = rules };
        var file = new FileTableRow
        {
            FileRoot = root,
            FilePath = folder[root.Length..].TrimStart(Path.DirectorySeparatorChar),
            FileName = "file.txt",
        };

        Assert.That(new PathFolderExclusion(configuration).IsFolderFiltered(root, new DirectoryInfo(folder)), Is.EqualTo(expected));
        Assert.That(new PathFileExclusion(configuration).IsFileExcluded(file), Is.EqualTo(expected));
    }

    [TestCase(@"\Data\big.iso", true)]
    [TestCase(@"C:\Data\big.iso", true)]
    [TestCase(@"c:\data\BIG.iso", true, ExcludePlatform = "Linux")]
    [TestCase(@"D:\Data\big.iso", false)]
    [TestCase(@"C:\Data\big.iso2", false)]
    public void NameFileExclusionAcceptsBothFormats(string rule, bool expected)
    {
        rule = TestPath.Native(rule);

        var configuration = new FakeConfigurationManager { ExcludeFile = rule };
        var file = new FileTableRow { FileRoot = TestPath.Native(@"C:\Data"), FilePath = "", FileName = "big.iso" };

        Assert.That(new NameFileExclusion(configuration).IsFileExcluded(file), Is.EqualTo(expected));
    }
}
