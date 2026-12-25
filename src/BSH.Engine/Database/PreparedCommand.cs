// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data.SQLite;
using System.Threading.Tasks;

namespace Brightbits.BSH.Engine.Database;

/// <summary>
/// Runs one SQL command many times with different values, but prepares it only once. Dispose it before
/// the transaction or the <see cref="DbClient"/> that it was created with ends.
/// </summary>
public sealed class PreparedCommand : IDisposable
{
    private readonly SQLiteCommand command;

    internal PreparedCommand(SQLiteCommand command)
    {
        this.command = command;
    }

    /// <param name="values">One value for each parameter, in the order in which they were declared.</param>
    public async Task<object> ExecuteScalarAsync(params object[] values)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(values.Length, command.Parameters.Count);

        for (var i = 0; i < values.Length; i++)
        {
            command.Parameters[i].Value = values[i];
        }

        return await command.ExecuteScalarAsync();
    }

    public void Dispose() => command.Dispose();
}
