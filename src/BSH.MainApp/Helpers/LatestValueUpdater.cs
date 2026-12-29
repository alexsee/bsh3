// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Helpers;

/// <summary>
/// Shows only the latest of many reported values, with at most one update waiting for the UI thread.
/// A job reports every file and can be much faster than the UI. One queued update per file would block
/// the window for minutes and delay the end of the job (#839).
/// </summary>
internal sealed class LatestValueUpdater<T>(Func<Action, bool> tryEnqueue, Action<T> apply)
{
    private readonly object sync = new();
    private T latest = default!;
    private bool isQueued;

    public void Report(T value)
    {
        lock (sync)
        {
            latest = value;
            if (isQueued)
            {
                return;
            }

            isQueued = true;
        }

        if (!tryEnqueue(ApplyLatest))
        {
            lock (sync)
            {
                isQueued = false;
            }
        }
    }

    private void ApplyLatest()
    {
        T value;
        lock (sync)
        {
            value = latest;
            isQueued = false;
        }

        apply(value);
    }
}
