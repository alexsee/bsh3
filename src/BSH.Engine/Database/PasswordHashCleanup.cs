// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Data;
using System.Data.SQLite;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Contracts;
using Brightbits.BSH.Engine.Contracts.Database;
using Brightbits.BSH.Engine.Security;
using Serilog;

namespace Brightbits.BSH.Engine.Database;

/// <summary>
/// Removes the MD5 password hash that releases before schema 13 stored in the database, and its traces in copies
/// and free pages. Without a correct password the hash has to stay, because nothing else can check a password.
/// </summary>
internal static class PasswordHashCleanup
{
    // An unfinished backup used the password whose hash is still in the configuration.
    private const string CurrentPassword = "legacy";

    // An unfinished backup used a password that nobody can name. Its files are copied again.
    private const string UnknownPassword = "unknown";

    private const string PreviousExtension = ".old";

    private static readonly ILogger Logger = Log.ForContext(typeof(PasswordHashCleanup));

    /// <summary>
    /// Removes password hashes from the files. Unfinished files keep the information whether they belong to the
    /// current password, so an interrupted backup can still be continued. Returns whether there were any.
    /// </summary>
    public static async Task<bool> ReplaceFileHashesAsync(DbClient dbClient, string currentHash)
    {
        return await dbClient.ExecuteNonQueryAsync(
            CommandType.Text,
            "UPDATE fileversiontable SET fileHash = CASE WHEN fileStatus <> 2 THEN '' WHEN fileHash = @hash THEN @current ELSE @unknown END " +
            "WHERE fileHash NOT IN ('', @current, @unknown)",
            [("hash", currentHash ?? ""), ("current", CurrentPassword), ("unknown", UnknownPassword)]) > 0;
    }

    /// <summary>
    /// Rewrites the database, because SQLite keeps deleted content in free space. The upload to the medium would
    /// copy it.
    /// </summary>
    public static async Task TryVacuumAsync(DbClient dbClient)
    {
        try
        {
            await dbClient.ExecuteNonQueryAsync("VACUUM");
            await dbClient.ExecuteNonQueryAsync("PRAGMA wal_checkpoint(TRUNCATE)");
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Free space of the database could not be cleared.");
        }
    }

    /// <summary>
    /// Replaces the hash of an older release after a correct password was entered. If this fails, the hash stays
    /// valid, and the next correct password tries again.
    /// </summary>
    public static void TryReplacePasswordHash(IDbClientFactory dbClientFactory, IConfigurationManager configurationManager, string password)
    {
        if (string.IsNullOrEmpty(configurationManager.EncryptPassMD5))
        {
            return;
        }

        try
        {
            // A verifier can already exist if the application stopped before the settings below were saved.
            var verifier = configurationManager.EncryptPassVerifier;
            var key = string.IsNullOrEmpty(verifier) ? EncryptionKey.Create(password) : BackupPassword.FindKey(verifier, password);
            verifier = BackupPassword.CreateVerifier(key);

            using (var dbClient = dbClientFactory.CreateDbClient())
            {
                dbClient.KeepConnectionOpen();

                // Overwrites the old values instead of only marking their space as free.
                Execute(dbClient, "PRAGMA secure_delete = ON");
                dbClient.BeginTransaction();
                SaveVerifier(dbClient, verifier);
                Execute(dbClient, "UPDATE fileversiontable SET fileHash = @key WHERE fileHash = @current", ("key", key.Id), ("current", CurrentPassword));
                dbClient.CommitTransaction();
                Execute(dbClient, "PRAGMA wal_checkpoint(TRUNCATE)");
            }

            configurationManager.EncryptPassVerifier = verifier;
            configurationManager.EncryptPassMD5 = "";
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "The password hash of an older release could not be replaced yet.");
        }
    }

    /// <summary>
    /// Removes the hash of the given, correct password from the free space of the database and from its safety
    /// copies, and deletes forgotten temporary copies. Problems are logged and never stop the caller.
    /// </summary>
    public static async Task CleanLeftoversAsync(IDbClientFactory dbClientFactory, string password, string verifier)
    {
        var databaseFile = dbClientFactory.DatabaseFile;
        var hash = Hash.GetMD5Hash(password);

        try
        {
            if (Contains(databaseFile, hash) || Contains(databaseFile + "-wal", hash))
            {
                using var dbClient = dbClientFactory.CreateDbClient();
                await TryVacuumAsync(dbClient);
            }

            foreach (var copy in DatabaseFileBackup.FindCopies(databaseFile))
            {
                CleanCopy(copy, hash, verifier);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Old password hashes could not be searched.");
        }

        DatabaseSnapshot.DeleteForgotten();
    }

    /// <summary>
    /// Replaces the hash in a safety copy. The copy stays usable with the same password in this and newer releases.
    /// A copy with another password is not changed, because nothing else could check its password.
    /// </summary>
    private static void CleanCopy(string copy, string hash, string verifier)
    {
        var (wal, shm) = DatabaseFileBackup.GetSidecars(copy);
        var temporaryFile = copy + ".tmp";
        try
        {
            FinishInterruptedReplacement(copy, temporaryFile, wal);
            if (!Contains(copy, hash) && !Contains(wal, hash))
            {
                return;
            }

            File.Copy(copy, temporaryFile, overwrite: true);
            if (File.Exists(wal))
            {
                File.Copy(wal, temporaryFile + "-wal", overwrite: true);
            }

            var connection = new SQLiteConnectionStringBuilder { DataSource = temporaryFile, FailIfMissing = true, Pooling = false };
            using (var dbClient = new DbClient(connection.ToString()))
            {
                dbClient.KeepConnectionOpen();
                dbClient.BeginTransaction();
                var ownHash = dbClient.ExecuteScalar("SELECT confValue FROM configuration WHERE confProperty = 'encryptpassmd5'")?.ToString();
                if (ownHash == hash)
                {
                    SaveVerifier(dbClient, verifier);
                }

                Execute(dbClient, "UPDATE fileversiontable SET fileHash = @unknown WHERE fileHash = @hash", ("unknown", UnknownPassword), ("hash", hash));
                dbClient.CommitTransaction();
                Execute(dbClient, "VACUUM");
                Execute(dbClient, "PRAGMA wal_checkpoint(TRUNCATE)");
            }

            ReplaceCopy(temporaryFile, copy, wal);
            File.Delete(shm);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "The old password hash could not be removed from {File}.", copy);
        }
        finally
        {
            DatabaseSnapshot.TryDelete(temporaryFile);
        }
    }

    /// <summary>
    /// Continues after the application stopped in <see cref="ReplaceCopy"/>. The temporary file only still exists
    /// if it did not replace the copy yet. The old content then needs its WAL file again.
    /// </summary>
    private static void FinishInterruptedReplacement(string copy, string temporaryFile, string wal)
    {
        var previousWal = wal + PreviousExtension;
        if (File.Exists(previousWal))
        {
            if (File.Exists(temporaryFile) && !File.Exists(wal))
            {
                File.Move(previousWal, wal);
            }
            else
            {
                Logger.Information("The replacement of {File} was already complete.", copy);
                File.Delete(previousWal);
            }
        }

        DatabaseSnapshot.TryDelete(temporaryFile);
    }

    /// <summary>
    /// Replaces the copy. The WAL file only belongs to the old content and would damage the new one, so the two
    /// must never exist together.
    /// </summary>
    private static void ReplaceCopy(string newFile, string copy, string wal)
    {
        var previousWal = wal + PreviousExtension;
        var hasWal = File.Exists(wal);
        if (hasWal)
        {
            File.Move(wal, previousWal, overwrite: true);
        }

        try
        {
            File.Move(newFile, copy, overwrite: true);
        }
        catch
        {
            if (hasWal)
            {
                File.Move(previousWal, wal);
            }

            throw;
        }

        File.Delete(previousWal);
    }

    private static void SaveVerifier(DbClient dbClient, string verifier)
    {
        Execute(dbClient, "INSERT OR REPLACE INTO configuration (confProperty, confValue) VALUES ('encryptpassverifier', @verifier)", ("verifier", verifier));
        Execute(dbClient, "UPDATE configuration SET confValue = '' WHERE confProperty = 'encryptpassmd5'");
    }

    private static void Execute(DbClient dbClient, string commandText, params (string, object)[] parameters)
    {
        dbClient.ExecuteNonQuery(CommandType.Text, commandText, parameters);
    }

    private static bool Contains(string file, string text)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        var pattern = Encoding.ASCII.GetBytes(text);
        var buffer = new byte[1024 * 1024];
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var kept = 0;
        while (true)
        {
            var read = stream.Read(buffer, kept, buffer.Length - kept);
            if (read == 0)
            {
                return false;
            }

            var content = buffer.AsSpan(0, kept + read);
            if (content.IndexOf(pattern) >= 0)
            {
                return true;
            }

            // The text can continue in the next part.
            kept = Math.Min(content.Length, pattern.Length - 1);
            content[^kept..].CopyTo(buffer);
        }
    }
}
