// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Models;

namespace BSH.MainApp.Models;

public enum OverviewSeverity
{
    Protected,
    Paused,
    Warning,
    Error,
    NotConfigured,
    Information
}

public enum OverviewHistoryState
{
    Loading,
    Loaded,
    Unavailable
}

public enum OverviewIssueKind
{
    HistoryLoading,
    HistoryUnavailable,
    BackupFailed,
    BackupLocationUnavailable,
    BackupOverdue,
    NoBackupYet,
    ScheduleEmpty,
    FilesSkipped,
    LowDiskSpace,
    TurnedOff,
    PausedOnBattery,
    NotConfigured
}

public enum OverviewAction
{
    None,
    BackUpNow,
    ViewFailedFiles,
    ManageBackups,
    ChangeBackupLocation,
    SetSchedule,
    TurnOn
}

public sealed record OverviewIssue(OverviewIssueKind Kind, OverviewSeverity Severity, OverviewAction Action);

public sealed class OverviewInputs
{
    public SystemStatus SystemStatus { get; init; }

    public OverviewHistoryState HistoryState { get; init; }

    public TaskType TaskType { get; init; }

    public LastBackupResult? LastResult { get; init; }

    public DateTime? LastBackupDate { get; init; }

    public int? RemindAfterDays { get; init; }

    public bool HasScheduleEntries { get; init; }

    public bool? IsBackupLocationAvailable { get; init; }

    public double FreeSpaceBytes { get; init; }

    public double? RemindSpaceMegabytes { get; init; }

    public DateTime Now { get; init; }
}
