// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Globalization;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Services;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI;

namespace BSH.MainApp.ViewModels.Windows;

public partial class ScheduleEditorViewModel : ObservableObject
{
    private readonly ScheduleSettingsService scheduleSettingsService;
    private readonly IConfigurationManager configurationManager;
    private readonly IOrchestrationService orchestrationService;
    private readonly Func<DateTime> clock;

    private ScheduleSettings settings = new();

    public TaskCompletionSource<bool> TaskCompletionSource
    {
        get;
    } = new();

    public IReadOnlyList<ScheduleEntryKind> ScheduleKinds
    {
        get;
    } =
    [
        ScheduleEntryKind.Once,
        ScheduleEntryKind.Hourly,
        ScheduleEntryKind.Daily,
        ScheduleEntryKind.Weekly,
        ScheduleEntryKind.Monthly
    ];

    public IReadOnlyList<DayOfWeek> WeeklyDays
    {
        get;
    } =
    [
        DayOfWeek.Monday,
        DayOfWeek.Tuesday,
        DayOfWeek.Wednesday,
        DayOfWeek.Thursday,
        DayOfWeek.Friday,
        DayOfWeek.Saturday,
        DayOfWeek.Sunday
    ];

    public IReadOnlyList<ScheduleRetentionIntervalUnit> RetentionIntervalUnits
    {
        get;
    } =
    [
        ScheduleRetentionIntervalUnit.Hour,
        ScheduleRetentionIntervalUnit.Day,
        ScheduleRetentionIntervalUnit.Week
    ];

    public ObservableCollection<ScheduleEditorEntryViewModel> Entries
    {
        get;
    } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDatePicker))]
    [NotifyPropertyChangedFor(nameof(ShowWeeklyDayPicker))]
    [NotifyPropertyChangedFor(nameof(ShowMonthlyDayPicker))]
    [NotifyPropertyChangedFor(nameof(ShowTimePicker))]
    [NotifyPropertyChangedFor(nameof(ShowMinutePicker))]
    public partial ScheduleEntryKind SelectedScheduleKind { get; set; } = ScheduleEntryKind.Daily;

    [ObservableProperty]
    public partial DateTimeOffset StartDate { get; set; } = DateTimeOffset.Now;

    [ObservableProperty]
    public partial TimeSpan StartTime { get; set; } = DateTime.Now.TimeOfDay;

    [ObservableProperty]
    public partial int SelectedMinute { get; set; } = DateTime.Now.Minute;

    [ObservableProperty]
    public partial DayOfWeek SelectedWeeklyDay { get; set; } = DayOfWeek.Monday;

    [ObservableProperty]
    public partial int SelectedMonthlyDay { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeepAll))]
    [NotifyPropertyChangedFor(nameof(IsKeepAutomatic))]
    [NotifyPropertyChangedFor(nameof(IsKeepInterval))]
    public partial ScheduleRetentionMode RetentionMode { get; set; } = ScheduleRetentionMode.None;

    [ObservableProperty]
    public partial string? NextBackupText { get; set; }

    [ObservableProperty]
    public partial bool HasScheduleWarning { get; set; }

    [ObservableProperty]
    public partial ScheduleRetentionIntervalUnit RetentionIntervalUnit { get; set; } = ScheduleRetentionIntervalUnit.Day;

    [ObservableProperty]
    public partial int RetentionInterval { get; set; } = 1;

    [ObservableProperty]
    public partial int AutomaticHourlyBackupThreshold { get; set; } = 24;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFullBackupInterval))]
    public partial bool EnableScheduledFullBackups { get; set; }

    [ObservableProperty]
    public partial int ScheduledFullBackupDays { get; set; } = 1;

    [ObservableProperty]
    public partial bool PerformMissedBackupsLater { get; set; }

    public bool ShowDatePicker => SelectedScheduleKind == ScheduleEntryKind.Once;

    public bool ShowWeeklyDayPicker => SelectedScheduleKind == ScheduleEntryKind.Weekly;

    public bool ShowMonthlyDayPicker => SelectedScheduleKind == ScheduleEntryKind.Monthly;

    public bool ShowTimePicker => SelectedScheduleKind != ScheduleEntryKind.Hourly;

    public bool ShowMinutePicker => SelectedScheduleKind == ScheduleEntryKind.Hourly;

    public bool IsKeepAll
    {
        get => RetentionMode == ScheduleRetentionMode.None;
        set => SelectRetentionMode(value, ScheduleRetentionMode.None);
    }

    public bool IsKeepAutomatic
    {
        get => RetentionMode == ScheduleRetentionMode.Automatic;
        set => SelectRetentionMode(value, ScheduleRetentionMode.Automatic);
    }

    public bool IsKeepInterval
    {
        get => RetentionMode == ScheduleRetentionMode.Interval;
        set => SelectRetentionMode(value, ScheduleRetentionMode.Interval);
    }

    public bool ShowFullBackupInterval => EnableScheduledFullBackups;

    public bool HasNoEntries => Entries.Count == 0;

    public ScheduleEditorViewModel(
        ScheduleSettingsService scheduleSettingsService,
        IConfigurationManager configurationManager,
        IOrchestrationService orchestrationService,
        Func<DateTime>? clock = null)
    {
        this.scheduleSettingsService = scheduleSettingsService;
        this.configurationManager = configurationManager;
        this.orchestrationService = orchestrationService;
        this.clock = clock ?? (() => DateTime.Now);
    }

    public async Task InitializeAsync()
    {
        settings = await scheduleSettingsService.LoadAsync();
        LoadEntries();

        RetentionMode = settings.RetentionMode;
        RetentionIntervalUnit = settings.RetentionIntervalUnit;
        RetentionInterval = settings.RetentionInterval;
        AutomaticHourlyBackupThreshold = settings.AutomaticHourlyBackupThreshold;
        EnableScheduledFullBackups = settings.EnableScheduledFullBackups;
        ScheduledFullBackupDays = settings.ScheduledFullBackupDays;
        PerformMissedBackupsLater = settings.PerformMissedBackupsLater;
    }

    [RelayCommand]
    private void AddSchedule()
    {
        var scheduleTime = SelectedScheduleKind == ScheduleEntryKind.Hourly
            ? TimeSpan.FromMinutes(Math.Clamp(SelectedMinute, 0, 59))
            : StartTime;

        settings.AddSchedule(
            SelectedScheduleKind,
            StartDate,
            scheduleTime,
            SelectedWeeklyDay,
            SelectedMonthlyDay);
        LoadEntries();
    }

    private void DeleteSchedule(ScheduleEntry entry)
    {
        settings.DeleteSchedule(entry);
        LoadEntries();
    }

    [RelayCommand]
    private async Task Save()
    {
        settings.RetentionMode = RetentionMode;
        settings.RetentionIntervalUnit = RetentionIntervalUnit;
        settings.RetentionInterval = RetentionInterval;
        settings.AutomaticHourlyBackupThreshold = AutomaticHourlyBackupThreshold;
        settings.EnableScheduledFullBackups = EnableScheduledFullBackups;
        settings.ScheduledFullBackupDays = ScheduledFullBackupDays;
        settings.PerformMissedBackupsLater = PerformMissedBackupsLater;

        await scheduleSettingsService.SaveAsync(settings);

        if (configurationManager.TaskType == TaskType.Schedule)
        {
            await orchestrationService.RefreshAutomationAsync();
        }

        TaskCompletionSource.TrySetResult(true);
    }

    [RelayCommand]
    private void Cancel()
    {
        TaskCompletionSource.TrySetResult(false);
    }

    private void SelectRetentionMode(bool selected, ScheduleRetentionMode mode)
    {
        if (selected)
        {
            RetentionMode = mode;
        }
    }

    private void LoadEntries()
    {
        Entries.Clear();
        foreach (var entry in settings.Entries.OrderBy(x => x.Type).ThenBy(x => x.Date))
        {
            Entries.Add(new ScheduleEditorEntryViewModel(entry, new RelayCommand(() => DeleteSchedule(entry))));
        }

        OnPropertyChanged(nameof(HasNoEntries));
        UpdateNextBackup();
    }

    private void UpdateNextBackup()
    {
        if (settings.Entries.Count == 0)
        {
            NextBackupText = "Schedule_NoTimesWarning".GetLocalized();
            HasScheduleWarning = true;
            return;
        }

        var next = ScheduleOccurrence.GetNext(settings.Entries, clock());
        HasScheduleWarning = next == null;
        NextBackupText = next == null
            ? "Schedule_NoUpcoming".GetLocalized()
            : string.Format(CultureInfo.CurrentCulture, "Schedule_NextBackup".GetLocalized() ?? "Schedule_NextBackup", next.Value.HumanizeDate());
    }
}
