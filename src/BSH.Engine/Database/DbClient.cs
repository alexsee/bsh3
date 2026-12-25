// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Data.Common;
using System.Data.SQLite;
using System.Threading.Tasks;
using Serilog;

namespace Brightbits.BSH.Engine.Database;

/// <summary>
/// SQLite database client used by the backup engine.
/// </summary>
public class DbClient : IDisposable
{
    private const int DefaultCommandTimeout = 60000;

    SQLiteConnection _connection;
    SQLiteTransaction _transaction;
    bool _keepConnectionOpen;
    bool _disposed;

    /// <summary>
    /// Creates a SQLite client for the given connection string.
    /// </summary>
    public DbClient(string connectionString)
    {
        _connection = new SQLiteConnection(connectionString);
    }

    /// <summary>
    /// Reuses one connection until this client is disposed. Otherwise, every command outside a
    /// transaction opens its own.
    /// </summary>
    public void KeepConnectionOpen()
    {
        _keepConnectionOpen = true;
    }

    private void OpenConnection()
    {
        if (_connection.State != ConnectionState.Open)
        {
            _connection.Open();
        }
    }

    private async Task OpenConnectionAsync()
    {
        if (_connection.State != ConnectionState.Open)
        {
            await _connection.OpenAsync();
        }
    }

    private void CloseConnection()
    {
        if (_connection.State != ConnectionState.Closed && _transaction == null && !_keepConnectionOpen)
        {
            _connection.Close();
        }
    }

    private async Task CloseConnectionAsync()
    {
        if (_connection.State != ConnectionState.Closed && _transaction == null && !_keepConnectionOpen)
        {
            await _connection.CloseAsync();
        }
    }

    /// <summary>
    /// Starts a new database transaction and adds all commands to this transaction.
    /// </summary>
    public void BeginTransaction()
    {
        OpenConnection();
        _transaction = _connection.BeginTransaction();
    }

    /// <summary>
    /// Commits an open transaction to the database.
    /// </summary>
    public void CommitTransaction()
    {
        if (_transaction != null)
        {
            _transaction.Commit();
            _transaction.Dispose();
            _transaction = null;
        }

        CloseConnection();
    }

    /// <summary>
    /// Rolls back all changes to the database from this transaction.
    /// </summary>
    public void RollbackTransaction()
    {
        if (_transaction != null)
        {
            _transaction.Rollback();
            _transaction.Dispose();
            _transaction = null;
        }

        CloseConnection();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_transaction != null)
        {
            try
            {
                _transaction.Rollback();
            }
            catch (Exception ex)
            {
                // rollback best-effort during dispose; connection teardown rolls back anyway
                Log.Warning(ex, "DbClient.Dispose ignored an exception.");
            }

            _transaction.Dispose();
            _transaction = null;
        }

        _connection.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Executes a query and returns the result as a <see cref="DataSet"/>.
    /// </summary>
    public DataSet ExecuteDataSet(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        OpenConnection();

        try
        {
            using var command = CreateCommand(commandType, commandText, parameters);
            using var adapter = new SQLiteDataAdapter(command);
            var dsResult = new DataSet();
            adapter.Fill(dsResult);
            return dsResult;
        }
        finally
        {
            CloseConnection();
        }
    }

    /// <summary>
    /// Executes a query and returns a data reader. The reader must be disposed
    /// before this client is disposed.
    /// </summary>
    public IDataReader ExecuteDataReader(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        OpenConnection();

        // Disposing the command here is safe: with an open reader, System.Data.SQLite only marks the
        // command, and the reader disposes it when it closes. Keeping the commands instead would
        // leak them for as long as this client lives.
        using var command = CreateCommand(commandType, commandText, parameters);
        return command.ExecuteReader();
    }

    /// <summary>
    /// Executes a query and returns a data reader. The reader must be disposed
    /// before this client is disposed.
    /// </summary>
    public async Task<DbDataReader> ExecuteDataReaderAsync(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        await OpenConnectionAsync();

        // The reader disposes the command when it closes, see ExecuteDataReader.
        using var command = CreateCommand(commandType, commandText, parameters);
        return await command.ExecuteReaderAsync();
    }

    public async Task<object> ExecuteScalarAsync(string commandText)
    {
        return await ExecuteScalarAsync(CommandType.Text, commandText, null);
    }

    public async Task<object> ExecuteScalarAsync(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        await OpenConnectionAsync();

        try
        {
            using var command = CreateCommand(commandType, commandText, parameters);
            return await command.ExecuteScalarAsync();
        }
        finally
        {
            await CloseConnectionAsync();
        }
    }

    public int ExecuteNonQuery(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        OpenConnection();

        try
        {
            using var command = CreateCommand(commandType, commandText, parameters);
            return command.ExecuteNonQuery();
        }
        finally
        {
            CloseConnection();
        }
    }

    public async Task<int> ExecuteNonQueryAsync(string commandText)
    {
        return await ExecuteNonQueryAsync(CommandType.Text, commandText, null);
    }

    public async Task<int> ExecuteNonQueryAsync(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        await OpenConnectionAsync();

        try
        {
            using var command = CreateCommand(commandType, commandText, parameters);
            return await command.ExecuteNonQueryAsync();
        }
        finally
        {
            await CloseConnectionAsync();
        }
    }

    /// <summary>
    /// Creates a command that is prepared once and can run many times. It needs a connection that stays
    /// open, so call <see cref="KeepConnectionOpen"/> or <see cref="BeginTransaction"/> first.
    /// </summary>
    public async Task<PreparedCommand> PrepareCommandAsync(string commandText, params string[] parameterNames)
    {
        if (!_keepConnectionOpen && _transaction == null)
        {
            throw new InvalidOperationException("A prepared command needs a connection that stays open.");
        }

        await OpenConnectionAsync();
        var parameters = Array.ConvertAll(parameterNames, name => (name, (object)null));
        return new PreparedCommand(CreateCommand(CommandType.Text, commandText, parameters));
    }

    /// <summary>
    /// Creates a new command bound to the current connection and transaction.
    /// </summary>
    private SQLiteCommand CreateCommand(CommandType commandType, string commandText, (string, object)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = commandText;
        command.CommandType = commandType;
        command.CommandTimeout = DefaultCommandTimeout;
        command.Transaction = _transaction;

        foreach (var parameter in parameters ?? [])
        {
            command.Parameters.AddWithValue(parameter.Item1, parameter.Item2);
        }

        return command;
    }
}
