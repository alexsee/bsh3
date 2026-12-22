// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    private readonly Queue<(long AddedAt, Func<Task> Save)> pending = new();

    /// <param name="save">Writes the entries of one file. It runs inside a transaction.</param>
    public void Add(Func<Task> save) => pending.Enqueue((Stopwatch.GetTimestamp(), save));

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
}
