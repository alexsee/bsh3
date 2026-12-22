// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;

namespace BSH.Test.Helpers;

/// <summary>
/// Lightweight <see cref="IJobReport"/> for asserting job state and overwrite prompts.
/// </summary>
public sealed class JobReportStub : IJobReport
{
    public Action<ActionType, bool> OnReportAction { get; set; }
    public Action<string> OnReportFileProgress { get; set; }
    public RequestOverwriteResult OverwriteResult { get; set; } = RequestOverwriteResult.Overwrite;

    public int RequestOverwriteCalls { get; private set; }

    public int InsufficientDiskSpaceCalls { get; private set; }

    public List<long> InsufficientDiskSpaceReports { get; } = [];

    public int SavedWithFileErrorsCalls { get; private set; }

    public List<JobState> ReportedStates { get; } = [];

    public List<(int Total, int Current)> ReportedProgress { get; } = [];

    public List<(string Title, string Text)> ReportedStatuses { get; } = [];

    public void ReportAction(ActionType action, bool silent) => OnReportAction?.Invoke(action, silent);

    public void ReportState(JobState jobState) => ReportedStates.Add(jobState);

    public void ReportStatus(string title, string text) => ReportedStatuses.Add((title, text));

    public void ReportProgress(int total, int current) => ReportedProgress.Add((total, current));

    public void ReportFileProgress(string file) => OnReportFileProgress?.Invoke(file);

    public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent) { }

    public Task RequestShowErrorInsufficientDiskSpaceAsync()
    {
        InsufficientDiskSpaceCalls++;
        return Task.CompletedTask;
    }

    public void ReportInsufficientDiskSpace(long requiredBytes) => InsufficientDiskSpaceReports.Add(requiredBytes);

    public void ReportSavedWithFileErrors() => SavedWithFileErrorsCalls++;

    public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
    {
        RequestOverwriteCalls++;
        return Task.FromResult(OverwriteResult);
    }
}
