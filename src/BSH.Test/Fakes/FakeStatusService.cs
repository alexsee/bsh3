// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;
using BSH.MainApp.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;

namespace BSH.Test.Fakes;

/// <summary>
/// Virtual default for <see cref="IStatusService"/>. Subclasses override members a test observes
/// or that returned a different value.
/// </summary>
public class FakeStatusService : IStatusService
{
    public JobState JobState { get; set; }
    public string LastFileProgress { get; set; } = "";
    public Collection<FileExceptionEntry> LastFilesException { get; set; } = [];
    public int LastProgressCurrent { get; set; }
    public int LastProgressTotal { get; set; }
    public string LastStatusText { get; set; } = "";
    public string LastStatusTitle { get; set; } = "";
    public SystemStatus SystemStatus { get; set; }
    public bool IsCanceling { get; set; }

    public virtual RequestOverwriteResult LastFileOverwriteChoice => RequestOverwriteResult.None;

    public virtual bool HasUnseenErrors => false;

    public virtual event EventHandler? UnseenErrorsChanged { add { } remove { } }

    public virtual void AddObserver(IStatusReport jobReport, bool triggerLastState = false) { }

    public virtual void RemoveObserver(IStatusReport jobReport) { }

    public virtual bool IsTaskRunning() => false;

    public virtual void ReportAction(ActionType action, bool silent) { }

    public virtual void ReportCanceling() => IsCanceling = true;

    public virtual void ReportExceptions(Collection<FileExceptionEntry> files, bool silent) { }

    public virtual void ReportFileProgress(string file) { }

    public virtual void ReportProgress(int total, int current) { }

    public virtual void ReportState(JobState jobState) => JobState = jobState;

    public virtual void ReportStatus(string title, string text) { }

    public virtual Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) => Task.FromResult(RequestOverwriteResult.None);

    public virtual void ReportInsufficientDiskSpace(long requiredBytes) { }

    public virtual Task RequestShowErrorInsufficientDiskSpaceAsync() => Task.CompletedTask;

    public virtual void SetSystemStatus(SystemStatus status) => SystemStatus = status;

    public virtual Task ShowErrorsAsync() => Task.CompletedTask;

    public virtual void MarkErrorsAsSeen() { }

    public virtual void Initialize() { }
}
