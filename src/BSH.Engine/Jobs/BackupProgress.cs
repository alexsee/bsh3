// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Jobs;

/// <remarks>
/// Windows can report a file as copied before it is on the disk. An entry therefore waits for
/// <paramref name="delay"/>, so a power loss does not leave entries for incomplete files.
/// </remarks>
internal sealed class BackupProgress(DbClient dbClient, TimeSpan delay)
{
    private Queue<Entry> pending = new();

    public void Add(Func<Task> save, Func<bool> flush = null) => pending.Enqueue(new Entry(Stopwatch.GetTimestamp(), save, flush));

    public async Task SaveDueAsync()
    {
        if (pending.Count > 0 && Stopwatch.GetElapsedTime(pending.Peek().AddedAt) >= 2 * delay)
        {
            await SaveAsync(delay);
        }
    }

    public Task SaveSettledAsync() => SaveAsync(delay);

    public void FlushRecent() => pending = new Queue<Entry>(pending.Where(entry =>
        entry.Flush == null || Stopwatch.GetElapsedTime(entry.AddedAt) >= delay || entry.Flush()));

    public Task SaveAllAsync() => SaveAsync(TimeSpan.Zero);

    private async Task SaveAsync(TimeSpan minimumAge)
    {
        dbClient.BeginTransaction();
        while (pending.Count > 0 && Stopwatch.GetElapsedTime(pending.Peek().AddedAt) >= minimumAge)
        {
            await pending.Dequeue().Save();
        }

        dbClient.CommitTransaction();
    }

    private sealed record Entry(long AddedAt, Func<Task> Save, Func<bool> Flush);
}
