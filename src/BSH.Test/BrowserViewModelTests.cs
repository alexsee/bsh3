// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using BSH.MainApp.ViewModels;
using BSH.MainApp.ViewModels.Windows;
using BSH.Test.Fakes;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;

namespace BSH.Test;

public class BrowserViewModelTests
{
    [Test]
    public async Task VersionStatisticsReusePendingAndCompletedRequestsPerVersion()
    {
        var pending = new TaskCompletionSource<VersionChangeStatistics>();
        var queryManager = new BrowserQueryManager { StatisticsTask = pending.Task };
        var viewModel = CreateViewModel(queryManager);

        var first = viewModel.GetVersionChangeStatisticsAsync("1");
        var repeated = viewModel.GetVersionChangeStatisticsAsync("1");
        pending.SetResult(new VersionChangeStatistics(1, 4, 5));

        Assert.That(await first, Is.EqualTo(new VersionChangeStatistics(1, 4, 5)));
        Assert.That(await repeated, Is.EqualTo(new VersionChangeStatistics(1, 4, 5)));
        queryManager.StatisticsTask = Task.FromResult(new VersionChangeStatistics(2, 0, 0));
        Assert.That(await viewModel.GetVersionChangeStatisticsAsync("1"), Is.EqualTo(new VersionChangeStatistics(1, 4, 5)));
        Assert.That(await viewModel.GetVersionChangeStatisticsAsync("2"), Is.EqualTo(new VersionChangeStatistics(2, 0, 0)));
        Assert.That(queryManager.StatisticsCalls, Is.EqualTo(new[] { "1", "2" }));
    }

    [Test]
    public async Task RefreshInvalidatesVersionStatistics()
    {
        var queryManager = new BrowserQueryManager { StatisticsTask = Task.FromResult(new VersionChangeStatistics(1, 4, 5)) };
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source" });
        await viewModel.GetVersionChangeStatisticsAsync("2");

        queryManager.StatisticsTask = Task.FromResult(new VersionChangeStatistics(1, 4, 0));
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.That(await viewModel.GetVersionChangeStatisticsAsync("2"), Is.EqualTo(new VersionChangeStatistics(1, 4, 0)));
        Assert.That(queryManager.StatisticsCalls, Is.EqualTo(new[] { "2", "2" }));
    }

    [Test]
    public async Task FailedVersionStatisticsCanBeRetried()
    {
        var queryManager = new BrowserQueryManager
        {
            StatisticsTask = Task.FromException<VersionChangeStatistics>(new InvalidOperationException("Database unavailable"))
        };
        var viewModel = CreateViewModel(queryManager);
        Assert.ThrowsAsync<InvalidOperationException>(async () => await viewModel.GetVersionChangeStatisticsAsync("2"));

        queryManager.StatisticsTask = Task.FromResult(new VersionChangeStatistics(1, 4, 5));

        Assert.That(await viewModel.GetVersionChangeStatisticsAsync("2"), Is.EqualTo(new VersionChangeStatistics(1, 4, 5)));
        Assert.That(queryManager.StatisticsCalls, Is.EqualTo(new[] { "2", "2" }));
    }

    [Test]
    public async Task InfoPaneShowsCurrentFolderWhenNoBrowserItemIsSelected()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");
        viewModel.ToggleInfoPane = true;

        await viewModel.LoadVersionCommand.ExecuteAsync(null);

        Assert.That(viewModel.CurrentItem, Is.Null);
        Assert.That(viewModel.InfoPaneItem?.FullPath, Is.EqualTo("source"));

        var file = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\", IsFile = true };
        viewModel.CurrentItem = file;
        Assert.That(viewModel.InfoPaneItem, Is.SameAs(file));

        viewModel.CurrentItem = null;
        Assert.That(viewModel.InfoPaneItem?.FullPath, Is.EqualTo("source"));

        viewModel.SearchTerms = "missing";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(viewModel.InfoPaneItem, Is.Null);
    }

    [Test]
    public async Task RestoreFileVersionRestoresOnlySelectedFileFromRequestedVersion()
    {
        var older = Version("1");
        var queryManager = new BrowserQueryManager
        {
            FileDetails = new FileDetails { AvailableVersions = [Available(older)] }
        };
        var jobs = new BrowserJobService();
        var viewModel = CreateViewModel(queryManager, jobs);
        viewModel.CurrentVersion = Version("2");
        viewModel.ToggleInfoPane = true;
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };
        viewModel.SelectedItems.Add(viewModel.CurrentItem);
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "other.txt", FullPath = @"\source\docs\", IsFile = true });

        await viewModel.RestoreFileVersionCommand.ExecuteAsync(older);

        Assert.That(jobs.SingleRestoreCalls, Is.EqualTo(new[] { ("1", @"\source\docs\report.txt", "") }));
        Assert.That(jobs.BatchRestoreCalls, Is.Empty);
        Assert.That(viewModel.CurrentVersion.Id, Is.EqualTo("2"));
    }

    [Test]
    public async Task PreviewFileVersionOpensRequestedVersionWithoutChangingTheBackup()
    {
        var older = Version("1");
        var preview = new BrowserPreviewServiceFake();
        var viewModel = CreateFileVersionViewModel(older, previewService: preview);

        await viewModel.PreviewFileVersionCommand.ExecuteAsync(older);

        Assert.That(preview.PreviewCalls, Is.EqualTo(new[] { ("1", "report.txt", @"\source\docs\") }));
        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("2"));
    }

    [TestCase(@"D:\RestoreHere")]
    [TestCase(null)]
    public async Task RestoreFileVersionToRestoresRequestedVersionUnlessThePickerIsCanceled(string? destination)
    {
        var older = Version("1");
        var jobs = new BrowserJobService();
        var viewModel = CreateFileVersionViewModel(
            older, jobs, new BrowserDialogService { DestinationFolder = destination });

        await viewModel.RestoreFileVersionToCommand.ExecuteAsync(older);

        var expected = destination == null
            ? Array.Empty<(string, string, string)>()
            : [("1", @"\source\docs\report.txt", destination)];
        Assert.That(jobs.RestoreCalls, Is.EqualTo(expected));
        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("2"));
    }

    [Test]
    public async Task FileVersionActionsIgnoreBackupsWithoutTheFile()
    {
        var jobs = new BrowserJobService();
        var dialogs = new BrowserDialogService { DestinationFolder = @"D:\RestoreHere" };
        var preview = new BrowserPreviewServiceFake();
        var viewModel = CreateFileVersionViewModel(Version("1"), jobs, dialogs, preview);

        await viewModel.PreviewFileVersionCommand.ExecuteAsync(Version("3"));
        await viewModel.RestoreFileVersionCommand.ExecuteAsync(Version("3"));
        await viewModel.RestoreFileVersionToCommand.ExecuteAsync(Version("3"));

        Assert.That(preview.PreviewCalls, Is.Empty);
        Assert.That(dialogs.DestinationPickerPrompted, Is.False);
        Assert.That(jobs.RestoreCalls, Is.Empty);
    }

    [Test]
    public async Task JumpToFileVersionLeavesSearchAndSelectsFileInItsFolder()
    {
        var older = Version("1");
        var current = Version("2");
        var file = new FileTableRow { FileName = "report.txt", FilePath = @"\source\docs\" };
        var queryManager = new BrowserQueryManager
        {
            FileDetails = new FileDetails { AvailableVersions = [Available(older), Available(current)] },
            Files = [file],
            SearchResults = [file]
        };
        var viewModel = CreateViewModel(queryManager);
        viewModel.Versions.Add(current);
        viewModel.Versions.Add(older);
        viewModel.CurrentVersion = current;
        viewModel.ToggleInfoPane = true;
        viewModel.SearchTerms = "report";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        viewModel.CurrentItem = viewModel.Items.Single();

        await viewModel.JumpToFileVersionCommand.ExecuteAsync(Version("1"));

        Assert.That(viewModel.CurrentVersion, Is.SameAs(older));
        Assert.That(viewModel.IsSearchMode, Is.False);
        Assert.That(viewModel.CurrentFolderPath.Last().FullPath, Is.EqualTo(@"source\docs"));
        Assert.That(viewModel.CurrentItem?.Name, Is.EqualTo("report.txt"));
        Assert.That(viewModel.CurrentItem?.FullPath, Is.EqualTo(@"\source\docs\"));
    }

    [Test]
    public async Task AddFolderToFavoritesPersistsSelectedFolder()
    {
        var favorites = new BrowserFavoritesService(new MemoryLocalSettingsService());
        var viewModel = CreateViewModel(favoritesService: favorites);
        viewModel.CurrentVersion = Version("1");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "docs", DisplayName = "docs", FullPath = "source\\docs", IsFile = false };

        await viewModel.AddFolderToFavoritesCommand.ExecuteAsync(null);

        var saved = await favorites.GetFavoritesAsync();
        Assert.That(saved.Select(x => (x.Name, x.Path)), Is.EqualTo(new[] { ("docs", "source\\docs") }));
        Assert.That(viewModel.Favorites.Select(x => x.Name), Does.Contain("docs"));
    }

    [Test]
    public async Task FavoritesCanBeRenamedAndRemovedFromPersistedSettings()
    {
        var favorites = new BrowserFavoritesService(new MemoryLocalSettingsService());
        var favorite = new BrowserFavoriteItem { Name = "docs", Path = "source\\docs", IsUserFavorite = true };

        await favorites.AddFavoriteAsync(favorite);
        await favorites.RenameFavoriteAsync(favorite, "Documents");

        var renamed = await favorites.GetFavoritesAsync();
        Assert.That(renamed.Single().Name, Is.EqualTo("Documents"));

        await favorites.RemoveFavoriteAsync(favorite);

        Assert.That(await favorites.GetFavoritesAsync(), Is.Empty);
    }

    [Test]
    public void PreviousAndNextVersionCommandsAreEnabledForCurrentFolderOrSearch()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");

        Assert.That(viewModel.NavigateToPreviousVersionCommand.CanExecute(null), Is.False);
        Assert.That(viewModel.NavigateToNextVersionCommand.CanExecute(null), Is.False);

        viewModel.CurrentItem = new FileOrFolderItem { Name = "docs", FullPath = "source\\docs", IsFile = false };
        Assert.That(viewModel.NavigateToPreviousVersionCommand.CanExecute(null), Is.False);
        Assert.That(viewModel.NavigateToNextVersionCommand.CanExecute(null), Is.False);

        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = "source\\docs", IsFile = false });
        viewModel.NavigateToPreviousVersionCommand.NotifyCanExecuteChanged();
        viewModel.NavigateToNextVersionCommand.NotifyCanExecuteChanged();
        Assert.That(viewModel.NavigateToPreviousVersionCommand.CanExecute(null), Is.True);
        Assert.That(viewModel.NavigateToNextVersionCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task NavigateToPreviousVersionUsesCurrentFolderAndSelectsExistingVersionInstance()
    {
        var queryManager = new BrowserQueryManager
        {
            PreviousFolderVersion = "1"
        };
        var older = Version("1");
        var current = Version("2");
        var viewModel = CreateViewModel(queryManager);
        viewModel.Versions.Add(current);
        viewModel.Versions.Add(older);
        viewModel.CurrentVersion = current;
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source", IsFile = false });
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = "source\\docs", IsFile = false });

        await viewModel.NavigateToPreviousVersionCommand.ExecuteAsync(null);

        Assert.That(queryManager.PreviousFolderLookup, Is.EqualTo(("2", "source\\docs")));
        Assert.That(viewModel.CurrentVersion, Is.SameAs(older));
        Assert.That(viewModel.CurrentFolderPath.Select(x => x.FullPath), Is.EqualTo(new[] { "source", "source\\docs" }));
    }

    [Test]
    public async Task LoadVersionDoesNotDuplicateFavoritesWhenInvokedConcurrently()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source", IsFile = false });

        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        var expected = viewModel.Favorites.Select(x => (x.Name, x.Path, x.IsUserFavorite)).ToList();
        Assert.That(expected, Is.Not.Empty);

        await Task.WhenAll(
            viewModel.LoadVersionCommand.ExecuteAsync(null),
            viewModel.LoadVersionCommand.ExecuteAsync(null));

        Assert.That(viewModel.Favorites.Select(x => (x.Name, x.Path, x.IsUserFavorite)), Is.EqualTo(expected));
    }

    [Test]
    public async Task NavigateToNextVersionContainingCurrentFolderKeepsCurrentFile()
    {
        var queryManager = new BrowserQueryManager
        {
            NextFolderVersion = "3",
            Files =
            [
                new FileTableRow { FileName = "report.txt", FilePath = @"\source\docs\" }
            ]
        };
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source", IsFile = false });
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false });
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.NavigateToNextVersionCommand.ExecuteAsync(null);

        Assert.That(queryManager.NextFolderLookup, Is.EqualTo(("2", @"source\docs")));
        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("3"));
        Assert.That(viewModel.CurrentFolderPath[^1].FullPath, Is.EqualTo(@"source\docs"));
        Assert.That(viewModel.CurrentItem?.Name, Is.EqualTo("report.txt"));
        Assert.That(viewModel.CurrentItem?.IsFile, Is.True);
    }

    [Test]
    public async Task NavigateToNextVersionDuringSearchUsesSearchTermsAndStaysInSearch()
    {
        var queryManager = new BrowserQueryManager
        {
            NextFileVersion = "3",
            SearchResults =
            [
                new FileTableRow { FileName = "report.txt", FilePath = @"\source\docs\" }
            ]
        };
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.SearchTerms = "report";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);

        await viewModel.NavigateToNextVersionCommand.ExecuteAsync(null);

        Assert.That(queryManager.NextFileLookup, Is.EqualTo(("2", "report")));
        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("3"));
        Assert.That(viewModel.IsSearchMode, Is.True);
        Assert.That(viewModel.CommittedSearchTerms, Is.EqualTo("report"));
    }

    [Test]
    public async Task LoadVersionKeepsCurrentFolderInsteadOfResettingToFirstFavorite()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false };
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source", IsFile = false });
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false });

        viewModel.CurrentVersion = Version("1");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);

        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("1"));
        Assert.That(viewModel.CurrentFolderPath.Select(x => x.FullPath), Is.EqualTo(new[] { "source", @"source\docs" }));
    }

    [Test]
    public async Task DeleteSelectedContentConfirmsAndCallsDeleteSingleForFile()
    {
        var dialogService = new BrowserDialogService { DeleteScopeMode = DeleteSingleScopeMode.AllVersions };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.DeleteSelectedContentCommand.ExecuteAsync(null);

        Assert.That(dialogService.SelectedContentDeletePrompted, Is.True);
        Assert.That(jobService.DeleteSingleCalls, Is.EqualTo(new[] { ("report.txt", @"\source\docs\", (IReadOnlyList<int>?)null) }));
    }

    [Test]
    public async Task DeleteSelectedContentPassesSelectedVersionIds()
    {
        var dialogService = new BrowserDialogService
        {
            DeleteScopeMode = DeleteSingleScopeMode.SelectedVersions,
            SelectedDeleteVersionIds = ["2", "3"]
        };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.DeleteSelectedContentCommand.ExecuteAsync(null);

        Assert.That(jobService.DeleteSingleCalls, Has.Count.EqualTo(1));
        Assert.That(jobService.DeleteSingleCalls[0].FileFilter, Is.EqualTo("report.txt"));
        Assert.That(jobService.DeleteSingleCalls[0].FolderFilter, Is.EqualTo(@"\source\docs\"));
        Assert.That(jobService.DeleteSingleCalls[0].VersionIds, Is.EqualTo(new[] { 2, 3 }));
    }

    [Test]
    public async Task DeleteSelectedContentUsesMultipleSelectedItemsInsteadOfCurrentItem()
    {
        var dialogService = new BrowserDialogService
        {
            DeleteScopeMode = DeleteSingleScopeMode.SelectedVersions,
            SelectedDeleteVersionIds = ["2"]
        };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "keep.txt", FullPath = @"\source\", IsFile = true };
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\", IsFile = true });
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "old_files", FullPath = @"\source\old_files" });

        await viewModel.DeleteSelectedContentCommand.ExecuteAsync(null);

        Assert.That(jobService.DeleteSingleCalls, Is.Empty);
        Assert.That(jobService.DeleteSelectionTargets.Select(target => (target.FileName, target.Path)), Is.EqualTo(new[]
        {
            ("report.txt", @"\source\"),
            ((string?)null, @"\source\old_files")
        }));
        Assert.That(jobService.DeleteSelectionTargets.All(target => target.VersionIds!.SequenceEqual([2])), Is.True);
    }

    [Test]
    public async Task DeleteSelectedContentLastBackupUsesEachFilesOwnHistory()
    {
        var queryManager = new BrowserQueryManager
        {
            DeleteVersionsByItem = [[Version("2")], [Version("3"), Version("2")]]
        };
        var dialogService = new BrowserDialogService
        {
            DeleteScopeMode = DeleteSingleScopeMode.LastN,
            LastDeleteBackups = 1
        };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(queryManager, jobService, dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "a.txt", FullPath = @"\source\", IsFile = true });
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "b.txt", FullPath = @"\source\", IsFile = true });

        await viewModel.DeleteSelectedContentCommand.ExecuteAsync(null);

        Assert.That(queryManager.DeleteVersionLookups, Is.EqualTo(1));
        Assert.That(jobService.DeleteSelectionTargets.Select(target => target.FileName), Is.EqualTo(new[] { "a.txt", "b.txt" }));
        Assert.That(jobService.DeleteSelectionTargets.Select(target => target.VersionIds!.Single()), Is.EqualTo(new[] { 2, 3 }));
    }

    [Test]
    public async Task DeleteMultipleBackupsConfirmsSelectedVersionsAndRefreshes()
    {
        var dialogService = new BrowserDialogService { VersionsSelectedForDelete = ["1", "3"] };
        var jobService = new BrowserJobService();
        var queryManager = new BrowserQueryManager();
        var viewModel = CreateViewModel(queryManager, jobService, dialogService);
        viewModel.CurrentVersion = Version("2");

        await viewModel.DeleteMultipleBackupsCommand.ExecuteAsync(null);

        Assert.That(dialogService.MultiDeletePromptedVersions, Is.EqualTo(new[] { "2", "1", "3" }));
        Assert.That(jobService.DeleteBackupsCalls.Single(), Is.EqualTo(new[] { "1", "3" }));
        Assert.That(queryManager.GetVersionsCallCount, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void ShowFilePreviewCommand_IsEnabledOnlyForFileSelections()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");

        viewModel.CurrentItem = new FileOrFolderItem { Name = "docs", FullPath = @"\source\docs\", IsFile = false };
        Assert.That(viewModel.ShowFilePreviewCommand.CanExecute(null), Is.False);

        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };
        Assert.That(viewModel.ShowFilePreviewCommand.CanExecute(null), Is.True);
    }

    [Test]
    public async Task ShowFilePreviewCommand_DelegatesToPreviewServiceForSelectedFile()
    {
        var previewService = new BrowserPreviewServiceFake();
        var viewModel = CreateViewModel(previewService: previewService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.ShowFilePreviewCommand.ExecuteAsync(null);

        Assert.That(previewService.PreviewCalls.Single(), Is.EqualTo(("2", "report.txt", @"\source\docs\")));
    }

    [Test]
    public void ToggleInfoPaneDefaultsToHiddenWhenNoPreferenceSaved()
    {
        var viewModel = CreateViewModel();

        Assert.That(viewModel.ToggleInfoPane, Is.False);
    }

    [Test]
    public async Task ToggleInfoPaneChangePersistsPreference()
    {
        var preferences = new BrowserViewPreferencesService(new MemoryLocalSettingsService());
        var viewModel = CreateViewModel(viewPreferencesService: preferences);

        viewModel.ToggleInfoPane = true;

        Assert.That(await preferences.GetInfoPaneVisibleAsync(), Is.True);

        viewModel.ToggleInfoPane = false;

        Assert.That(await preferences.GetInfoPaneVisibleAsync(), Is.False);
    }

    [Test]
    public async Task LoadViewPreferencesRestoresPersistedInfoPanePreference()
    {
        var settings = new MemoryLocalSettingsService();
        await settings.SaveSettingAsync(BrowserViewPreferencesService.InfoPaneVisibleSettingsKey, true);
        var preferences = new BrowserViewPreferencesService(settings);
        var viewModel = CreateViewModel(viewPreferencesService: preferences);

        await viewModel.LoadViewPreferencesAsync();

        Assert.That(viewModel.ToggleInfoPane, Is.True);
    }

    [Test]
    public async Task LoadViewPreferencesLeavesDefaultWhenSettingsReadFails()
    {
        var viewModel = CreateViewModel(viewPreferencesService: new FailingBrowserViewPreferencesService());

        await viewModel.LoadViewPreferencesAsync();

        Assert.That(viewModel.ToggleInfoPane, Is.False);
    }

    [Test]
    public async Task ToggleInfoPaneChangeIgnoresPersistenceFailures()
    {
        var viewModel = CreateViewModel(viewPreferencesService: new FailingBrowserViewPreferencesService());

        Assert.DoesNotThrow(() => viewModel.ToggleInfoPane = true);
        await Task.Yield();

        Assert.That(viewModel.ToggleInfoPane, Is.True);
    }

    [Test]
    public async Task RestoreFileCommand_RestoresSelectedFileToOriginalPath()
    {
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.RestoreFileCommand.ExecuteAsync(null);

        Assert.That(jobService.RestoreCalls.Single(), Is.EqualTo(("2", @"\source\docs\report.txt", "")));
    }

    [Test]
    public async Task RestoreFileToCommand_PassesChosenDestinationFolder()
    {
        var dialogService = new BrowserDialogService { DestinationFolder = @"D:\RestoreHere" };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.RestoreFileToCommand.ExecuteAsync(null);

        Assert.That(dialogService.DestinationPickerPrompted, Is.True);
        Assert.That(jobService.RestoreCalls.Single(), Is.EqualTo(("2", @"\source\docs\report.txt", @"D:\RestoreHere")));
    }

    [Test]
    public async Task RestoreFileToCommand_CancelsWhenDestinationPickerIsCancelled()
    {
        var dialogService = new BrowserDialogService { DestinationFolder = null };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };

        await viewModel.RestoreFileToCommand.ExecuteAsync(null);

        Assert.That(dialogService.DestinationPickerPrompted, Is.True);
        Assert.That(jobService.RestoreCalls, Is.Empty);
    }

    [Test]
    public async Task RestoreAllToCommand_PassesChosenDestinationForCurrentFolder()
    {
        var dialogService = new BrowserDialogService { DestinationFolder = @"D:\RestoreHere" };
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService, browserDialogService: dialogService);
        viewModel.CurrentVersion = Version("2");
        // Production BrowserContentService stores slash-stripped folder paths.
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false });

        await viewModel.RestoreAllToCommand.ExecuteAsync(null);

        Assert.That(jobService.RestoreCalls.Single(), Is.EqualTo(("2", @"\source\docs\", @"D:\RestoreHere")));
    }

    [Test]
    public async Task RestoreFileCommand_NormalizesSelectedFolderPathForRestoreJob()
    {
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentItem = new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false };

        await viewModel.RestoreFileCommand.ExecuteAsync(null);

        Assert.That(jobService.RestoreCalls.Single(), Is.EqualTo(("2", @"\source\docs\", "")));
    }

    [Test]
    public async Task RestoreAllCommand_NormalizesCurrentFolderPathForRestoreJob()
    {
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false });

        await viewModel.RestoreAllCommand.ExecuteAsync(null);

        Assert.That(jobService.RestoreCalls.Single(), Is.EqualTo(("2", @"\source\docs\", "")));
    }

    [Test]
    public async Task RestoreFileCommand_RestoresSeveralSelectedFilesAndFoldersInOneJob()
    {
        var jobService = new BrowserJobService();
        var viewModel = CreateViewModel(jobService: jobService);
        viewModel.CurrentVersion = Version("2");
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true });
        viewModel.SelectedItems.Add(new FileOrFolderItem { Name = "notes", FullPath = @"source\notes", IsFile = false });

        await viewModel.RestoreFileCommand.ExecuteAsync(null);

        Assert.That(jobService.BatchRestoreCalls, Has.Count.EqualTo(1));
        Assert.That(jobService.BatchRestoreCalls[0].Version, Is.EqualTo("2"));
        Assert.That(jobService.BatchRestoreCalls[0].Destination, Is.EqualTo(""));
        Assert.That(jobService.BatchRestoreCalls[0].Files, Is.EqualTo(new[] { @"\source\docs\report.txt", @"\source\notes\" }));
        Assert.That(jobService.SingleRestoreCalls, Is.Empty);
    }

    [Test]
    public async Task SearchTermsChange_DoesNotQueryUntilSearchIsCommitted()
    {
        var queryManager = new BrowserQueryManager();
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "docs", FullPath = @"source\docs", IsFile = false });

        viewModel.SearchTerms = "report";
        await Task.Delay(50);

        Assert.That(queryManager.SearchCalls, Is.Empty);

        await viewModel.CommitSearchCommand.ExecuteAsync(null);

        Assert.That(queryManager.SearchCalls.Single(), Is.EqualTo(("2", "report")));
        Assert.That(viewModel.IsSearchMode, Is.True);
        Assert.That(viewModel.CommittedSearchTerms, Is.EqualTo("report"));
        Assert.That(viewModel.SearchPathLabel, Does.Contain("report"));
    }

    [Test]
    public async Task CommitSearch_WhenNoFilesMatch_ShowsSearchEmptyState()
    {
        var queryManager = new BrowserQueryManager { SearchResults = [] };
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.SearchTerms = "missing-file";

        await viewModel.CommitSearchCommand.ExecuteAsync(null);

        Assert.That(viewModel.IsSearchMode, Is.True);
        Assert.That(viewModel.ShowSearchEmptyState, Is.True);
        Assert.That(viewModel.Items, Is.Empty);
        Assert.That(viewModel.SearchPathLabel, Does.Contain("missing-file"));
    }

    [Test]
    public async Task ClearingSearchWithoutCurrentVersionRestoresFolderContext()
    {
        var viewModel = CreateViewModel();
        var folder = new FileOrFolderItem { Name = "docs", FullPath = @"source\docs" };
        viewModel.CurrentVersion = Version("2");
        viewModel.CurrentFolderPath.Add(new FileOrFolderItem { Name = "source", FullPath = "source" });
        viewModel.CurrentFolderPath.Add(folder);
        viewModel.SearchTerms = "missing-file";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(viewModel.InfoPaneItem, Is.Null);
        Assert.That(viewModel.UpFolderCommand.CanExecute(null), Is.False);

        viewModel.CurrentVersion = null;
        var infoPaneChanged = false;
        var upFolderChanged = false;
        viewModel.PropertyChanged += (_, args) => infoPaneChanged |= args.PropertyName == nameof(BrowserViewModel.InfoPaneItem);
        viewModel.UpFolderCommand.CanExecuteChanged += (_, _) => upFolderChanged = true;
        viewModel.SearchTerms = string.Empty;

        Assert.That(viewModel.IsSearchMode, Is.False);
        Assert.That(viewModel.InfoPaneItem, Is.SameAs(folder));
        Assert.That(viewModel.UpFolderCommand.CanExecute(null), Is.False);
        Assert.That(infoPaneChanged, Is.True);
        Assert.That(upFolderChanged, Is.True);

        upFolderChanged = false;
        viewModel.CurrentVersion = Version("2");

        Assert.That(viewModel.UpFolderCommand.CanExecute(null), Is.True);
        Assert.That(upFolderChanged, Is.True);
    }

    [Test]
    public async Task HighlightChangesStartsOffAndDimsNothing()
    {
        var queryManager = HighlightQueryManager();
        var viewModel = CreateViewModel(queryManager);
        Assert.That(viewModel.HighlightChanges, Is.False);

        viewModel.CurrentVersion = Version("2");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);

        Assert.That(viewModel.HighlightChanges, Is.False);
        Assert.That(viewModel.Items, Is.Not.Empty);
        Assert.That(viewModel.Items.Where(x => x.IsDimmed), Is.Empty);
        Assert.That(queryManager.ChangedFolderCalls, Is.Empty);
    }

    [Test]
    public async Task HighlightChangesDimsUnchangedItemsInPlace()
    {
        var queryManager = HighlightQueryManager();
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        var items = viewModel.Items.ToList();
        var folderPath = viewModel.CurrentFolderPath.ToList();
        viewModel.IsMultiSelectMode = true;
        viewModel.CurrentItem = items.Single(x => x.Name == "old.txt");
        viewModel.SelectedItems.Add(viewModel.CurrentItem);

        viewModel.HighlightChanges = true;

        Assert.That(DimmedNames(viewModel), Is.EquivalentTo(new[] { "pics", "old.txt" }));
        Assert.That(viewModel.Items, Is.EqualTo(items));
        Assert.That(viewModel.CurrentFolderPath, Is.EqualTo(folderPath));
        Assert.That(viewModel.CurrentItem?.Name, Is.EqualTo("old.txt"));
        Assert.That(viewModel.SelectedItems.Select(x => x.Name), Is.EqualTo(new[] { "old.txt" }));
        Assert.That(viewModel.RestoreFileCommand.CanExecute(null), Is.True);
        Assert.That(queryManager.ChangedFolderCalls, Is.EqualTo(new[] { ("2", "source") }));

        viewModel.HighlightChanges = false;

        Assert.That(DimmedNames(viewModel), Is.Empty);
        Assert.That(queryManager.ChangedFolderCalls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task HighlightChangesDimsUnchangedSearchResults()
    {
        var queryManager = HighlightQueryManager();
        queryManager.SearchResults = queryManager.Files;
        var viewModel = CreateViewModel(queryManager);
        viewModel.CurrentVersion = Version("2");
        viewModel.HighlightChanges = true;

        viewModel.SearchTerms = "txt";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);

        Assert.That(viewModel.IsSearchMode, Is.True);
        Assert.That(viewModel.Items.Select(x => x.Name), Is.EquivalentTo(new[] { "new.txt", "old.txt" }));
        Assert.That(DimmedNames(viewModel), Is.EqualTo(new[] { "old.txt" }));
        Assert.That(queryManager.ChangedFolderCalls, Is.Empty);

        viewModel.HighlightChanges = false;

        Assert.That(DimmedNames(viewModel), Is.Empty);
    }

    [Test]
    public async Task ListingReloadedIsRaisedOnlyWhenTheSameFolderIsRefilled()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");
        var reloads = 0;
        viewModel.ListingReloaded += (_, _) => reloads++;

        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        Assert.That(reloads, Is.Zero, "The first listing has no scroll position to keep.");

        viewModel.CurrentVersion = Version("1");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        Assert.That(reloads, Is.EqualTo(1));

        await viewModel.LoadFolderWithParamCommand.ExecuteAsync(
            new FileOrFolderItem { Name = "docs", FullPath = @"source\docs" });
        Assert.That(reloads, Is.EqualTo(1), "Another folder starts at the top.");
    }

    [Test]
    public async Task RefreshLoadsTheFolderOnce()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("2");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        // The page loads the backup whenever the selection in the list changes.
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(BrowserViewModel.CurrentVersion))
            {
                viewModel.LoadVersionCommand.Execute(null);
            }
        };
        var reloads = 0;
        viewModel.ListingReloaded += (_, _) => reloads++;

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.That(reloads, Is.EqualTo(1), "A second load before the next layout loses the scroll position.");
        Assert.That(viewModel.CurrentVersion?.Id, Is.EqualTo("2"));
        Assert.That(viewModel.CurrentFavorite, Is.Not.Null);
    }

    [Test]
    public async Task ListingReloadedIsRaisedOnlyWhenTheSameSearchIsRepeated()
    {
        var viewModel = CreateViewModel();
        viewModel.CurrentVersion = Version("1");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        var reloads = 0;
        viewModel.ListingReloaded += (_, _) => reloads++;

        viewModel.SearchTerms = "report";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(reloads, Is.Zero);

        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(reloads, Is.EqualTo(1));

        viewModel.SearchTerms = "invoice";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(reloads, Is.EqualTo(1));
    }

    [Test]
    public async Task HighlightChangesSurvivesNavigationAndRecomputesForNewBackup()
    {
        var queryManager = HighlightQueryManager();
        var viewModel = CreateViewModel(queryManager);
        var older = Version("1");
        var current = Version("2");
        viewModel.Versions.Add(current);
        viewModel.Versions.Add(older);
        viewModel.CurrentVersion = current;
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        viewModel.HighlightChanges = true;

        await viewModel.LoadFolderWithParamCommand.ExecuteAsync(viewModel.Items.Single(x => x.Name == "docs"));

        Assert.That(viewModel.HighlightChanges, Is.True);
        Assert.That(viewModel.CurrentFolderPath.Last().FullPath, Is.EqualTo(@"source\docs"));
        Assert.That(DimmedNames(viewModel), Is.EquivalentTo(new[] { "old.txt" }));
        Assert.That(queryManager.ChangedFolderCalls.Last(), Is.EqualTo(("2", @"source\docs")));

        viewModel.CurrentVersion = older;
        await viewModel.LoadVersionCommand.ExecuteAsync(null);

        Assert.That(viewModel.HighlightChanges, Is.True);
        Assert.That(viewModel.CurrentFolderPath.Last().FullPath, Is.EqualTo(@"source\docs"));
        Assert.That(DimmedNames(viewModel), Is.EquivalentTo(new[] { "letters", "new.txt" }));
        Assert.That(queryManager.ChangedFolderCalls.Last(), Is.EqualTo(("1", @"source\docs")));
    }

    [Test]
    public async Task EditBackupSavesToTheBackupItWasOpenedForWhenTheSelectionChanges()
    {
        var backupService = new BrowserBackupService();
        var presentationService = new BrowserPresentationService();
        var viewModel = CreateViewModel(backupService: backupService, presentationService: presentationService);
        viewModel.CurrentVersion = Version("2");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);

        var edit = viewModel.EditBackupCommand.ExecuteAsync(null);
        viewModel.CurrentVersion = Version("1");
        presentationService.EditResult.SetResult(
            (true, new EditBackupViewModel { Title = "Edited title", Description = "Edited\rdescription" }));
        await edit;

        Assert.That(presentationService.EditedBackup?.Title, Is.EqualTo("v2"));
        Assert.That(backupService.UpdateCalls, Is.EqualTo(new[] { ("2", "Edited title", $"Edited{Environment.NewLine}description") }));
        Assert.That(viewModel.CurrentVersion.Id, Is.EqualTo("1"), "Saving must keep the newly selected backup.");
    }

    [Test]
    public async Task ItemsAreSortedByNameWithFoldersFirstWhenTheFolderOpens()
    {
        var viewModel = await OpenSortFolderAsync();

        Assert.That(ItemNames(viewModel), Is.EqualTo(new[] { "Archive", "docs", "Photo 2.jpg", "photo 10.jpg", "video.mp4" }));
    }

    [Test]
    public async Task SortByReversesTheCurrentColumnAndStartsAnotherColumnAscending()
    {
        var viewModel = await OpenSortFolderAsync();

        viewModel.SortByCommand.Execute(BrowserSortColumn.Name);
        Assert.That(ItemNames(viewModel), Is.EqualTo(new[] { "docs", "Archive", "video.mp4", "photo 10.jpg", "Photo 2.jpg" }));

        viewModel.SortByCommand.Execute(BrowserSortColumn.Size);
        Assert.That(viewModel.SortDescending, Is.False);
        Assert.That(ItemNames(viewModel), Is.EqualTo(new[] { "Archive", "docs", "photo 10.jpg", "video.mp4", "Photo 2.jpg" }));

        viewModel.SortByCommand.Execute(BrowserSortColumn.LastModified);
        viewModel.SortByCommand.Execute(BrowserSortColumn.LastModified);
        Assert.That(viewModel.SortDescending, Is.True);
        Assert.That(
            ItemNames(viewModel),
            Is.EqualTo(new[] { "Archive", "docs", "video.mp4", "Photo 2.jpg", "photo 10.jpg" }),
            "Files with the same date stay in name order.");
    }

    [Test]
    public async Task SortOrderIsKeptForOtherBackupsAndSearches()
    {
        var queryManager = SortQueryManager();
        queryManager.SearchResults =
        [
            new FileTableRow { FileName = "small.txt", FilePath = @"\source\", FileSize = 1 },
            new FileTableRow { FileName = "large.txt", FilePath = @"\source\", FileSize = 9 }
        ];
        var viewModel = await OpenSortFolderAsync(queryManager);
        viewModel.SortByCommand.Execute(BrowserSortColumn.Size);
        viewModel.SortByCommand.Execute(BrowserSortColumn.Size);
        var expected = new[] { "Archive", "docs", "Photo 2.jpg", "photo 10.jpg", "video.mp4" };
        Assert.That(ItemNames(viewModel), Is.EqualTo(expected));

        viewModel.CurrentVersion = Version("1");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        Assert.That(ItemNames(viewModel), Is.EqualTo(expected));

        viewModel.SearchTerms = "txt";
        await viewModel.CommitSearchCommand.ExecuteAsync(null);
        Assert.That(ItemNames(viewModel), Is.EqualTo(new[] { "large.txt", "small.txt" }));
    }

    [Test]
    public async Task SortByKeepsTheSelection()
    {
        var viewModel = await OpenSortFolderAsync();
        var selected = viewModel.Items.Where(x => x.IsFile).Take(2).ToArray();
        // The page empties the selection when the list is refilled.
        viewModel.Items.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                viewModel.SelectedItems.Clear();
            }
        };
        foreach (var item in selected)
        {
            viewModel.SelectedItems.Add(item);
        }
        viewModel.CurrentItem = selected[0];
        IReadOnlyList<FileOrFolderItem>? selectionToRestore = null;
        viewModel.ListingSorted += (_, items) => selectionToRestore = items;

        viewModel.SortByCommand.Execute(BrowserSortColumn.Size);

        Assert.That(viewModel.CurrentItem, Is.SameAs(selected[0]));
        Assert.That(selectionToRestore, Is.EqualTo(selected));
    }

    private static async Task<BrowserViewModel> OpenSortFolderAsync(BrowserQueryManager? queryManager = null)
    {
        var viewModel = CreateViewModel(queryManager ?? SortQueryManager());
        viewModel.CurrentVersion = Version("2");
        await viewModel.LoadVersionCommand.ExecuteAsync(null);
        return viewModel;
    }

    private static string[] ItemNames(BrowserViewModel viewModel) => viewModel.Items.Select(x => x.Name).ToArray();

    private static BrowserQueryManager SortQueryManager() => new()
    {
        Folders = [@"source\docs", @"source\Archive"],
        Files =
        [
            new FileTableRow { FileName = "video.mp4", FilePath = @"\source\", FileSize = 5, FileDateModified = new DateTime(2026, 3, 1) },
            new FileTableRow { FileName = "photo 10.jpg", FilePath = @"\source\", FileSize = 5, FileDateModified = new DateTime(2026, 1, 1) },
            new FileTableRow { FileName = "Photo 2.jpg", FilePath = @"\source\", FileSize = 20, FileDateModified = new DateTime(2026, 1, 1) }
        ]
    };

    private static string[] DimmedNames(BrowserViewModel viewModel) =>
        viewModel.Items.Where(x => x.IsDimmed).Select(x => x.Name).ToArray();

    private static BrowserQueryManager HighlightQueryManager() => new()
    {
        Folders = [@"source\docs", @"source\pics", @"source\docs\letters"],
        Files =
        [
            new FileTableRow { FileName = "new.txt", FilePath = @"\source\", FilePackage = "2" },
            new FileTableRow { FileName = "old.txt", FilePath = @"\source\", FilePackage = "1" }
        ],
        ChangedFoldersByVersion =
        {
            ["1"] = ["pics"],
            ["2"] = ["docs", "letters"]
        }
    };

    private static BrowserViewModel CreateViewModel(
        BrowserQueryManager? queryManager = null,
        BrowserJobService? jobService = null,
        BrowserDialogService? browserDialogService = null,
        BrowserFavoritesService? favoritesService = null,
        BrowserPreviewServiceFake? previewService = null,
        IBrowserViewPreferencesService? viewPreferencesService = null,
        BrowserBackupService? backupService = null,
        BrowserPresentationService? presentationService = null)
    {
        queryManager ??= new BrowserQueryManager();
        favoritesService ??= new BrowserFavoritesService(new MemoryLocalSettingsService());
        viewPreferencesService ??= new BrowserViewPreferencesService(new MemoryLocalSettingsService());

        return new BrowserViewModel(
            queryManager,
            jobService ?? new BrowserJobService(),
            backupService ?? new FakeBackupService(),
            presentationService ?? new FakePresentationService(),
            new BrowserContentService(queryManager, favoritesService, new FakeConfigurationManager()),
            browserDialogService ?? new BrowserDialogService(),
            previewService ?? new BrowserPreviewServiceFake(),
            viewPreferencesService);
    }

    /// <summary>
    /// Shows the details of a file while backup 2 is selected. Only <paramref name="available"/> contains the file.
    /// </summary>
    private static BrowserViewModel CreateFileVersionViewModel(
        VersionDetails available,
        BrowserJobService? jobService = null,
        BrowserDialogService? browserDialogService = null,
        BrowserPreviewServiceFake? previewService = null)
    {
        var queryManager = new BrowserQueryManager
        {
            FileDetails = new FileDetails { AvailableVersions = [Available(available)] }
        };
        var viewModel = CreateViewModel(queryManager, jobService, browserDialogService, previewService: previewService);
        viewModel.CurrentVersion = Version("2");
        viewModel.ToggleInfoPane = true;
        viewModel.CurrentItem = new FileOrFolderItem { Name = "report.txt", FullPath = @"\source\docs\", IsFile = true };
        return viewModel;
    }

    private static AvailableFileVersion Available(VersionDetails backup) => new(backup, backup.CreationDate.AddDays(-1));

    private static VersionDetails Version(string id) => new()
    {
        Id = id,
        CreationDate = new DateTime(2026, 1, int.Parse(id)),
        Sources = @"D:\source",
        Title = "v" + id,
        Description = string.Empty
    };

    private sealed class BrowserBackupService : FakeBackupService
    {
        public List<(string Version, string Title, string Description)> UpdateCalls { get; } = [];

        public override Task UpdateVersionAsync(string version, VersionDetails versionDetails)
        {
            UpdateCalls.Add((version, versionDetails.Title, versionDetails.Description));
            return Task.CompletedTask;
        }
    }

    private sealed class BrowserPresentationService : FakePresentationService
    {
        public TaskCompletionSource<(bool, EditBackupViewModel)> EditResult { get; } = new();
        public EditBackupViewModel? EditedBackup { get; private set; }

        public override Task<(bool, EditBackupViewModel)> ShowEditBackupWindowAsync(EditBackupViewModel backupViewModel)
        {
            EditedBackup = backupViewModel;
            return EditResult.Task;
        }
    }

    private sealed class BrowserQueryManager : FakeQueryManager
    {
        public string? PreviousFolderVersion { get; set; }
        public string? NextFolderVersion { get; set; }
        public string? NextFileVersion { get; set; }
        public (string Version, string Path)? PreviousFolderLookup { get; private set; }
        public (string Version, string Path)? NextFolderLookup { get; private set; }
        public (string Version, string Search)? NextFileLookup { get; private set; }
        public List<FileTableRow> Files { get; set; } = [];
        public IReadOnlyList<IReadOnlyList<VersionDetails>>? DeleteVersionsByItem { get; set; }
        public int DeleteVersionLookups { get; private set; }
        public FileDetails? FileDetails { get; set; }
        public int GetVersionsCallCount { get; private set; }
        public Task<VersionChangeStatistics> StatisticsTask { get; set; } = Task.FromResult(new VersionChangeStatistics(0, 0, 0));
        public List<string> StatisticsCalls { get; } = [];
        public List<FileTableRow> SearchResults { get; set; } = [];
        public List<(string Version, string SearchTerm)> SearchCalls { get; } = [];
        public List<string> Folders { get; set; } = [];
        public Dictionary<string, HashSet<string>> ChangedFoldersByVersion { get; } = [];
        public List<(string Version, string Path)> ChangedFolderCalls { get; } = [];

        public override Task<List<string>> GetFolderListAsync(string version, string path) => Task.FromResult(Folders);

        public override Task<IReadOnlySet<string>> GetChangedChildFoldersAsync(string versionId, string path)
        {
            ChangedFolderCalls.Add((versionId, path));
            return Task.FromResult<IReadOnlySet<string>>(
                ChangedFoldersByVersion.GetValueOrDefault(versionId) ?? []);
        }

        public override Task<string> GetBackVersionWhereFilesInFolderAsync(string startVersion, string path)
        {
            PreviousFolderLookup = (startVersion, path);
            return Task.FromResult(PreviousFolderVersion);
        }

        public override Task<VersionChangeStatistics> GetVersionChangeStatisticsAsync(string versionId)
        {
            StatisticsCalls.Add(versionId);
            return StatisticsTask;
        }

        public override Task<IReadOnlyList<IReadOnlyList<VersionDetails>>> GetAvailableVersionsForDeleteAsync(
            IReadOnlyList<DeleteContentTarget> targets)
        {
            DeleteVersionLookups++;
            return DeleteVersionsByItem == null
                ? base.GetAvailableVersionsForDeleteAsync(targets)
                : Task.FromResult(DeleteVersionsByItem);
        }

        public override Task<FileDetails> GetFileDetailsAsync(string version, string fileName, string filePath) => Task.FromResult(FileDetails!);
        public override Task<List<FileTableRow>> GetFilesByVersionAsync(string version, string path) => Task.FromResult(Files);
        public override Task<VersionDetails> GetLastBackupAsync() => Task.FromResult(Version("3"));
        public override Task<VersionDetails> GetLastFullBackupAsync() => Task.FromResult(Version("3"));

        public override Task<string> GetNextVersionWhereFileAsync(string startVersion, string searchString)
        {
            NextFileLookup = (startVersion, searchString);
            return Task.FromResult(NextFileVersion);
        }

        public override Task<string> GetNextVersionWhereFilesInFolderAsync(string startVersion, string path)
        {
            NextFolderLookup = (startVersion, path);
            return Task.FromResult(NextFolderVersion);
        }

        public override Task<int> GetNumberOfVersionsAsync() => Task.FromResult(3);
        public override Task<VersionDetails> GetOldestBackupAsync() => Task.FromResult(Version("1"));
        public override Task<VersionDetails> GetVersionByIdAsync(string id) => Task.FromResult(Version(id));

        public override List<VersionDetails> GetVersions(bool desc = true)
        {
            GetVersionsCallCount++;
            return desc ? [Version("2"), Version("1"), Version("3")] : [Version("1"), Version("2"), Version("3")];
        }

        public override Task<List<FileTableRow>> SearchFilesByVersionAsync(string version, string searchTerm, int limit = 500)
        {
            SearchCalls.Add((version, searchTerm));
            return Task.FromResult(SearchResults);
        }
    }

    private sealed class BrowserJobService : FakeJobService
    {
        public List<(string FileFilter, string FolderFilter, IReadOnlyList<int>? VersionIds)> DeleteSingleCalls { get; } = [];
        public IReadOnlyList<DeleteContentTarget> DeleteSelectionTargets { get; private set; } = [];
        public List<List<string>> DeleteBackupsCalls { get; } = [];
        public List<(string Version, string File, string Destination)> RestoreCalls { get; } = [];
        public List<(string Version, string File, string Destination)> SingleRestoreCalls { get; } = [];
        public List<(string Version, IReadOnlyList<string> Files, string Destination)> BatchRestoreCalls { get; } = [];

        public override Task<JobSessionResult> DeleteBackupsAsync(List<string> versions, bool statusDialog = true) { DeleteBackupsCalls.Add(versions); return Task.FromResult(new JobSessionResult { Started = true }); }

        public override Task DeleteSingleFileAsync(string fileFilter, string folderFilter, bool statusDialog = true, IReadOnlyList<int>? versionIds = null)
        {
            DeleteSingleCalls.Add((fileFilter, folderFilter, versionIds));
            return Task.CompletedTask;
        }

        public override Task DeleteSelectedFilesAsync(IReadOnlyList<DeleteContentTarget> targets)
        {
            DeleteSelectionTargets = targets;
            return Task.CompletedTask;
        }

        public override Task RestoreBackupAsync(string version, List<string> files, string destination, bool statusDialog = true)
        {
            BatchRestoreCalls.Add((version, files, destination));
            foreach (var file in files)
            {
                RestoreCalls.Add((version, file, destination));
            }

            return Task.CompletedTask;
        }

        public override Task RestoreBackupAsync(string version, string file, string destination, bool statusDialog = true)
        {
            SingleRestoreCalls.Add((version, file, destination));
            RestoreCalls.Add((version, file, destination));
            return Task.CompletedTask;
        }
    }

    private sealed class BrowserDialogService : IBrowserDialogService
    {
        public DeleteSingleScopeMode? DeleteScopeMode { get; set; }
        public int LastDeleteBackups { get; set; }
        public IReadOnlyList<string> SelectedDeleteVersionIds { get; set; } = [];
        public bool SelectedContentDeletePrompted { get; private set; }
        public IReadOnlyList<string>? VersionsSelectedForDelete { get; set; }
        public IReadOnlyList<string> MultiDeletePromptedVersions { get; private set; } = [];
        public string? DestinationFolder { get; set; }
        public bool DestinationPickerPrompted { get; private set; }

        public Task<IReadOnlyList<DeleteContentTarget>> ShowDeleteSelectedContentWindowAsync(
            IReadOnlyList<(DeleteContentTarget Target, IReadOnlyList<VersionDetails> Versions)> candidates)
        {
            SelectedContentDeletePrompted = true;
            var targets = DeleteScopeMode is { } mode
                ? DeleteSingleScope.ResolveSelection(mode, candidates, LastDeleteBackups, 0, SelectedDeleteVersionIds)
                : Array.Empty<DeleteContentTarget>();
            return Task.FromResult(targets);
        }

        public Task<IReadOnlyList<string>> ShowDeleteBackupsWindowAsync(IReadOnlyList<VersionDetails> versions) { MultiDeletePromptedVersions = versions.Select(x => x.Id).ToList(); return Task.FromResult(VersionsSelectedForDelete ?? []); }
        public Task<string?> ShowRenameFavoriteWindowAsync(BrowserFavoriteItem favorite) => Task.FromResult<string?>(favorite.Name);
        public Task<string?> PickRestoreDestinationFolderAsync()
        {
            DestinationPickerPrompted = true;
            return Task.FromResult(DestinationFolder);
        }
    }

    private sealed class BrowserPreviewServiceFake : IBrowserPreviewService
    {
        public List<(string VersionId, string FileName, string FilePath)> PreviewCalls { get; } = [];

        public Task PreviewFileAsync(string versionId, string fileName, string filePath)
        {
            PreviewCalls.Add((versionId, fileName, filePath));
            return Task.CompletedTask;
        }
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

    private sealed class FailingBrowserViewPreferencesService : IBrowserViewPreferencesService
    {
        public Task<bool> GetInfoPaneVisibleAsync() => throw new InvalidOperationException("settings unavailable");

        public Task SetInfoPaneVisibleAsync(bool visible) => throw new InvalidOperationException("settings unavailable");
    }
}
