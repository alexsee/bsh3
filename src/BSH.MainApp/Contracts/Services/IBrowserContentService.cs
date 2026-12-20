// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Models;

namespace BSH.MainApp.Contracts.Services;

public interface IBrowserContentService
{
    Task<IReadOnlyList<BrowserFavoriteItem>> GetFavoritesAsync(VersionDetails version);
    Task<BrowserContentSnapshot> LoadFolderAsync(string version, string path);
    Task<IReadOnlyList<FileOrFolderItem>> SearchFilesAsync(string version, string searchTerms);

    /// <summary>
    /// Returns the items that were not changed in the given backup. Folder items are resolved with
    /// one engine query against <paramref name="folderPath"/>; pass <c>null</c> for listings without
    /// a parent folder, such as search results.
    /// </summary>
    Task<IReadOnlySet<FileOrFolderItem>> GetUnchangedItemsAsync(string version, string? folderPath, IReadOnlyCollection<FileOrFolderItem> items);
    Task AddFavoriteAsync(FileOrFolderItem folder);
    Task RenameFavoriteAsync(BrowserFavoriteItem favorite, string name);
    Task RemoveFavoriteAsync(BrowserFavoriteItem favorite);
    void ClearIconCache();
    FileOrFolderItem? GetFolderForFavorite(FileOrFolderItem? currentItem, IReadOnlyList<FileOrFolderItem> currentFolderPath);
    bool PathsMatch(string left, string right);
}
