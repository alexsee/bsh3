// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Linq;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using BSH.Test.Fakes;
using BSH.Test.Helpers;
using NUnit.Framework;

namespace BSH.Test;

[TestFixture]
public class FilterViewModelTests
{
    [Test]
    public void LegacyMegabyteLimit_IsShownInMegabytes()
    {
        var configuration = new FakeConfigurationManager { ExcludeFileBigger = "100" };

        var viewModel = new FilterViewModel(configuration);

        Assert.That(viewModel.ExcludeFilesBigger, Is.True);
        Assert.That(viewModel.MaxFileSize, Is.EqualTo(100));
        Assert.That(viewModel.MaxFileSizeUnit, Is.EqualTo(FileSizeUnit.MB));
    }

    [Test]
    public void WholeGigabyteLimit_IsShownInGigabytes()
    {
        var configuration = new FakeConfigurationManager { ExcludeFileBigger = "4096" };

        var viewModel = new FilterViewModel(configuration);

        Assert.That(viewModel.MaxFileSize, Is.EqualTo(4));
        Assert.That(viewModel.MaxFileSizeUnit, Is.EqualTo(FileSizeUnit.GB));
    }

    [Test]
    public void SavingGigabyteLimit_StoresMegabytes()
    {
        var configuration = new FakeConfigurationManager();
        var viewModel = new FilterViewModel(configuration)
        {
            ExcludeFilesBigger = true,
            MaxFileSize = 2,
            MaxFileSizeUnit = FileSizeUnit.GB,
        };

        viewModel.SaveToConfiguration();

        Assert.That(configuration.ExcludeFileBigger, Is.EqualTo("2048"));
    }

    [Test]
    public void DisabledLimit_ClearsSetting()
    {
        var configuration = new FakeConfigurationManager { ExcludeFileBigger = "100" };
        var viewModel = new FilterViewModel(configuration) { ExcludeFilesBigger = false };

        viewModel.SaveToConfiguration();

        Assert.That(configuration.ExcludeFileBigger, Is.Empty);
    }

    [Test]
    public void AllExclusionKinds_AreShownInOneList()
    {
        var configuration = new FakeConfigurationManager
        {
            ExcludeFolder = @"\Data\Cache|C:\Data\Legacy",
            ExcludeFile = @"C:\Data\big.iso",
            ExcludeFileTypes = "tmp",
            ExcludeMask = @"\.bak$",
        };

        var viewModel = new FilterViewModel(configuration);

        Assert.That(viewModel.HasNoRules, Is.False);
        Assert.That(
            viewModel.Rules.Select(rule => (rule.Kind, rule.DisplayValue)),
            Is.EqualTo(new[]
            {
                (ExclusionRuleKind.Folder, @"\Data\Cache"),
                (ExclusionRuleKind.Folder, @"C:\Data\Legacy"),
                (ExclusionRuleKind.File, @"C:\Data\big.iso"),
                (ExclusionRuleKind.FileType, ".tmp"),
                (ExclusionRuleKind.Pattern, @"\.bak$"),
            }));
    }

    [Test]
    public void RemovingARule_RemovesItFromTheSavedSettings()
    {
        var configuration = new FakeConfigurationManager { ExcludeFileTypes = "tmp|iso" };
        var viewModel = new FilterViewModel(configuration);

        viewModel.Rules.Single(rule => rule.Value == "tmp").RemoveCommand.Execute(null);
        viewModel.SaveToConfiguration();

        Assert.That(viewModel.Rules.Select(rule => rule.Value), Is.EqualTo(new[] { "iso" }));
        Assert.That(configuration.ExcludeFileTypes, Is.EqualTo("iso"));
    }

    [Test]
    public void AddingAFileType_AddsARuleAndClosesTheEditor()
    {
        var viewModel = new FilterViewModel(new FakeConfigurationManager());
        viewModel.ShowAddFileTypeCommand.Execute(null);
        Assert.That(viewModel.IsAddingFileType, Is.True);

        viewModel.AddFileTypeCommand.Execute(".log");

        Assert.That(viewModel.Rules.Single().DisplayValue, Is.EqualTo(".log"));
        Assert.That(viewModel.IsAddingFileType, Is.False);
        Assert.That(viewModel.FileTypeInputText, Is.Null);
    }

    [Test]
    public void InvalidPattern_CannotBeAdded()
    {
        var viewModel = new FilterViewModel(new FakeConfigurationManager());
        viewModel.ShowAddPatternCommand.Execute(null);

        Assert.That(viewModel.AddRegexCommand.CanExecute("(unclosed"), Is.False);
        Assert.That(viewModel.IsAddingPattern, Is.True);
        Assert.That(viewModel.HasNoRules, Is.True);
    }

    [TestCase(@"C:\Data", @"C:\Data\Cache", @"\Data\Cache")]
    [TestCase(@"C:\Data|D:\", @"D:\Locked", @"D:\Locked", Description = "Whole drive")]
    [TestCase(@"C:\Data|D:\Data", @"D:\Data\Cache", @"D:\Data\Cache", Description = "Shared folder name")]
    [TestCase("", @"C:\Data\Cache", @"C:\Data\Cache", Description = "No sources yet")]
    public void AddedFolder_IsStoredInTheFormatTheEngineMatches(string sources, string folder, string expected)
    {
        var configuration = new FakeConfigurationManager { SourceFolder = sources };
        var viewModel = new FilterViewModel(configuration);

        viewModel.AddFolder(folder);
        viewModel.AddFolder(folder);
        viewModel.SaveToConfiguration();

        Assert.That(configuration.ExcludeFolder, Is.EqualTo(expected));
    }

    [TestCase(@"\data\cache")]
    [TestCase(@"c:\data\cache")]
    public void FolderExcludedInEitherFormat_IsNotAddedAgain(string existing)
    {
        var configuration = new FakeConfigurationManager { SourceFolder = @"C:\Data", ExcludeFolder = existing };
        var viewModel = new FilterViewModel(configuration);

        viewModel.AddFolder(@"C:\Data\Cache");

        Assert.That(viewModel.ExcludeFolders, Is.EqualTo(new[] { existing }));
    }

    [Test]
    public void PathOutsideTheSources_IsRejected()
    {
        var viewModel = new FilterViewModel(new FakeConfigurationManager { SourceFolder = @"C:\Data" });
        var errors = 0;
        viewModel.ValidationFailed += _ => errors++;

        viewModel.AddFolder(@"C:\Data2\Cache");
        viewModel.AddFile(@"C:\Data2\big.iso");

        Assert.That(errors, Is.EqualTo(2));
        Assert.That(viewModel.HasNoRules, Is.True);
    }

    [TestCase("", @"C:\Data\big.iso")]
    [TestCase(@"\Data\big.iso", @"\Data\big.iso")]
    [TestCase(@"C:\Data\big.iso", @"C:\Data\big.iso")]
    public void AddedFile_IsStoredOnceWithItsFullPath(string existing, string expected)
    {
        var configuration = new FakeConfigurationManager { SourceFolder = @"C:\Data", ExcludeFile = existing };
        var viewModel = new FilterViewModel(configuration);

        viewModel.AddFile(@"C:\Data\big.iso");
        viewModel.SaveToConfiguration();

        Assert.That(configuration.ExcludeFile, Is.EqualTo(expected));
    }

    [Test]
    public void OpeningAndSaving_ChangesNoSetting([Values] bool optionsOn)
    {
        var configuration = ExistingSettings.Create(optionsOn: optionsOn);
        var before = ExistingSettings.Read(configuration);

        new FilterViewModel(configuration).SaveToConfiguration();

        Assert.That(ExistingSettings.Read(configuration), Is.EqualTo(before));
    }

    [Test]
    public void OpeningAndSaving_KeepsAllRules()
    {
        const string folders = @"\Data\Cache|C:\Data\Legacy|\\server\share\Data\Temp";
        const string files = @"\Data\big.iso|C:\Data\old.iso";
        const string mask = @"(a|b)|(c|b)|(|x) | y$";
        var configuration = new FakeConfigurationManager
        {
            SourceFolder = @"C:\Data",
            ExcludeFolder = folders,
            ExcludeFile = files,
            ExcludeMask = mask,
        };

        new FilterViewModel(configuration).SaveToConfiguration();

        Assert.That(configuration.ExcludeFolder, Is.EqualTo(folders));
        Assert.That(configuration.ExcludeFile, Is.EqualTo(files));
        Assert.That(configuration.ExcludeMask, Is.EqualTo(mask));
    }

    [Test]
    public void RemovingAnAbsoluteRule_KeepsTheSourceRelativeRule()
    {
        var configuration = new FakeConfigurationManager { ExcludeFolder = @"\Data\Cache|C:\Data\Cache" };
        var viewModel = new FilterViewModel(configuration);

        viewModel.Rules.Single(rule => rule.Value == @"C:\Data\Cache").RemoveCommand.Execute(null);
        viewModel.SaveToConfiguration();

        Assert.That(configuration.ExcludeFolder, Is.EqualTo(@"\Data\Cache"));
    }
}
