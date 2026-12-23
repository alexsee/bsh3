// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Helpers;

/// <summary>
/// Shows only the latest progress of a job, at most once per interval.
/// A job reports every file, often thousands per second. One UI callback per report
/// keeps the UI thread busy, so the window is not redrawn and falls behind the job.
/// </summary>
public sealed class JobProgressThrottle
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(100);

    private readonly object syncRoot = new();
    private readonly Action<Action> enqueueUi;
    private readonly Action<int, int> showProgress;
    private readonly Action<string> showFile;
    private readonly TimeSpan interval;
    private PendingUpdate? pending;
    private long nextUpdateAt;

    public JobProgressThrottle(
        Action<Action> enqueueUi,
        Action<int, int> showProgress,
        Action<string> showFile,
        TimeSpan interval)
    {
        this.enqueueUi = enqueueUi;
        this.showProgress = showProgress;
        this.showFile = showFile;
        this.interval = interval;
    }

    public void ReportProgress(int total, int current)
    {
        Report(update => update.Progress = (total, current));
    }

    public void ReportFile(string? file)
    {
        Report(update => update.File = file ?? string.Empty);
    }

    /// <summary>
    /// Drops progress that is not shown yet, because it belongs to an earlier job state.
    /// </summary>
    public void DiscardPending()
    {
        lock (syncRoot)
        {
            pending = null;
        }
    }

    private void Report(Action<PendingUpdate> change)
    {
        PendingUpdate update;
        long delay;
        lock (syncRoot)
        {
            if (pending != null)
            {
                change(pending);
                return;
            }

            update = pending = new PendingUpdate();
            change(update);
            delay = nextUpdateAt - Environment.TickCount64;
        }

        if (delay <= 0)
        {
            enqueueUi(() => Show(update));
            return;
        }

        // The job must not wait for the UI. The UI callback logs its own failures.
        _ = ShowLaterAsync(update, delay);
    }

    private async Task ShowLaterAsync(PendingUpdate update, long delay)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(delay)).ConfigureAwait(false);
        enqueueUi(() => Show(update));
    }

    private void Show(PendingUpdate update)
    {
        lock (syncRoot)
        {
            if (pending != update)
            {
                return;
            }

            pending = null;
            nextUpdateAt = Environment.TickCount64 + (long)interval.TotalMilliseconds;
        }

        if (update.Progress is var (total, current))
        {
            showProgress(total, current);
        }

        if (update.File != null)
        {
            showFile(update.File);
        }
    }

    private sealed class PendingUpdate
    {
        public (int Total, int Current)? Progress { get; set; }

        public string? File { get; set; }
    }
}
