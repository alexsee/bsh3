// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using BSH.Test.Fakes;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BSH.Test;

public class BrowserContentServiceTests
{
    [Test]
    public async Task GetFavoritesAsync_WhenVersionSourcesAreEmpty_FallsBackToConfiguredSourceFolders()
    {
        var service = CreateService(sourceFolder: @"Y:\MyFiles\source_1|Y:\MyFiles\source_2\");
        var version = new VersionDetails { Id = "2", Sources = "" };

        var favorites = await service.GetFavoritesAsync(version);

        Assert.That(favorites.Select(x => (x.Name, x.Path, x.IsUserFavorite)), Is.EqualTo(new[]
        {
            ("source_1", "source_1", false),
            ("source_2", "source_2", false)
        }));
    }

    [Test]
    public async Task GetFavoritesAsync_WhenVersionSourcesAreNull_FallsBackToConfiguredSourceFolders()
    {
        var service = CreateService(sourceFolder: @"D:\Documents|D:\Pictures");
        var version = new VersionDetails { Id = "1", Sources = null };

        var favorites = await service.GetFavoritesAsync(version);

        Assert.That(favorites.Select(x => x.Path), Is.EqualTo(new[] { "Documents", "Pictures" }));
    }

    [Test]
    public async Task GetFavoritesAsync_WhenVersionSourcesArePresent_DoesNotUseConfiguredFolders()
    {
        var service = CreateService(sourceFolder: @"D:\Configured");
        var version = new VersionDetails { Id = "1", Sources = @"E:\BackupSource\photos" };

        var favorites = await service.GetFavoritesAsync(version);

        Assert.That(favorites.Select(x => x.Path), Is.EqualTo(new[] { "photos" }));
    }

    [TestCase(@"\\server\share\data")]
    [TestCase(@"\\server\share\projects\data")]
    public async Task GetFavoritesAsync_NetworkSource_OpensTheStoredFolder(string source)
    {
        var service = CreateService(sourceFolder: "");
        var version = new VersionDetails { Id = "1", Sources = source };

        var favorites = await service.GetFavoritesAsync(version);

        Assert.That(favorites.Select(x => (x.Name, x.Path)), Is.EqualTo(new[] { ("data", "data") }));
    }

    [Test]
    public async Task GetUnchangedItemsAsync_ResolvesFoldersWithOneQueryPerListing()
    {
        var queryManager = new ChangedFoldersQueryManager();
        var service = CreateService(sourceFolder: "", queryManager);
        var changedFolder = new FileOrFolderItem { Name = "Docs", FullPath = @"source\docs" };
        var unchangedFolder = new FileOrFolderItem { Name = "pics", FullPath = @"source\pics" };
        var changedFile = new FileOrFolderItem { Name = "new.txt", IsFile = true, IsChangedInBackup = true };
        var unchangedFile = new FileOrFolderItem { Name = "old.txt", IsFile = true };

        var unchanged = await service.GetUnchangedItemsAsync(
            "2",
            "source",
            [changedFolder, unchangedFolder, changedFile, unchangedFile]);

        Assert.That(unchanged, Is.EquivalentTo(new[] { unchangedFolder, unchangedFile }));
        Assert.That(queryManager.Calls, Is.EqualTo(new[] { ("2", "source") }));
    }

    [Test]
    public async Task GetUnchangedItemsAsync_WithoutParentFolderUsesOnlyFileFlags()
    {
        var queryManager = new ChangedFoldersQueryManager();
        var service = CreateService(sourceFolder: "", queryManager);
        var changedFile = new FileOrFolderItem { Name = "new.txt", IsFile = true, IsChangedInBackup = true };
        var unchangedFile = new FileOrFolderItem { Name = "old.txt", IsFile = true };

        var unchanged = await service.GetUnchangedItemsAsync("2", folderPath: null, [changedFile, unchangedFile]);

        Assert.That(unchanged, Is.EquivalentTo(new[] { unchangedFile }));
        Assert.That(queryManager.Calls, Is.Empty);
    }

    [Test]
    public async Task LoadFolderAsync_WhenChildOnlyContainsSubfolders_ListsChildOnce()
    {
        var service = CreateBrowseService(@"\A\B\C\", @"\A\B\D\");

        var root = await service.LoadFolderAsync("1", "A");
        var child = await service.LoadFolderAsync("1", @"A\B");

        Assert.That(Folders(root), Is.EqualTo(new[] { ("B", @"A\B") }));
        Assert.That(Folders(child), Is.EqualTo(new[] { ("C", @"A\B\C"), ("D", @"A\B\D") }));
    }

    [Test]
    public async Task LoadFolderAsync_WhenChildHasFilesAndSubfolders_ListsChildOnce()
    {
        var service = CreateBrowseService(@"\A\B\", @"\A\B\C\", @"\a\b\D\");

        var snapshot = await service.LoadFolderAsync("1", "A");

        Assert.That(Folders(snapshot), Is.EqualTo(new[] { ("B", @"A\B") }));
    }

    [Test]
    public async Task LoadFolderAsync_WhenEmptyFolderIsRecorded_ListsIt()
    {
        var service = CreateBrowseService(@"\A\", @"\A\Empty\");

        var snapshot = await service.LoadFolderAsync("1", "A");

        Assert.That(Folders(snapshot), Is.EqualTo(new[] { ("Empty", @"A\Empty") }));
    }

    [Test]
    public async Task LoadFolderAsync_WhenFolderNameContainsLikeWildcard_DoesNotListNearMatches()
    {
        var service = CreateBrowseService(@"\A_B\x\", @"\AxB\y\");

        var underscore = await service.LoadFolderAsync("1", "A_B");
        var plain = await service.LoadFolderAsync("1", "AxB");

        Assert.That(Folders(underscore), Is.EqualTo(new[] { ("x", @"A_B\x") }));
        Assert.That(Folders(plain), Is.EqualTo(new[] { ("y", @"AxB\y") }));
    }

    [Test]
    public async Task LoadFolderAsync_WhenFolderHasThousandsOfFiles_ListsEveryFile()
    {
        var queryManager = new BrowseQueryManager(@"\case5\");
        for (var i = 0; i < 5056; i++)
        {
            queryManager.Files.Add(new FileTableRow
            {
                FileName = $"case5_{i:0000}.bin",
                FilePath = @"\case5\",
                FileSize = 1024
            });
        }

        var service = CreateService(queryManager);
        var snapshot = await service.LoadFolderAsync("1", "case5");

        Assert.That(snapshot.Items, Has.Count.EqualTo(5056));
        Assert.That(snapshot.Items.All(x => x.IsFile), Is.True);
        Assert.That(snapshot.Items[0].Name, Is.EqualTo("case5_0000.bin"));
        Assert.That(snapshot.Items[^1].Name, Is.EqualTo("case5_5055.bin"));
    }

    [Test]
    public async Task LoadFolderAsync_WhenFolderHasFiles_ListsDirectFilesAfterFolders()
    {
        var queryManager = new BrowseQueryManager(@"\A\", @"\A\B\");
        queryManager.Files.Add(new FileTableRow { FileName = "readme", FilePath = @"\A\", FileSize = 12 });
        queryManager.Files.Add(new FileTableRow { FileName = "nested", FilePath = @"\A\B\", FileSize = 34 });
        var service = CreateService(queryManager);

        var snapshot = await service.LoadFolderAsync("1", "A");

        Assert.That(
            snapshot.Items.Select(x => (x.Name, x.FullPath, x.IsFile, x.FileSize)),
            Is.EqualTo(new[] { ("B", @"A\B", false, 0d), ("readme", @"\A\", true, 12d) }));
    }

    [Test]
    public async Task LoadFolderAsync_WhenFilesShareAnExtension_ReusesIconsAndClearsFilesWithoutOne()
    {
        var queryManager = new BrowseQueryManager(@"\A\");
        queryManager.Files.Add(new FileTableRow { FileName = "notes.txt", FilePath = @"\A\", FileSize = 12 });
        queryManager.Files.Add(new FileTableRow { FileName = "copy.TXT", FilePath = @"\A\", FileSize = 8 });
        queryManager.Files.Add(new FileTableRow { FileName = "README", FilePath = @"\A\", FileSize = 4 });
        var service = CreateService(queryManager);

        var snapshot = await service.LoadFolderAsync("1", "A");
        var files = snapshot.Items.Where(x => x.IsFile).ToArray();

        Assert.That(files.Select(x => x.Name), Is.EqualTo(new[] { "notes.txt", "copy.TXT", "README" }));
        Assert.That(files[1].Icon16, Is.SameAs(files[0].Icon16));
        Assert.That(files[1].Icon64, Is.SameAs(files[0].Icon64));
        Assert.That(files[2].Icon16, Is.Null);
        Assert.That(files[2].Icon64, Is.Null);
    }

    [Test]
    public async Task SearchFilesAsync_WhenFilesShareAnExtension_ReusesIcons()
    {
        var queryManager = new BrowseQueryManager(@"\A\");
        queryManager.SearchResults.Add(new FileTableRow { FileName = "notes.txt", FilePath = @"\A\", FileSize = 12 });
        queryManager.SearchResults.Add(new FileTableRow { FileName = "copy.txt", FilePath = @"\A\", FileSize = 8 });
        var service = CreateService(queryManager);

        var files = await service.SearchFilesAsync("1", "txt");

        Assert.That(files.Select(x => x.Name), Is.EqualTo(new[] { "notes.txt", "copy.txt" }));
        Assert.That(files[1].Icon16, Is.SameAs(files[0].Icon16));
        Assert.That(files[1].Icon64, Is.SameAs(files[0].Icon64));
    }

    private static (string Name, string FullPath)[] Folders(BrowserContentSnapshot snapshot)
    {
        return snapshot.Items.Where(x => !x.IsFile).Select(x => (x.Name, x.FullPath)).ToArray();
    }

    private static BrowserContentService CreateBrowseService(params string[] storedFolders)
    {
        return CreateService(new BrowseQueryManager(storedFolders));
    }

    private static BrowserContentService CreateService(string sourceFolder, FakeQueryManager? queryManager = null)
    {
        return new BrowserContentService(
            queryManager ?? new UnusedQueryManager(),
            new BrowserFavoritesService(new MemoryLocalSettingsService()),
            new FakeConfigurationManager { SourceFolder = sourceFolder });
    }

    private static BrowserContentService CreateService(FakeQueryManager queryManager)
    {
        return new BrowserContentService(
            queryManager,
            new BrowserFavoritesService(new MemoryLocalSettingsService()),
            new FakeConfigurationManager());
    }

    private sealed class MemoryLocalSettingsService : ILocalSettingsService
    {
        private readonly Dictionary<string, object?> settings = [];

        public Task<T?> ReadSettingAsync<T>(string key)
        {
            if (!settings.TryGetValue(key, out var value))
            {
                return Task.FromResult(default(T));
            }

            return Task.FromResult((T?)value);
        }

        public Task SaveSettingAsync<T>(string key, T value)
        {
            settings[key] = value;
            return Task.CompletedTask;
        }
    }

    private sealed class ChangedFoldersQueryManager : FakeQueryManager
    {
        public List<(string Version, string Path)> Calls { get; } = [];

        public override Task<IReadOnlySet<string>> GetChangedChildFoldersAsync(string versionId, string path)
        {
            Calls.Add((versionId, path));
            return Task.FromResult<IReadOnlySet<string>>(new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "docs" });
        }
    }

    /// <summary>
    /// Stores folder paths as SQLite does (<c>\A\B\</c>) and answers folder lookups like
    /// the engine: the path is a literal, case-insensitive prefix.
    /// </summary>
    private sealed class BrowseQueryManager(params string[] storedFolders) : FakeQueryManager
    {
        public List<FileTableRow> Files { get; } = [];
        public List<FileTableRow> SearchResults { get; } = [];

        public override Task<List<string>> GetFolderListAsync(string version, string path)
        {
            return Task.FromResult(storedFolders
                .Where(x => x.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Trim('\\'))
                .Distinct()
                .ToList());
        }

        public override Task<List<FileTableRow>> GetFilesByVersionAsync(string version, string path)
        {
            return Task.FromResult(Files
                .Where(x => string.Equals(x.FilePath, path, StringComparison.OrdinalIgnoreCase))
                .ToList());
        }

        public override Task<List<FileTableRow>> SearchFilesByVersionAsync(string version, string searchTerm, int limit = 500)
        {
            return Task.FromResult(SearchResults.Take(limit).ToList());
        }
    }

    private sealed class UnusedQueryManager : FakeQueryManager
    {
        public override Task<VersionDetails> GetLastBackupAsync() => Task.FromResult(new VersionDetails());
        public override Task<VersionDetails> GetLastFullBackupAsync() => Task.FromResult(new VersionDetails());
        public override Task<VersionDetails> GetOldestBackupAsync() => Task.FromResult(new VersionDetails());
        public override Task<VersionDetails> GetVersionByIdAsync(string id) => Task.FromResult(new VersionDetails { Id = id });
    }
}
