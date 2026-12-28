// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Contracts.ViewModels;
using BSH.MainApp.Helpers;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace BSH.MainApp.ViewModels;

public partial class BrowserViewModel : ObservableObject, INavigationAware
{
    private readonly IQueryManager queryManager;
    private readonly IJobService jobService;
    private readonly IBackupService backupService;
    private readonly IPresentationService presentationService;
    private readonly IBrowserContentService browserContentService;
    private readonly IBrowserDialogService browserDialogService;
    private readonly IBrowserPreviewService browserPreviewService;
    private readonly IBrowserViewPreferencesService viewPreferencesService;
    private readonly Dictionary<string, Task<VersionChangeStatistics>> versionStatisticsCache = [];
    private long contentRequestId;
    private long fileDetailsRequestId;
    private long changeHighlightRequestId;
    private string? itemsVersionId;
    private string? itemsFolderPath;
    private bool suppressSearchTermsChanged;
    private bool suppressInfoPaneChanged;
    private bool suppressFavoriteChanged;
    private bool suppressVersionSelectionChanged;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreFileToCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAllToCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteMultipleBackupsCommand))]
    [NotifyCanExecuteChangedFor(nameof(NavigateToPreviousVersionCommand))]
    [NotifyCanExecuteChangedFor(nameof(NavigateToNextVersionCommand))]
    [NotifyCanExecuteChangedFor(nameof(EditBackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteBackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(LockBackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(UpFolderCommand))]
    public partial VersionDetails? CurrentVersion { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreFileToCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreAllToCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowFilePreviewCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddFolderToFavoritesCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedContentCommand))]
    public partial FileOrFolderItem? CurrentItem { get; set; }

    [ObservableProperty]
    public partial FileDetails? CurrentFileDetails { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingFileDetails { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameFavoriteCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveFavoriteCommand))]
    public partial BrowserFavoriteItem? CurrentFavorite { get; set; }

    [ObservableProperty]
    public partial string SearchTerms { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CommittedSearchTerms { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchPathLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSearchMode { get; set; }

    [ObservableProperty]
    public partial bool ShowSearchEmptyState { get; set; }

    [ObservableProperty]
    public partial bool ToggleInfoPane { get; set; } = false;

    [ObservableProperty]
    public partial bool IsMultiSelectMode { get; set; }

    [ObservableProperty]
    public partial bool HasVersions { get; set; } = false;

    /// <summary>
    /// Dims listed items that the selected backup did not change. Session-only; starts off.
    /// </summary>
    [ObservableProperty]
    public partial bool HighlightChanges { get; set; }

    [ObservableProperty]
    public partial BrowserSortColumn SortColumn { get; private set; }

    [ObservableProperty]
    public partial bool SortDescending { get; private set; }

    public ObservableCollection<FileOrFolderItem> CurrentFolderPath { get; set; } = [];

    public ObservableCollection<BrowserFavoriteItem> Favorites { get; set; } = [];

    public ObservableCollection<FileOrFolderItem> Items { get; set; } = [];

    /// <summary>
    /// Raised right after <see cref="Items"/> was refilled for the same folder or search,
    /// so the page can keep its scroll position.
    /// </summary>
    public event EventHandler? ListingReloaded;

    /// <summary>
    /// Raised right after <see cref="Items"/> was refilled in another order while items were selected.
    /// Carries those items, so the page can select them again.
    /// </summary>
    public event EventHandler<IReadOnlyList<FileOrFolderItem>>? ListingSorted;

    public ObservableCollection<FileOrFolderItem> SelectedItems { get; } = [];

    public ObservableCollection<VersionDetails> Versions { get; set; } = [];

    public FileOrFolderItem? InfoPaneItem => CurrentItem
        ?? (IsSearchMode ? null : CurrentFolderPath.LastOrDefault());

    public BrowserViewModel(
        IQueryManager queryManager,
        IJobService jobService,
        IBackupService backupService,
        IPresentationService presentationService,
        IBrowserContentService browserContentService,
        IBrowserDialogService browserDialogService,
        IBrowserPreviewService browserPreviewService,
        IBrowserViewPreferencesService viewPreferencesService)
    {
        this.queryManager = queryManager;
        this.jobService = jobService;
        this.backupService = backupService;
        this.presentationService = presentationService;
        this.browserContentService = browserContentService;
        this.browserDialogService = browserDialogService;
        this.browserPreviewService = browserPreviewService;
        this.viewPreferencesService = viewPreferencesService;
        SelectedItems.CollectionChanged += OnSelectedItemsChanged;
        CurrentFolderPath.CollectionChanged += (_, _) => OnPropertyChanged(nameof(InfoPaneItem));
    }

    partial void OnToggleInfoPaneChanged(bool value)
    {
        _ = LoadFileDetailsAsync();
        if (suppressInfoPaneChanged)
        {
            return;
        }

        _ = PersistInfoPaneVisibleAsync(value);
    }

    public async Task LoadViewPreferencesAsync()
    {
        suppressInfoPaneChanged = true;
        try
        {
            ToggleInfoPane = await viewPreferencesService.GetInfoPaneVisibleAsync();
        }
        catch (Exception ex)
        {
            // Preference restore must not disrupt browsing; keep the default pane state.
            Log.Warning(ex, "BrowserViewModel.LoadViewPreferencesAsync ignored an exception.");
        }
        finally
        {
            suppressInfoPaneChanged = false;
        }
    }

    private async Task PersistInfoPaneVisibleAsync(bool value)
    {
        try
        {
            await viewPreferencesService.SetInfoPaneVisibleAsync(value);
        }
        catch (Exception ex)
        {
            // Preference persistence must not disrupt browsing.
            Log.Warning(ex, "BrowserViewModel.PersistInfoPaneVisibleAsync ignored an exception.");
        }
    }

    // Fire-and-forget on the UI thread: GetDimmedItemsAsync catches and logs lookup failures,
    // and a newer toggle or listing supersedes this update through changeHighlightRequestId.
    partial void OnHighlightChangesChanged(bool value) => _ = ApplyChangeHighlightAsync();

    private async Task ApplyChangeHighlightAsync()
    {
        var requestId = Interlocked.Increment(ref changeHighlightRequestId);
        var items = Items.ToList();
        var dimmedItems = await GetDimmedItemsAsync(itemsVersionId, itemsFolderPath, items);
        if (requestId != Interlocked.Read(ref changeHighlightRequestId))
        {
            return;
        }

        foreach (var item in items)
        {
            item.IsDimmed = dimmedItems.Contains(item);
        }
    }

    private async Task<IReadOnlySet<FileOrFolderItem>> GetDimmedItemsAsync(
        string? version,
        string? folderPath,
        IReadOnlyCollection<FileOrFolderItem> items)
    {
        if (!HighlightChanges || version == null || items.Count == 0)
        {
            return new HashSet<FileOrFolderItem>();
        }

        try
        {
            return await browserContentService.GetUnchangedItemsAsync(version, folderPath, items);
        }
        catch (Exception ex)
        {
            // Highlighting is a visual aid; a failed lookup must not block browsing.
            Serilog.Log.Error(ex, "Failed to highlight changes in the backup browser");
            return new HashSet<FileOrFolderItem>();
        }
    }

    partial void OnCurrentItemChanged(FileOrFolderItem? value)
    {
        OnPropertyChanged(nameof(InfoPaneItem));
        _ = LoadFileDetailsAsync();
    }

    partial void OnCurrentVersionChanged(VersionDetails? value) => _ = LoadFileDetailsAsync();

    private async Task LoadFileDetailsAsync()
    {
        var requestId = Interlocked.Increment(ref fileDetailsRequestId);
        var item = CurrentItem;
        var version = CurrentVersion;
        CurrentFileDetails = null;
        if (!ToggleInfoPane || item is not { IsFile: true } || version == null)
        {
            IsLoadingFileDetails = false;
            return;
        }

        IsLoadingFileDetails = true;
        try
        {
            var details = await queryManager.GetFileDetailsAsync(version.Id, item.Name, item.FullPath);
            if (requestId != Interlocked.Read(ref fileDetailsRequestId))
            {
                return;
            }

            if (details != null)
            {
                details.AvailableVersions = details.AvailableVersions
                    .Select(available => available with
                    {
                        Backup = Versions.FirstOrDefault(candidate => candidate.Id == available.Backup.Id) ?? available.Backup
                    })
                    .ToArray();
            }

            CurrentFileDetails = details;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to load backup browser file details");
        }
        finally
        {
            if (requestId == Interlocked.Read(ref fileDetailsRequestId))
            {
                IsLoadingFileDetails = false;
            }
        }
    }

    private bool CanUpFolder() => !IsSearchMode && CurrentVersion != null && CurrentFolderPath.Count > 1;
    private bool HasFileOrFolderSelected() => CurrentVersion != null && (SelectedItems.Count > 0 || CurrentItem != null);
    private bool CanRestoreAll() => !IsSearchMode && CurrentVersion != null && CurrentFolderPath.Count > 0;
    private bool HasVersionSelected() => CurrentVersion != null;
    private bool HasFileSelected() => CurrentItem != null && CurrentItem.IsFile;
    private bool HasUserFavoriteSelected() => CurrentFavorite?.IsUserFavorite == true;
    private bool CanNavigateAcrossVersions() => CurrentVersion != null
        && ((IsSearchMode && !string.IsNullOrWhiteSpace(CommittedSearchTerms)) || CurrentFolderPath.Count > 0);

    private void OnSelectedItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RestoreFileCommand.NotifyCanExecuteChanged();
        RestoreFileToCommand.NotifyCanExecuteChanged();
        DeleteSelectedContentCommand.NotifyCanExecuteChanged();
    }

    partial void OnSearchTermsChanged(string value)
    {
        if (suppressSearchTermsChanged)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value) && IsSearchMode)
        {
            _ = ClearSearchAsync();
        }
    }

    [RelayCommand]
    private async Task CommitSearch()
    {
        if (CurrentVersion == null)
        {
            return;
        }

        var requestId = BeginContentRequest();
        if (string.IsNullOrWhiteSpace(SearchTerms))
        {
            await ClearSearchAsync(requestId);
            return;
        }

        await LoadSearchResultsAsync(CurrentVersion.Id, SearchTerms.Trim(), requestId);
    }

    private async Task ClearSearchAsync(long? requestId = null)
    {
        if (CurrentVersion == null)
        {
            ResetSearchChrome();
            NotifyContentCommandsChanged();
            return;
        }

        if (CurrentFolderPath.Count > 0)
        {
            await LoadFolderAsync(CurrentVersion.Id, CurrentFolderPath[^1].FullPath, requestId ?? BeginContentRequest());
            return;
        }

        ResetSearchChrome();
        Items.Clear();
        NotifyContentCommandsChanged();
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private Task LoadVersion()
    {
        if (suppressVersionSelectionChanged)
        {
            return Task.CompletedTask;
        }

        return LoadVersionCoreAsync();
    }

    private async Task LoadVersionCoreAsync()
    {
        if (CurrentVersion == null)
        {
            return;
        }

        var preservedItem = CurrentItem;
        var preservedPath = GetPathToPreserve();
        var searchTerms = CommittedSearchTerms;
        var wasSearching = IsSearchMode && !string.IsNullOrWhiteSpace(searchTerms);

        await LoadFavoritesAsync();
        if (Favorites.Count == 0)
        {
            return;
        }

        if (wasSearching)
        {
            SelectFavoriteForPath(preservedPath ?? Favorites[0].Path);
            await LoadSearchResultsAsync(CurrentVersion.Id, searchTerms, BeginContentRequest());
            RestorePreservedItem(preservedItem);
            return;
        }

        var pathToLoad = preservedPath;
        if (string.IsNullOrEmpty(pathToLoad))
        {
            pathToLoad = Favorites[0].Path;
            preservedItem = null;
        }

        SelectFavoriteForPath(pathToLoad);

        ClearSearchTerms();
        await LoadFolderAsync(CurrentVersion.Id, pathToLoad, BeginContentRequest());
        RestorePreservedItem(preservedItem);
    }

    [RelayCommand]
    private async Task LoadFavorite()
    {
        if (suppressFavoriteChanged || CurrentVersion == null || CurrentFavorite == null)
        {
            return;
        }

        ClearSearchTerms();
        await LoadFolderAsync(CurrentVersion.Id, CurrentFavorite.Path, BeginContentRequest());
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private async Task LoadFolder()
    {
        if (CurrentItem == null || CurrentItem.IsFile || CurrentVersion == null)
        {
            return;
        }

        ClearSearchTerms();
        await LoadFolderAsync(CurrentVersion.Id, CurrentItem.FullPath, BeginContentRequest());
    }

    [RelayCommand(CanExecute = nameof(CanUpFolder))]
    private async Task UpFolder()
    {
        if (CurrentFolderPath.Count < 2 || CurrentVersion == null)
        {
            return;
        }

        ClearSearchTerms();
        await LoadFolderAsync(CurrentVersion.Id, CurrentFolderPath[^2].FullPath, BeginContentRequest());
    }

    [RelayCommand]
    private async Task Refresh()
    {
        if (CurrentVersion == null || CurrentFolderPath.Count == 0)
        {
            return;
        }

        var versionId = CurrentVersion.Id;
        var currentFolder = CurrentFolderPath[^1].FullPath;
        var searchTerms = CommittedSearchTerms;
        var wasSearching = IsSearchMode && !string.IsNullOrWhiteSpace(searchTerms);

        LoadVersions();

        // Selecting the backup would load the folder too, and a second load loses the scroll position.
        SetCurrentVersionWithoutLoading(Versions.First(x => x.Id == versionId));

        var requestId = BeginContentRequest();
        await LoadFavoritesAsync();
        if (Favorites.Count > 0)
        {
            SelectFavoriteForPath(currentFolder);
        }

        if (wasSearching)
        {
            await LoadSearchResultsAsync(versionId, searchTerms, requestId);
        }
        else
        {
            await LoadFolderAsync(versionId, currentFolder, requestId);
        }
    }

    /// <summary>
    /// Sorts by a column. Choosing the current column again reverses the order.
    /// </summary>
    [RelayCommand]
    private void SortBy(BrowserSortColumn column)
    {
        SortDescending = column == SortColumn && !SortDescending;
        SortColumn = column;

        var currentItem = CurrentItem;
        var selectedItems = SelectedItems.ToList();
        CurrentItem = null;
        FillItems(Items.ToList());
        CurrentItem = currentItem;
        if (selectedItems.Count > 0)
        {
            ListingSorted?.Invoke(this, selectedItems);
        }
    }

    [RelayCommand]
    private async Task LoadFolderWithParam(FileOrFolderItem selectedItem)
    {
        if (selectedItem == null || CurrentVersion == null)
        {
            return;
        }

        ClearSearchTerms();
        await LoadFolderAsync(CurrentVersion.Id, selectedItem.FullPath, BeginContentRequest());
    }

    [RelayCommand(CanExecute = nameof(HasFileOrFolderSelected))]
    private async Task RestoreFile()
    {
        await RestoreSelectedAsync(destination: string.Empty);
    }

    [RelayCommand(CanExecute = nameof(HasFileOrFolderSelected))]
    private async Task RestoreFileTo()
    {
        var destination = await browserDialogService.PickRestoreDestinationFolderAsync();
        if (destination == null)
        {
            return;
        }

        await RestoreSelectedAsync(destination);
    }

    [RelayCommand(CanExecute = nameof(CanRestoreAll))]
    private async Task RestoreAll()
    {
        await RestoreCurrentFolderAsync(destination: string.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanRestoreAll))]
    private async Task RestoreAllTo()
    {
        var destination = await browserDialogService.PickRestoreDestinationFolderAsync();
        if (destination == null)
        {
            return;
        }

        await RestoreCurrentFolderAsync(destination);
    }

    private async Task RestoreSelectedAsync(string destination)
    {
        if (CurrentVersion == null)
        {
            return;
        }

        var items = GetSelectedItems();
        if (items.Count == 0)
        {
            return;
        }

        var paths = items.Select(ToRestorePath).ToList();
        if (paths.Count == 1)
        {
            await jobService.RestoreBackupAsync(CurrentVersion.Id, paths[0], destination);
            return;
        }

        await jobService.RestoreBackupAsync(CurrentVersion.Id, paths, destination);
    }

    private List<FileOrFolderItem> GetSelectedItems()
    {
        if (SelectedItems.Count > 0)
        {
            return [.. SelectedItems];
        }

        return CurrentItem == null ? [] : [CurrentItem];
    }

    private static string ToRestorePath(FileOrFolderItem item)
    {
        return item.IsFile
            ? item.FullPath + item.Name
            : ToFolderRestorePath(item.FullPath);
    }

    private async Task RestoreCurrentFolderAsync(string destination)
    {
        if (CurrentVersion == null || CurrentFolderPath.Count == 0 || CurrentFolderPath[^1] == null)
        {
            return;
        }

        await jobService.RestoreBackupAsync(
            CurrentVersion.Id,
            ToFolderRestorePath(CurrentFolderPath[^1].FullPath),
            destination);
    }

    /// <summary>
    /// Formats a browser folder path for RestoreJob folder-mode restores.
    /// </summary>
    private static string ToFolderRestorePath(string path)
    {
        path ??= string.Empty;
        path = path.Trim('\\');
        if (string.IsNullOrEmpty(path))
        {
            return "\\";
        }

        return "\\" + path + "\\";
    }

    /// <summary>
    /// Returns the selected file if the given backup contains it, otherwise null.
    /// </summary>
    private FileOrFolderItem? GetCurrentFileIn(VersionDetails version) =>
        CurrentItem is { IsFile: true } item
            && CurrentFileDetails?.AvailableVersions.Any(x => x.Backup.Id == version.Id) == true
            ? item
            : null;

    [RelayCommand]
    private async Task JumpToFileVersion(VersionDetails version)
    {
        var item = GetCurrentFileIn(version);
        var matchingVersion = Versions.FirstOrDefault(x => x.Id == version.Id);
        if (item == null || matchingVersion == null)
        {
            return;
        }

        SetCurrentVersionWithoutLoading(matchingVersion);

        var requestId = BeginContentRequest();
        await LoadFavoritesAsync();
        if (!IsCurrentContentRequest(requestId) || CurrentVersion != matchingVersion)
        {
            return;
        }

        var folderPath = item.FullPath.Trim('\\');
        if (Favorites.Count > 0)
        {
            SelectFavoriteForPath(folderPath);
        }
        ClearSearchTerms();
        await LoadFolderAsync(version.Id, folderPath, requestId);
        if (IsCurrentContentRequest(requestId))
        {
            RestorePreservedItem(item);
        }
    }

    [RelayCommand]
    private async Task RestoreFileVersion(VersionDetails version)
    {
        var item = GetCurrentFileIn(version);
        if (item == null)
        {
            return;
        }

        await jobService.RestoreBackupAsync(version.Id, ToRestorePath(item), string.Empty);
    }

    [RelayCommand]
    private async Task RestoreFileVersionTo(VersionDetails version)
    {
        var item = GetCurrentFileIn(version);
        if (item == null)
        {
            return;
        }

        var destination = await browserDialogService.PickRestoreDestinationFolderAsync();
        if (destination == null)
        {
            return;
        }

        await jobService.RestoreBackupAsync(version.Id, ToRestorePath(item), destination);
    }

    [RelayCommand]
    private async Task PreviewFileVersion(VersionDetails version)
    {
        var item = GetCurrentFileIn(version);
        if (item == null)
        {
            return;
        }

        await browserPreviewService.PreviewFileAsync(version.Id, item.Name, item.FullPath);
    }

    [RelayCommand(CanExecute = nameof(HasFileSelected))]
    private async Task ShowFilePreview()
    {
        if (CurrentItem == null || CurrentVersion == null)
        {
            return;
        }

        await browserPreviewService.PreviewFileAsync(CurrentVersion.Id, CurrentItem.Name, CurrentItem.FullPath);
    }

    [RelayCommand(CanExecute = nameof(CanAddFolderToFavorites))]
    private async Task AddFolderToFavorites()
    {
        var folder = GetFolderForFavorite();
        if (folder == null)
        {
            return;
        }

        await browserContentService.AddFavoriteAsync(folder);
        await LoadFavoritesAsync();
        CurrentFavorite = Favorites.FirstOrDefault(x => browserContentService.PathsMatch(x.Path, folder.FullPath)) ?? CurrentFavorite;
    }

    [RelayCommand(CanExecute = nameof(HasUserFavoriteSelected))]
    private async Task RenameFavorite()
    {
        if (CurrentFavorite?.IsUserFavorite != true)
        {
            return;
        }

        var name = await browserDialogService.ShowRenameFavoriteWindowAsync(CurrentFavorite);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        await browserContentService.RenameFavoriteAsync(CurrentFavorite, name);
        var path = CurrentFavorite.Path;
        await LoadFavoritesAsync();
        CurrentFavorite = Favorites.FirstOrDefault(x => browserContentService.PathsMatch(x.Path, path));
    }

    [RelayCommand(CanExecute = nameof(HasUserFavoriteSelected))]
    private async Task RemoveFavorite()
    {
        if (CurrentFavorite?.IsUserFavorite != true)
        {
            return;
        }

        await browserContentService.RemoveFavoriteAsync(CurrentFavorite);
        await LoadFavoritesAsync();
        CurrentFavorite = Favorites.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanNavigateAcrossVersions))]
    private async Task NavigateToPreviousVersion()
    {
        await NavigateToContainingVersionAsync(previous: true);
    }

    [RelayCommand(CanExecute = nameof(CanNavigateAcrossVersions))]
    private async Task NavigateToNextVersion()
    {
        await NavigateToContainingVersionAsync(previous: false);
    }

    [RelayCommand(CanExecute = nameof(HasFileOrFolderSelected))]
    private async Task DeleteSelectedContent()
    {
        var version = CurrentVersion;
        var items = GetSelectedItems();
        if (version == null || items.Count == 0)
        {
            return;
        }

        var selection = items.Select(item => new DeleteContentTarget(item.IsFile ? item.Name : null, item.FullPath)).ToArray();
        var versionsByItem = await queryManager.GetAvailableVersionsForDeleteAsync(selection);
        var candidates = selection.Zip(versionsByItem).ToArray();
        var targets = await browserDialogService.ShowDeleteSelectedContentWindowAsync(candidates);
        if (targets.Count == 0)
        {
            return;
        }

        if (targets.Count == 1)
        {
            var target = targets[0];
            await jobService.DeleteSingleFileAsync(target.FileName ?? string.Empty, target.Path, versionIds: target.VersionIds);
        }
        else
        {
            await jobService.DeleteSelectedFilesAsync(targets);
        }

        await Refresh();
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private async Task DeleteMultipleBackups()
    {
        if (Versions.Count == 0)
        {
            LoadVersions();
        }

        var versionsToDelete = await browserDialogService.ShowDeleteBackupsWindowAsync(Versions.ToList());
        if (versionsToDelete.Count == 0)
        {
            return;
        }

        await jobService.DeleteBackupsAsync(versionsToDelete.ToList());

        LoadVersions();
        if (Versions.Count == 0)
        {
            CurrentVersion = null;
            Items.Clear();
            CurrentFolderPath.Clear();
            return;
        }

        CurrentVersion = Versions.FirstOrDefault(x => !versionsToDelete.Contains(x.Id)) ?? Versions[0];
        await LoadVersion();
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private async Task EditBackup()
    {
        // The edit window does not block the browser, so the selection can change while it is open.
        var version = CurrentVersion;
        if (version == null)
        {
            return;
        }

        var existingBackupViewModel = new EditBackupViewModel
        {
            Title = version.Title,
            Description = version.Description,
        };

        var (result, viewModel) = await presentationService.ShowEditBackupWindowAsync(existingBackupViewModel);
        if (result)
        {
            await backupService.UpdateVersionAsync(version.Id, new VersionDetails { Title = viewModel.Title, Description = viewModel.Description?.ReplaceLineEndings() });
            await Refresh();
        }
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private async Task DeleteBackup()
    {
        if (CurrentVersion == null)
        {
            return;
        }

        var result = await presentationService.ShowDeleteBackupWindowAsync();
        if (result)
        {
            await jobService.DeleteBackupAsync(CurrentVersion.Id);

            LoadVersions();

            if (Versions.Count > 0)
            {
                CurrentVersion = Versions[0];
                await LoadVersion();
            }
        }
    }

    [RelayCommand(CanExecute = nameof(HasVersionSelected))]
    private async Task LockBackup()
    {
        if (CurrentVersion == null)
        {
            return;
        }

        await backupService.SetStableAsync(CurrentVersion.Id, !CurrentVersion.Stable);
        await Refresh();
    }

    [RelayCommand]
    private async Task GoHome()
    {
        await presentationService.ShowMainWindowAsync();
    }

    public async Task<VersionChangeStatistics> GetVersionChangeStatisticsAsync(string versionId)
    {
        if (!versionStatisticsCache.TryGetValue(versionId, out var statisticsTask))
        {
            statisticsTask = queryManager.GetVersionChangeStatisticsAsync(versionId);
            versionStatisticsCache.Add(versionId, statisticsTask);
        }

        try
        {
            return await statisticsTask;
        }
        catch
        {
            // A failed request must not evict a newer request started after a refresh.
            if (versionStatisticsCache.TryGetValue(versionId, out var cachedTask)
                && ReferenceEquals(cachedTask, statisticsTask))
            {
                versionStatisticsCache.Remove(versionId);
            }

            throw;
        }
    }

    private void LoadVersions()
    {
        versionStatisticsCache.Clear();
        var backupVersions = queryManager.GetVersions(true);

        Versions.Clear();
        HasVersions = backupVersions.Count > 0;
        backupVersions.ForEach(Versions.Add);
    }

    private async Task LoadFavoritesAsync()
    {
        if (CurrentVersion == null)
        {
            return;
        }

        var favorites = await browserContentService.GetFavoritesAsync(CurrentVersion);
        suppressFavoriteChanged = true;
        try
        {
            Favorites.Clear();
            foreach (var favorite in favorites)
            {
                Favorites.Add(favorite);
            }
        }
        finally
        {
            suppressFavoriteChanged = false;
        }
    }

    private string? GetPathToPreserve()
    {
        if (CurrentItem != null)
        {
            return CurrentItem.FullPath?.Trim('\\');
        }

        if (CurrentFolderPath.Count > 0)
        {
            return CurrentFolderPath[^1].FullPath;
        }

        return null;
    }

    private void SelectFavoriteForPath(string path)
    {
        var match = Favorites.FirstOrDefault(x => browserContentService.PathsMatch(x.Path, path))
            ?? Favorites
                .Where(x => path.StartsWith(x.Path + "\\", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Path.Length)
                .FirstOrDefault()
            ?? Favorites[0];

        suppressFavoriteChanged = true;
        try
        {
            CurrentFavorite = match;
        }
        finally
        {
            suppressFavoriteChanged = false;
        }
    }

    private void RestorePreservedItem(FileOrFolderItem? preservedItem)
    {
        if (preservedItem == null)
        {
            return;
        }

        if (preservedItem.IsFile)
        {
            CurrentItem = Items.FirstOrDefault(x => x.IsFile
                && string.Equals(x.Name, preservedItem.Name, StringComparison.OrdinalIgnoreCase)
                && browserContentService.PathsMatch(x.FullPath, preservedItem.FullPath));
            return;
        }

        CurrentItem = CurrentFolderPath.LastOrDefault(x => browserContentService.PathsMatch(x.FullPath, preservedItem.FullPath))
            ?? preservedItem;
    }

    private void SetCurrentVersionWithoutLoading(VersionDetails version)
    {
        suppressVersionSelectionChanged = true;
        try
        {
            CurrentVersion = version;
        }
        finally
        {
            suppressVersionSelectionChanged = false;
        }
    }

    private async Task NavigateToContainingVersionAsync(bool previous)
    {
        if (CurrentVersion == null)
        {
            return;
        }

        string? versionId;
        if (IsSearchMode && !string.IsNullOrWhiteSpace(CommittedSearchTerms))
        {
            versionId = previous
                ? await queryManager.GetBackVersionWhereFileAsync(CurrentVersion.Id, CommittedSearchTerms)
                : await queryManager.GetNextVersionWhereFileAsync(CurrentVersion.Id, CommittedSearchTerms);
        }
        else if (CurrentFolderPath.Count > 0)
        {
            var path = CurrentFolderPath[^1].FullPath;
            versionId = previous
                ? await queryManager.GetBackVersionWhereFilesInFolderAsync(CurrentVersion.Id, path)
                : await queryManager.GetNextVersionWhereFilesInFolderAsync(CurrentVersion.Id, path);
        }
        else
        {
            return;
        }

        if (string.IsNullOrEmpty(versionId))
        {
            return;
        }

        // Bind the backup list to the instance already in Versions. A fresh
        // GetVersionByIdAsync object is not in that collection, so the TwoWay
        // SelectedItem binding would snap CurrentVersion back and look like a no-op refresh.
        var matchingVersion = Versions.FirstOrDefault(x => x.Id == versionId)
            ?? await queryManager.GetVersionByIdAsync(versionId);
        if (matchingVersion == null)
        {
            return;
        }

        SetCurrentVersionWithoutLoading(matchingVersion);

        await LoadVersionCoreAsync();
    }

    private async Task LoadFolderAsync(string version, string path, long requestId)
    {
        var snapshot = await browserContentService.LoadFolderAsync(version, path);
        if (!IsCurrentContentRequest(requestId))
        {
            return;
        }

        var highlightChanges = HighlightChanges;
        var dimmedItems = await GetDimmedItemsAsync(version, path, snapshot.Items);
        if (!IsCurrentContentRequest(requestId))
        {
            return;
        }

        // A search has no folder path, so leaving it is not a reload.
        var isReload = itemsFolderPath != null && browserContentService.PathsMatch(itemsFolderPath, path);
        ResetSearchChrome();
        CurrentItem = null;
        CurrentFolderPath.Clear();
        foreach (var folder in snapshot.FolderPath)
        {
            CurrentFolderPath.Add(folder);
        }
        ReplaceItems(snapshot.Items, dimmedItems, version, path, isReload);
        NotifyContentCommandsChanged();
        ReapplyChangeHighlightIfToggled(highlightChanges);
    }

    private async Task LoadSearchResultsAsync(string version, string searchTerms, long requestId)
    {
        var fileList = await browserContentService.SearchFilesAsync(version, searchTerms);
        if (!IsCurrentContentRequest(requestId))
        {
            return;
        }

        var highlightChanges = HighlightChanges;
        var dimmedItems = await GetDimmedItemsAsync(version, folderPath: null, fileList);
        if (!IsCurrentContentRequest(requestId))
        {
            return;
        }

        var isReload = IsSearchMode && CommittedSearchTerms == searchTerms;
        IsSearchMode = true;
        CommittedSearchTerms = searchTerms;
        SearchPathLabel = FormatSearchPathLabel(searchTerms);
        ShowSearchEmptyState = fileList.Count == 0;
        CurrentItem = null;
        ReplaceItems(fileList, dimmedItems, version, folderPath: null, isReload);
        NotifyContentCommandsChanged();
        ReapplyChangeHighlightIfToggled(highlightChanges);
    }

    private static string FormatSearchPathLabel(string searchTerms)
    {
        var format = "Browser_Search_Results".GetLocalizedOrKey();
        if (string.IsNullOrEmpty(format) || !format.Contains("{0}", StringComparison.Ordinal))
        {
            format = "Search result for \"{0}\"";
        }

        return string.Format(format, searchTerms);
    }

    private void ResetSearchChrome()
    {
        IsSearchMode = false;
        ShowSearchEmptyState = false;
        CommittedSearchTerms = string.Empty;
        SearchPathLabel = string.Empty;
    }

    private long BeginContentRequest() => Interlocked.Increment(ref contentRequestId);

    private bool IsCurrentContentRequest(long requestId) => Interlocked.Read(ref contentRequestId) == requestId;

    private void ClearSearchTerms()
    {
        if (SearchTerms.Length == 0)
        {
            return;
        }

        suppressSearchTermsChanged = true;
        SearchTerms = string.Empty;
        suppressSearchTermsChanged = false;
    }

    private void ReplaceItems(
        IReadOnlyList<FileOrFolderItem> items,
        IReadOnlySet<FileOrFolderItem> dimmedItems,
        string version,
        string? folderPath,
        bool isReload)
    {
        // A pending highlight update targets the previous listing.
        Interlocked.Increment(ref changeHighlightRequestId);
        itemsVersionId = version;
        itemsFolderPath = folderPath;
        SelectedItems.Clear();
        foreach (var item in items)
        {
            item.IsDimmed = dimmedItems.Contains(item);
        }

        FillItems(items);

        if (isReload)
        {
            ListingReloaded?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FillItems(IReadOnlyList<FileOrFolderItem> items)
    {
        var sortedItems = BrowserItemSorter.Sort(items, SortColumn, SortDescending);
        Items.Clear();
        foreach (var item in sortedItems)
        {
            Items.Add(item);
        }
    }

    /// <summary>
    /// Recomputes dimming when the toggle changed while the listing was loading.
    /// </summary>
    private void ReapplyChangeHighlightIfToggled(bool highlightChangesWhenLoaded)
    {
        if (HighlightChanges != highlightChangesWhenLoaded)
        {
            // Same ownership as OnHighlightChangesChanged.
            _ = ApplyChangeHighlightAsync();
        }
    }

    private void NotifyContentCommandsChanged()
    {
        OnPropertyChanged(nameof(InfoPaneItem));
        LoadVersionCommand.NotifyCanExecuteChanged();
        LoadFolderCommand.NotifyCanExecuteChanged();
        UpFolderCommand.NotifyCanExecuteChanged();
        RestoreAllCommand.NotifyCanExecuteChanged();
        RestoreAllToCommand.NotifyCanExecuteChanged();
        RestoreFileCommand.NotifyCanExecuteChanged();
        RestoreFileToCommand.NotifyCanExecuteChanged();
        AddFolderToFavoritesCommand.NotifyCanExecuteChanged();
        NavigateToPreviousVersionCommand.NotifyCanExecuteChanged();
        NavigateToNextVersionCommand.NotifyCanExecuteChanged();
        DeleteSelectedContentCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddFolderToFavorites() => GetFolderForFavorite() != null;

    private FileOrFolderItem? GetFolderForFavorite() => browserContentService.GetFolderForFavorite(CurrentItem, CurrentFolderPath);

    public async void OnNavigatedTo(object parameter)
    {
        // Restore layout prefs in parallel so a slow/failed settings read cannot block browsing.
        var preferencesTask = LoadViewPreferencesAsync();

        LoadVersions();

        if (Versions.Count > 0)
        {
            CurrentVersion = Versions[0];
            await LoadVersion();
        }

        await preferencesTask;
    }

    public void OnNavigatedFrom()
    {
        Interlocked.Increment(ref fileDetailsRequestId);
        browserContentService.ClearIconCache();
    }
}
