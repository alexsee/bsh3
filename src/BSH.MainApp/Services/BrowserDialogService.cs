// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.UI.Popups;

namespace BSH.MainApp.Services;

[ExcludeFromCodeCoverage]
public class BrowserDialogService : IBrowserDialogService
{
    private const string DeleteScopeGroupName = "DeleteScope";

    private readonly IPresentationService presentationService;

    public BrowserDialogService(IPresentationService presentationService)
    {
        this.presentationService = presentationService;
    }

    public async Task<IReadOnlyList<string>> ShowDeleteBackupsWindowAsync(IReadOnlyList<VersionDetails> versions)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var versionList = new ListView
            {
                SelectionMode = ListViewSelectionMode.Multiple,
                ItemsSource = versions,
                DisplayMemberPath = nameof(VersionDetails.CreationDate),
                MaxHeight = 360
            };

            var dialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = "Browser_DeleteBackups_Title".GetLocalizedOrKey(),
                Content = versionList,
                PrimaryButtonText = "MsgBox_Delete".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_Cancel".GetLocalizedOrKey(),
                DefaultButton = ContentDialogButton.Close
            };

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary)
            {
                return Array.Empty<string>();
            }

            var selected = versionList.SelectedItems.Cast<VersionDetails>().Select(x => x.Id).ToArray();
            if (selected.Length == 0)
            {
                return Array.Empty<string>();
            }

            var confirmDialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = "Browser_DeleteBackups_Title".GetLocalizedOrKey(),
                Content = new TextBlock { Text = "Browser_DeleteBackups_Confirm".GetLocalizedOrKey() },
                PrimaryButtonText = "MsgBox_Yes".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_No".GetLocalizedOrKey()
            };

            return await confirmDialog.ShowAsync() == ContentDialogResult.Primary ? selected : Array.Empty<string>();
        });
    }

    public async Task<IReadOnlyList<DeleteContentTarget>> ShowDeleteSelectedContentWindowAsync(
        IReadOnlyList<(DeleteContentTarget Target, IReadOnlyList<VersionDetails> Versions)> candidates)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var itemType = candidates[0].Target.FileName != null
                ? "Browser_DeleteFromAll_File".GetLocalizedOrKey()
                : "Browser_DeleteFromAll_Folder".GetLocalizedOrKey();
            var versions = candidates.SelectMany(candidate => candidate.Versions)
                .DistinctBy(version => version.Id)
                .OrderByDescending(version => version.CreationDate)
                .ToArray();
            var maximumLastN = Math.Max(1, candidates.Max(candidate => candidate.Versions.Count));
            var radios = CreateScopeRadios(candidates.Count > 1);
            var lastNBox = CreateNumberBox(
                "Browser_DeleteFromRange_LastN_Value".GetLocalizedOrKey(),
                Math.Min(3, maximumLastN),
                maximumLastN);
            var lastDaysBox = CreateNumberBox("Browser_DeleteFromRange_LastDays_Value".GetLocalizedOrKey(), 30, 3650);
            var versionItems = versions.Select(version => new VersionChoice(version)).ToList();
            var versionList = new ListView
            {
                SelectionMode = ListViewSelectionMode.Multiple,
                ItemsSource = versionItems,
                DisplayMemberPath = nameof(VersionChoice.Caption),
                MinHeight = 180,
                MaxHeight = 260,
                Margin = new Thickness(32, 0, 0, 0),
                IsEnabled = false
            };

            void UpdateEnabledState()
            {
                lastNBox.IsEnabled = radios.LastN.IsChecked == true;
                lastDaysBox.IsEnabled = radios.LastDays.IsChecked == true;
                versionList.IsEnabled = radios.Selected.IsChecked == true;
            }

            radios.All.Checked += (_, _) => UpdateEnabledState();
            radios.LastN.Checked += (_, _) => UpdateEnabledState();
            radios.LastDays.Checked += (_, _) => UpdateEnabledState();
            radios.Selected.Checked += (_, _) => UpdateEnabledState();
            lastNBox.GotFocus += (_, _) => radios.LastN.IsChecked = true;
            lastDaysBox.GotFocus += (_, _) => radios.LastDays.IsChecked = true;
            versionList.GotFocus += (_, _) => radios.Selected.IsChecked = true;

            var intro = candidates.Count == 1
                ? string.Format("Browser_DeleteFromRange_Intro".GetLocalizedOrKey(), itemType)
                : string.Format("Browser_DeleteSelection_Intro".GetLocalizedOrKey(), candidates.Count);
            var content = BuildDeleteScopeContent(
                intro,
                radios,
                lastNBox,
                lastDaysBox,
                versionList);

            var dialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = "Browser_DeleteFromRange_Title".GetLocalizedOrKey(),
                Content = content,
                PrimaryButtonText = "MsgBox_Delete".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_Cancel".GetLocalizedOrKey(),
                DefaultButton = ContentDialogButton.Close
            };
            dialog.Resources["ContentDialogButtonMinWidth"] = 120d;
            dialog.Resources["ContentDialogButtonMaxWidth"] = 200d;

            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                return Array.Empty<DeleteContentTarget>();
            }

            var mode = GetSelectedMode(radios);
            var targets = DeleteSingleScope.ResolveSelection(
                mode,
                candidates,
                (int)Math.Max(1, lastNBox.Value),
                (int)Math.Max(1, lastDaysBox.Value),
                versionList.SelectedItems.Cast<VersionChoice>().Select(x => x.Version.Id).ToArray());

            if (targets.Count == 0)
            {
                await ShowNoMatchingVersionsAsync();
                return Array.Empty<DeleteContentTarget>();
            }

            var allVersions = mode == DeleteSingleScopeMode.AllVersions;
            var versionCount = allVersions ? 0 : targets.SelectMany(target => target.VersionIds!).Distinct().Count();
            object? contentDescription = candidates.Count == 1 ? itemType : targets.Count;
            var (resourceKey, arguments) = (candidates.Count == 1, allVersions) switch
            {
                (true, true) => ("Browser_DeleteFromAll_Confirm", new[] { contentDescription }),
                (true, false) => ("Browser_DeleteFromRange_Confirm", new[] { contentDescription, versionCount }),
                (false, true) => ("Browser_DeleteSelection_AllConfirm", new[] { contentDescription }),
                (false, false) => ("Browser_DeleteSelection_RangeConfirm", new[] { contentDescription, versionCount })
            };
            var confirmMessage = string.Format(resourceKey.GetLocalizedOrKey(), arguments);

            var confirmDialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = "Browser_DeleteFromRange_Title".GetLocalizedOrKey(),
                Content = new TextBlock { Text = confirmMessage, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = "MsgBox_Yes".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_No".GetLocalizedOrKey()
            };

            return await confirmDialog.ShowAsync() == ContentDialogResult.Primary
                ? targets
                : Array.Empty<DeleteContentTarget>();
        });
    }

    private static Grid BuildDeleteScopeContent(
        string intro,
        (RadioButton All, RadioButton LastN, RadioButton LastDays, RadioButton Selected) radios,
        NumberBox lastNBox,
        NumberBox lastDaysBox,
        ListView versionList)
    {
        var grid = new Grid
        {
            MinWidth = 480,
            MaxWidth = 560,
            RowSpacing = 12,
            ColumnSpacing = 16
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 6; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition
            {
                Height = i == 5 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
            });
        }

        var introBlock = new TextBlock
        {
            Text = intro,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(introBlock, 0);
        Grid.SetColumnSpan(introBlock, 2);
        grid.Children.Add(introBlock);

        Grid.SetRow(radios.All, 1);
        Grid.SetColumnSpan(radios.All, 2);
        grid.Children.Add(radios.All);

        Grid.SetRow(radios.LastN, 2);
        grid.Children.Add(radios.LastN);
        Grid.SetRow(lastNBox, 2);
        Grid.SetColumn(lastNBox, 1);
        grid.Children.Add(lastNBox);

        Grid.SetRow(radios.LastDays, 3);
        grid.Children.Add(radios.LastDays);
        Grid.SetRow(lastDaysBox, 3);
        Grid.SetColumn(lastDaysBox, 1);
        grid.Children.Add(lastDaysBox);

        Grid.SetRow(radios.Selected, 4);
        Grid.SetColumnSpan(radios.Selected, 2);
        grid.Children.Add(radios.Selected);

        Grid.SetRow(versionList, 5);
        Grid.SetColumnSpan(versionList, 2);
        grid.Children.Add(versionList);

        return grid;
    }

    private static (RadioButton All, RadioButton LastN, RadioButton LastDays, RadioButton Selected) CreateScopeRadios(bool multipleTargets)
    {
        return (
            CreateScopeRadio("Browser_DeleteFromRange_All".GetLocalizedOrKey(), isChecked: true),
            CreateScopeRadio((multipleTargets ? "Browser_DeleteSelection_LastN" : "Browser_DeleteFromRange_LastN").GetLocalizedOrKey(), isChecked: false),
            CreateScopeRadio("Browser_DeleteFromRange_LastDays".GetLocalizedOrKey(), isChecked: false),
            CreateScopeRadio("Browser_DeleteFromRange_Selected".GetLocalizedOrKey(), isChecked: false));
    }

    private static RadioButton CreateScopeRadio(string? content, bool isChecked)
    {
        return new RadioButton
        {
            Content = content,
            IsChecked = isChecked,
            GroupName = DeleteScopeGroupName,
            VerticalAlignment = VerticalAlignment.Center,
            MinHeight = 32
        };
    }

    private static NumberBox CreateNumberBox(string? name, double value, double maximum)
    {
        var box = new NumberBox
        {
            Value = value,
            Minimum = 1,
            Maximum = maximum,
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            IsEnabled = false
        };
        AutomationProperties.SetName(box, name ?? string.Empty);
        return box;
    }

    private sealed class VersionChoice
    {
        public VersionChoice(VersionDetails version)
        {
            Version = version;
        }

        public VersionDetails Version
        {
            get;
        }

        public string Caption => Version.CreationDate.ToString("g");
    }

    private static DeleteSingleScopeMode GetSelectedMode(
        (RadioButton All, RadioButton LastN, RadioButton LastDays, RadioButton Selected) radios)
    {
        if (radios.LastN.IsChecked == true)
        {
            return DeleteSingleScopeMode.LastN;
        }

        if (radios.LastDays.IsChecked == true)
        {
            return DeleteSingleScopeMode.LastDays;
        }

        if (radios.Selected.IsChecked == true)
        {
            return DeleteSingleScopeMode.SelectedVersions;
        }

        return DeleteSingleScopeMode.AllVersions;
    }

    private static async Task ShowNoMatchingVersionsAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = App.MainWindow.Content.XamlRoot,
            Title = "Browser_DeleteFromRange_Title".GetLocalizedOrKey(),
            Content = new TextBlock
            {
                Text = "Browser_DeleteFromRange_NoVersions".GetLocalizedOrKey(),
                TextWrapping = TextWrapping.Wrap
            },
            CloseButtonText = "MsgBox_OK".GetLocalizedOrKey()
        };
        await dialog.ShowAsync();
    }

    public async Task<string?> ShowRenameFavoriteWindowAsync(BrowserFavoriteItem favorite)
    {
        return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
        {
            var nameBox = new TextBox
            {
                Text = favorite.Name,
                Header = "Browser_Column_Name".GetLocalizedOrKey(),
                MinWidth = 320
            };

            var dialog = new ContentDialog
            {
                XamlRoot = App.MainWindow.Content.XamlRoot,
                Title = "Browser_RenameFavorite_Title".GetLocalizedOrKey(),
                Content = nameBox,
                PrimaryButtonText = "MsgBox_Rename".GetLocalizedOrKey(),
                CloseButtonText = "MsgBox_Cancel".GetLocalizedOrKey(),
                DefaultButton = ContentDialogButton.Primary
            };

            var result = await dialog.ShowAsync();
            return result == ContentDialogResult.Primary ? nameBox.Text : null;
        });
    }

    public async Task<string?> PickRestoreDestinationFolderAsync()
    {
        // Cannot show dialogs or pickers without a live XamlRoot; treat as cancel.
        if (App.MainWindow?.Content == null)
        {
            return null;
        }

        try
        {
            return await App.MainWindow.DispatcherQueue.EnqueueAsync(async () =>
            {
                var folderPicker = new FolderPicker(App.MainWindow.AppWindow.Id)
                {
                    SuggestedStartLocation = PickerLocationId.ComputerFolder
                };

                var folder = await folderPicker.PickSingleFolderAsync();
                return folder?.Path;
            });
        }
        catch (Exception ex)
        {
            if (App.MainWindow.Content != null)
            {
                await presentationService.ShowMessageBoxAsync(
                    "Browser_RestoreDestination_Title".GetLocalizedOrKey(),
                    string.Format("Browser_RestoreDestination_PickerFailed".GetLocalizedOrKey(), ex.Message),
                    [new UICommand("MsgBox_OK".GetLocalizedOrKey())],
                    severity: MessageSeverity.Error);
            }

            return null;
        }
    }
}
