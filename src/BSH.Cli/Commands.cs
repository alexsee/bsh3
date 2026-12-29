// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Database;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Engine.Security;
using Brightbits.BSH.Engine.Services;
using Brightbits.BSH.Engine.Services.FileCollector;
using Brightbits.BSH.Engine.Storage;
using Brightbits.BSH.Engine.Utils;

namespace Brightbits.BSH.Cli;

/// <param name="dataFolder">Folder with the settings and the backup database.</param>
/// <param name="cancel">Stops the job and removes what an unfinished backup copied.</param>
/// <param name="interrupt">Cancelled together with <paramref name="cancel"/> to keep the copied files.</param>
public class Commands(string dataFolder, CancellationToken cancel, CancellationToken interrupt)
{
    public const string PasswordVariable = "BSH_PASSWORD";

    public async Task<int> InitAsync(InitOptions options)
    {
        if (BackupSession.Exists(dataFolder))
        {
            throw new CliException($"There is already a configuration in {dataFolder}.");
        }

        var sources = options.Sources.Select(PathRules.Normalize).Distinct(PlatformPath.Comparer).ToList();
        var target = PathRules.Normalize(options.Target);
        CheckFolders(sources, target);
        if (dataFolder != BackupSession.DefaultDataFolder && sources.Exists(source => PathRules.IsSameOrBelow(dataFolder, source)))
        {
            throw new CliException("The data folder must not be inside a source, because it changes during a backup.");
        }

        var rules = options.Excludes.Select(PathRules.Normalize)
            .Select(path => ExclusionPath.CreateRule(path, sources)
                ?? throw new CliException($"This path cannot be excluded because it is not below a source: {path}"))
            .ToList();
        var password = options.Encrypt ? ReadPassword() : null;

        using var dataLock = BackupSession.Lock(dataFolder);
        Directory.CreateDirectory(target);
        var configuration = (await BackupSession.OpenAsync(dataFolder)).Configuration;
        configuration.TaskType = TaskType.Manual;
        configuration.Medium = "1";
        configuration.SourceFolder = string.Join('|', sources);
        configuration.ExcludeFolder = string.Join('|', rules);
        configuration.ExcludeFile = string.Join('|', rules);
        MediaTargetApplier.ApplyLocalTarget(configuration, target, "");
        configuration.Compression = options.Compress ? 1 : 0;
        if (password != null)
        {
            configuration.EncryptPassMD5 = Hash.GetMD5Hash(password);
            configuration.Encrypt = 1;
        }

        configuration.IsConfigured = "1";
        Console.WriteLine($"Backups of {string.Join(", ", sources)} go to {target}.");
        return ExitCode.Success;
    }

    public async Task<int> BackupAsync(BackupOptions options)
    {
        using var dataLock = LockExisting();
        var session = await OpenAsync();
        await CheckTargetAsync(session);
        UsePassword(session);

        var report = new ConsoleJobReport();
        await session.Backups.StartBackup(options.Title, "", report, cancel, options.Full, interruptToken: interrupt);
        var result = GetExitCode(report);
        if (result is ExitCode.Success or ExitCode.FilesFailed)
        {
            var version = await session.Queries.GetLastBackupAsync();
            Console.WriteLine($"Backup {version.Id} is up to date.");
        }

        return result;
    }

    public async Task<int> ListAsync()
    {
        var session = await OpenAsync();
        foreach (var version in session.Queries.GetVersions(desc: false))
        {
            var damaged = version.HasUnusableFiles ? "  (some files cannot be restored)" : "";
            Console.WriteLine($"{version.Id,5}  {FormatDate(version.CreationDate)}  {version.Size,15}  {version.Title}{damaged}");
        }

        return ExitCode.Success;
    }

    public async Task<int> FilesAsync(FilesOptions options)
    {
        var session = await OpenAsync();
        var version = await GetVersionAsync(session, options.Version);
        var folder = ToStoredFolder(options.Folder);
        var folders = await session.Queries.GetFolderListAsync(version, folder);
        if (folders.Count == 0 && options.Folder != null)
        {
            throw new CliException($"Backup {version} has no files in {folder}.");
        }

        foreach (var storedFolder in folders.Order(StringComparer.Ordinal))
        {
            var files = await session.Queries.GetFilesByVersionAsync(version, storedFolder);
            foreach (var file in files.OrderBy(file => file.FileName, StringComparer.Ordinal))
            {
                Console.WriteLine($"{file.FileSize,15:0}  {FormatDate(file.FileDateModified)}  {file.FilePath}{file.FileName}");
            }
        }

        return ExitCode.Success;
    }

    public async Task<int> RestoreAsync(RestoreOptions options)
    {
        using var dataLock = LockExisting();
        var session = await OpenAsync();
        var version = await GetVersionAsync(session, options.Version);
        await CheckTargetAsync(session);
        UsePassword(session);

        var path = await FindStoredPathAsync(session, version, options.Path);
        var destination = options.Destination == null ? null : PathRules.Normalize(options.Destination);
        if (destination != null && PathRules.IsSameOrBelow(destination, session.Configuration.BackupFolder))
        {
            throw new CliException("Files cannot be restored into the backup target.");
        }

        // The engine removes the source name from the path when it restores to a chosen folder. Each source
        // gets its own folder here, so files with the same name do not replace each other.
        var paths = path == PlatformPath.Root && destination != null
            ? await GetStoredRootsAsync(session, version)
            : [path];

        var result = ExitCode.Success;
        foreach (var storedPath in paths)
        {
            var folder = destination == null
                ? ""
                : Path.Combine(destination, storedPath.Split(PlatformPath.Separator, StringSplitOptions.RemoveEmptyEntries)[0]);
            var report = new ConsoleJobReport();
            await session.Backups.StartRestore(
                version,
                storedPath,
                folder,
                report,
                cancel,
                options.Overwrite ? FileOverwrite.Overwrite : FileOverwrite.DontCopy);
            result = Math.Max(result, GetExitCode(report));
        }

        if (result == ExitCode.Success)
        {
            Console.WriteLine($"Restored {path} from backup {version}.");
        }

        return result;
    }

    private static void CheckFolders(List<string> sources, string target)
    {
        foreach (var source in sources)
        {
            if (!Directory.Exists(source))
            {
                throw new CliException($"The source folder does not exist: {source}");
            }

            if (Path.GetFileName(source).Length == 0)
            {
                throw new CliException("The whole file system cannot be a source. Choose folders instead.");
            }

            if (PathRules.IsSameOrBelow(target, source) || PathRules.IsSameOrBelow(source, target))
            {
                throw new CliException($"The backup target and the source {source} must not contain each other.");
            }
        }

        var collision = SourceRoot.FindCollisions(sources).FirstOrDefault();
        if (collision != null)
        {
            throw new CliException($"Sources need different folder names: {string.Join(", ", collision)}");
        }

        // A missing parent folder is often a drive that is not mounted.
        if (!Directory.Exists(Path.GetDirectoryName(target)))
        {
            throw new CliException($"The folder above the backup target does not exist: {target}");
        }

        if (BackupDatabaseFile.FindInFolder(target) != null)
        {
            throw new CliException($"There are already backups in {target}.");
        }
    }

    /// <summary>
    /// An empty mount point looks like an empty target. A backup would fill the system disk and refer to
    /// files that exist only on the missing drive.
    /// </summary>
    private static async Task CheckTargetAsync(BackupSession session)
    {
        var target = session.Configuration.BackupFolder;
        if (!Directory.Exists(target))
        {
            throw new CliException($"The backup target is not available: {target}");
        }

        if (BackupDatabaseFile.FindInFolder(target) == null && await session.Queries.GetNumberOfVersionsAsync() > 0)
        {
            throw new CliException($"The backup target does not contain the existing backups. Is the drive mounted? {target}");
        }
    }

    private static void UsePassword(BackupSession session)
    {
        if (session.Configuration.Encrypt != 1)
        {
            return;
        }

        session.Backups.SetPassword(ReadPassword());
        if (!session.Backups.HasPassword())
        {
            throw new CliException("The password is wrong.");
        }
    }

    // An option would show the password in the process list.
    private static string ReadPassword()
    {
        var password = Environment.GetEnvironmentVariable(PasswordVariable);
        return string.IsNullOrEmpty(password)
            ? throw new CliException($"Set the password in the environment variable {PasswordVariable}.")
            : password;
    }

    /// <summary>
    /// Returns the path as the engine expects it. A folder ends with a separator, a file does not.
    /// </summary>
    private static async Task<string> FindStoredPathAsync(BackupSession session, string version, string? path)
    {
        var folder = ToStoredFolder(path);
        if (folder == PlatformPath.Root)
        {
            return folder;
        }

        var file = folder.TrimEnd(PlatformPath.Separator);
        var siblings = await session.Queries.GetFilesByVersionAsync(version, Path.GetDirectoryName(file));
        if (siblings.Exists(sibling => sibling.FileName == Path.GetFileName(file)))
        {
            return file;
        }

        var isKnown = (await session.Queries.GetFolderListAsync(version, folder)).Count > 0
            || (await GetStoredRootsAsync(session, version)).Contains(folder);
        return isKnown ? folder : throw new CliException($"Backup {version} does not contain {file}.");
    }

    private static async Task<List<string>> GetStoredRootsAsync(BackupSession session, string version)
    {
        var sources = (await session.Queries.GetVersionByIdAsync(version)).Sources;
        return sources.Split('|').Select(source => ToStoredFolder(SourceRoot.GetFolderName(source))).ToList();
    }

    private static string ToStoredFolder(string? path)
    {
        var trimmed = (path ?? "").Trim(PlatformPath.Separator);
        return trimmed.Length == 0 ? PlatformPath.Root : PlatformPath.Root + trimmed + PlatformPath.Root;
    }

    private static async Task<string> GetVersionAsync(BackupSession session, int version)
    {
        var id = version.ToString(CultureInfo.InvariantCulture);
        return await session.Queries.GetVersionByIdAsync(id) == null
            ? throw new CliException($"There is no backup {id}. The list command shows all backups.")
            : id;
    }

    private IDisposable LockExisting()
    {
        RequireConfiguration();
        return BackupSession.Lock(dataFolder);
    }

    private Task<BackupSession> OpenAsync()
    {
        RequireConfiguration();
        return BackupSession.OpenAsync(dataFolder);
    }

    private void RequireConfiguration()
    {
        if (!BackupSession.Exists(dataFolder))
        {
            throw new CliException($"There is no configuration in {dataFolder}. Run the init command first.");
        }
    }

    private static int GetExitCode(ConsoleJobReport report)
    {
        report.ClearProgress();
        return report.State switch
        {
            JobState.FINISHED => ExitCode.Success,
            JobState.CANCELED => ExitCode.Canceled,
            _ => report.SavedWithFileErrors ? ExitCode.FilesFailed : ExitCode.Error,
        };
    }

    private static string FormatDate(DateTime date) => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
