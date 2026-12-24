// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Utils;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Utils;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BSH.MainApp.Services;

public class BrowserContentService : IBrowserContentService
{
    private readonly IQueryManager queryManager;
    private readonly IBrowserFavoritesService favoritesService;
    private readonly IConfigurationManager configurationManager;

    public BrowserContentService(
        IQueryManager queryManager,
        IBrowserFavoritesService favoritesService,
        IConfigurationManager configurationManager)
    {
        this.queryManager = queryManager;
        this.favoritesService = favoritesService;
        this.configurationManager = configurationManager;
    }

    public async Task<IReadOnlyList<BrowserFavoriteItem>> GetFavoritesAsync(VersionDetails version)
    {
        var sources = version.Sources;
        if (string.IsNullOrEmpty(sources))
        {
            sources = configurationManager.SourceFolder;
        }

        var sourceFavorites = (sources ?? string.Empty).Split("|", StringSplitOptions.RemoveEmptyEntries)
            .Select(SourceRoot.GetFolderName)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => new BrowserFavoriteItem
            {
                Name = x,
                Path = x,
                IsUserFavorite = false
            });

        var savedFavorites = (await favoritesService.GetFavoritesAsync())
            .Select(x => new BrowserFavoriteItem
            {
                Name = x.Name,
                Path = NormalizeBrowserPath(x.Path),
                IsUserFavorite = x.IsUserFavorite
            });

        return sourceFavorites.Concat(savedFavorites).ToList();
    }

    public async Task<BrowserContentSnapshot> LoadFolderAsync(string version, string path)
    {
        var rootSplit = path.Split("\\", StringSplitOptions.RemoveEmptyEntries);
        var folderPath = BuildFolderPath(rootSplit);
        var folderList = await LoadChildFoldersAsync(version, string.Join("\\", rootSplit));
        var fileList = await LoadFilesAsync(version, path);

        return new BrowserContentSnapshot
        {
            FolderPath = folderPath,
            Items = folderList.Concat(fileList).ToList()
        };
    }

    public async Task<IReadOnlyList<FileOrFolderItem>> SearchFilesAsync(string version, string searchTerms)
    {
        var fileList = (await queryManager.SearchFilesByVersionAsync(version, searchTerms))
            .Select(x => new FileOrFolderItem()
            {
                Name = x.FileName,
                DisplayName = $"{x.FileName} - {x.FilePath.Trim('\\')}",
                FullPath = x.FilePath,
                IsFile = true,
                IsChangedInBackup = x.IsStoredBy(version),
                FileDateModified = x.FileDateModified,
                FileDateCreated = x.FileDateCreated,
                FileSize = x.FileSize
            })
            .ToList();

        await LoadIconsAsync(fileList);
        return fileList;
    }

    public async Task<IReadOnlySet<FileOrFolderItem>> GetUnchangedItemsAsync(
        string version,
        string? folderPath,
        IReadOnlyCollection<FileOrFolderItem> items)
    {
        IReadOnlySet<string> changedFolders = new HashSet<string>();
        if (folderPath != null && items.Any(x => !x.IsFile))
        {
            changedFolders = await queryManager.GetChangedChildFoldersAsync(version, folderPath);
        }

        return items
            .Where(x => x.IsFile ? !x.IsChangedInBackup : !changedFolders.Contains(x.Name))
            .ToHashSet();
    }

    public async Task AddFavoriteAsync(FileOrFolderItem folder)
    {
        await favoritesService.AddFavoriteAsync(new BrowserFavoriteItem
        {
            Name = folder.Name,
            Path = folder.FullPath,
            IsUserFavorite = true
        });
    }

    public async Task RenameFavoriteAsync(BrowserFavoriteItem favorite, string name)
    {
        await favoritesService.RenameFavoriteAsync(favorite, name);
    }

    public async Task RemoveFavoriteAsync(BrowserFavoriteItem favorite)
    {
        await favoritesService.RemoveFavoriteAsync(favorite);
    }

    public void ClearIconCache()
    {
        FileSystemIconHelpers.ClearIconCache();
    }

    public FileOrFolderItem? GetFolderForFavorite(FileOrFolderItem? currentItem, IReadOnlyList<FileOrFolderItem> currentFolderPath)
    {
        if (currentItem?.IsFile == false)
        {
            return currentItem;
        }

        return currentFolderPath.LastOrDefault();
    }

    public bool PathsMatch(string left, string right)
    {
        return NormalizeBrowserPath(left).Equals(NormalizeBrowserPath(right), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lists every direct child folder that has content anywhere below it, including children
    /// that only contain subfolders. The query also returns the current folder itself, which is
    /// not a child and is skipped.
    /// </summary>
    private async Task<IReadOnlyList<FileOrFolderItem>> LoadChildFoldersAsync(string version, string currentPath)
    {
        var prefix = currentPath.Length == 0 ? string.Empty : currentPath + "\\";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folderList = new List<FileOrFolderItem>();

        foreach (var storedPath in await queryManager.GetFolderListAsync(version, '\\' + currentPath + '\\'))
        {
            if (!storedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var childName = storedPath[prefix.Length..].Split('\\')[0];
            if (childName.Length == 0 || !seen.Add(childName))
            {
                continue;
            }

            folderList.Add(new FileOrFolderItem()
            {
                Name = childName,
                DisplayName = childName,
                FullPath = prefix + childName
            });
        }

        return folderList;
    }

    private async Task<IReadOnlyList<FileOrFolderItem>> LoadFilesAsync(string version, string path)
    {
        var fileList = (await queryManager.GetFilesByVersionAsync(version, '\\' + path + '\\'))
            .Select(x => new FileOrFolderItem()
            {
                Name = x.FileName,
                DisplayName = x.FileName,
                FullPath = x.FilePath,
                IsFile = true,
                IsChangedInBackup = x.IsStoredBy(version),
                FileDateModified = x.FileDateModified,
                FileDateCreated = x.FileDateCreated,
                FileSize = x.FileSize
            })
            .ToList();

        await LoadIconsAsync(fileList);
        return fileList;
    }

    private static List<FileOrFolderItem> BuildFolderPath(string[] rootSplit)
    {
        var folderPath = new List<FileOrFolderItem>();
        for (var i = 0; i < rootSplit.Length; i++)
        {
            folderPath.Add(new FileOrFolderItem()
            {
                Name = rootSplit[i],
                DisplayName = rootSplit[i],
                FullPath = string.Join("\\", rootSplit[0..(i + 1)])
            });
        }

        return folderPath;
    }

    private static async Task LoadIconsAsync(IEnumerable<FileOrFolderItem> fileList)
    {
        var icons16 = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
        var icons64 = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in fileList)
        {
            var extension = Path.GetExtension(file.Name);
            if (string.IsNullOrEmpty(extension))
            {
                file.Icon16 = null;
                file.Icon64 = null;
                continue;
            }

            if (!icons16.TryGetValue(extension, out var icon16))
            {
                icon16 = await FileSystemIconHelpers.GetFileIconAsync(file.Name);
                icons16[extension] = icon16;
            }

            if (!icons64.TryGetValue(extension, out var icon64))
            {
                icon64 = await FileSystemIconHelpers.GetFileIconAsync(file.Name, 64);
                icons64[extension] = icon64;
            }

            file.Icon16 = icon16;
            file.Icon64 = icon64;
        }
    }

    private static string NormalizeBrowserPath(string path)
    {
        path ??= string.Empty;
        path = path.Trim('\\');
        if (path.Contains(':'))
        {
            path = path[(path.LastIndexOf("\\") + 1)..];
        }

        return path;
    }
}
