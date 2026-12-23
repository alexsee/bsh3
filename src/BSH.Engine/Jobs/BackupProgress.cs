// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Database;

namespace Brightbits.BSH.Engine.Jobs;

/// <summary>
/// Saves the database entries of a running backup in batches. The database is locked for writing
/// only while a batch is saved, not while files are copied.
/// </summary>
/// <remarks>
/// Windows can report a file as copied before it is on the disk. An entry therefore waits for
/// <paramref name="delay"/>, so a power loss does not leave entries for incomplete files.
/// </remarks>
internal sealed class BackupProgress(DbClient dbClient, TimeSpan delay)
{
    private Queue<Entry> pending = new();

    /// <param name="save">Writes the entries of one file. It runs inside a transaction.</param>
    /// <param name="flush">Writes the file to the disk. Returns false if the file is lost.</param>
    public void Add(Func<Task> save, Func<bool> flush = null) => pending.Enqueue(new Entry(Stopwatch.GetTimestamp(), save, flush));

    /// <summary>
    /// Saves the entries that waited long enough, at most once per delay.
    /// </summary>
    public async Task SaveDueAsync()
    {
        if (pending.Count > 0 && Stopwatch.GetElapsedTime(pending.Peek().AddedAt) >= 2 * delay)
        {
            await SaveAsync(delay);
        }
    }

    /// <summary>
    /// Saves the entries that waited long enough and leaves out the others.
    /// </summary>
    public Task SaveSettledAsync() => SaveAsync(delay);

    /// <summary>
    /// Writes the files to the disk that did not wait long enough, so a finished backup survives a power
    /// loss. Entries of lost files are dropped.
    /// </summary>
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
