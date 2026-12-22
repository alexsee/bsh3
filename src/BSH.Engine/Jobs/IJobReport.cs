// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Engine.Jobs;

/// <summary>
/// Receives progress, state, and interaction callbacks while a job runs.
/// </summary>
public interface IJobReport
{
    void ReportAction(ActionType action, bool silent);

    void ReportState(JobState jobState);

    void ReportStatus(string title, string text);

    void ReportProgress(int total, int current);

    void ReportFileProgress(string file);

    void ReportExceptions(Collection<FileExceptionEntry> files, bool silent);

    Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile);

    Task RequestShowErrorInsufficientDiskSpaceAsync();

    /// <summary>
    /// Reports that the backup failed because the backup medium is too full. Sent before the error is shown.
    /// </summary>
    /// <param name="requiredBytes">Estimated space the backup needs, or 0 when unknown.</param>
    void ReportInsufficientDiskSpace(long requiredBytes)
    {
    }

    /// <summary>
    /// Reports that a new backup version was stored on the medium although some files failed.
    /// Not sent when a whole source folder could not be read.
    /// </summary>
    void ReportSavedWithFileErrors()
    {
    }
}

public class ForwardJobReport : IJobReport
{
    private readonly IJobReport report;
    private readonly List<FileExceptionEntry> files = new();

    public bool HasErrors { get; private set; }
    public bool WasCanceled { get; private set; }

    public ForwardJobReport(IJobReport report)
    {
        this.report = report;
    }

    public void ReportAction(ActionType action, bool silent)
    {
    }

    public void ReportState(JobState jobState)
    {
        HasErrors |= jobState == JobState.ERROR;
        WasCanceled |= jobState == JobState.CANCELED;
    }

    public void ReportStatus(string title, string text)
    {
        this.report.ReportStatus(title, text);
    }

    public void ReportProgress(int total, int current)
    {
    }

    public void ReportFileProgress(string file)
    {
        this.report.ReportFileProgress(file);
    }

    public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
    {
        this.files.AddRange(files);
        HasErrors |= files.Count > 0;
    }

    public async Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile)
    {
        return await this.report.RequestOverwrite(localFile, remoteFile);
    }

    public async Task RequestShowErrorInsufficientDiskSpaceAsync()
    {
        await this.report.RequestShowErrorInsufficientDiskSpaceAsync();
    }

    public void ForwardExceptions(bool silent)
    {
        this.report.ReportExceptions(new Collection<FileExceptionEntry>(this.files), silent);
    }
}
