// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Utils;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class IOUtilsTests
{
    [TestCase(@"D:\Docs\Letters", @"D:\Docs", "Letters")]
    [TestCase(@"D:\Docs", @"D:\Docs", "")]
    [TestCase(@"D:\Docs\", @"D:\Docs", "")]
    [TestCase(@"\data\x\data\y", @"\data", @"x\data\y")]
    public void RelativeFolderRemovesOnlyTheRootItself(string path, string root, string expected)
    {
        Assert.That(
            IOUtils.GetRelativeFolder(TestPath.Native(path), TestPath.Native(root)),
            Is.EqualTo(TestPath.Native(expected)));
    }
}
