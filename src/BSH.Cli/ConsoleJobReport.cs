// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Diagnostics;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Models;

namespace Brightbits.BSH.Cli;

/// <summary>
/// Writes progress and failed files to the error output and remembers the result of the job.
/// </summary>
public class ConsoleJobReport : IJobReport
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(200);
    private readonly bool showProgress = !Console.IsErrorRedirected;
    private long lastProgress;

    public JobState State { get; private set; }

    /// <summary>
    /// A backup was stored although some files failed.
    /// </summary>
    public bool SavedWithFileErrors { get; private set; }

    public void ReportAction(ActionType action, bool silent)
    {
    }

    public void ReportState(JobState jobState)
    {
        State = jobState;
    }

    public void ReportStatus(string title, string text)
    {
    }

    public void ReportProgress(int total, int current)
    {
        if (!showProgress || total == 0 || (lastProgress != 0 && Stopwatch.GetElapsedTime(lastProgress) < ProgressInterval))
        {
            return;
        }

        lastProgress = Stopwatch.GetTimestamp();
        Console.Error.Write($"\r{current} of {total} files");
    }

    public void ReportFileProgress(string file)
    {
    }

    public void ReportExceptions(Collection<FileExceptionEntry> files, bool silent)
    {
        ClearProgress();
        foreach (var file in files)
        {
            var reason = (file.Exception.InnerException ?? file.Exception).Message;
            Console.Error.WriteLine($"Failed: {file.File.FileNamePath()}: {reason}");
        }
    }

    // Restore never asks, because the command always says what happens to existing files.
    public Task<RequestOverwriteResult> RequestOverwrite(FileTableRow localFile, FileTableRow remoteFile) =>
        Task.FromResult(RequestOverwriteResult.NoOverwriteAll);

    public Task RequestShowErrorInsufficientDiskSpaceAsync()
    {
        ClearProgress();
        Console.Error.WriteLine("The backup target does not have enough free space.");
        return Task.CompletedTask;
    }

    public void ReportSavedWithFileErrors()
    {
        SavedWithFileErrors = true;
    }

    public void ClearProgress()
    {
        if (lastProgress != 0)
        {
            Console.Error.Write("\r\u001b[K");
            lastProgress = 0;
        }
    }
}
