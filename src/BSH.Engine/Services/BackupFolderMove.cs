// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Services;

/// <summary>
/// Moves the backup folder. On the same drive, the folder is renamed in one step. Otherwise, it is copied,
/// and the old folder is deleted only after the new target is saved. The old folder is therefore complete
/// until the move has succeeded.
/// </summary>
internal sealed class BackupFolderMove
{
    private const int ErrorNotSameDevice = unchecked((int)0x80070011);

    private static readonly ILogger _logger = Log.ForContext<BackupFolderMove>();

    private readonly string source;
    private readonly string target;
    private bool renamed;
    private bool copied;

    public BackupFolderMove(string source, string target)
    {
        this.source = string.IsNullOrWhiteSpace(source) ? "" : Normalize(source);
        this.target = Normalize(target);
    }

    public void Run()
    {
        if (target == Path.TrimEndingDirectorySeparator(Path.GetPathRoot(target)))
        {
            throw new TargetIsDriveRootException();
        }

        if (source == "" || string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"Could not find the backup folder '{source}'.");
        }

        var targetExists = Directory.Exists(target);
        if (targetExists && Directory.EnumerateFileSystemEntries(target).Any())
        {
            throw new TargetFolderNotEmptyException();
        }

        try
        {
            if (!TryRename(targetExists))
            {
                Copy();
            }
        }
        catch
        {
            if (targetExists)
            {
                Directory.CreateDirectory(target);
            }

            throw;
        }
    }

    /// <summary>
    /// Brings the old folder back after the new target could not be saved.
    /// </summary>
    public void Undo()
    {
        if (renamed)
        {
            Directory.Move(target, source);
        }
        else if (copied)
        {
            TryDelete(target);
        }
    }

    /// <summary>
    /// Deletes the old folder after a copy. Files that cannot be deleted are only a leftover copy.
    /// </summary>
    public void DeleteOldFolder()
    {
        if (copied)
        {
            TryDelete(source);
        }
    }

    private bool TryRename(bool targetExists)
    {
        if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (targetExists)
        {
            Directory.Delete(target);
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
        }

        try
        {
            Directory.Move(source, target);
            renamed = true;
            return true;
        }
        catch (IOException ex) when (ex.HResult == ErrorNotSameDevice)
        {
            // Another drive can be mounted in a folder.
            return false;
        }
    }

    private void Copy()
    {
        try
        {
            Directory.CreateDirectory(target);
            ThrowIfTargetIsInsideSource();

            foreach (var folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(ToTarget(folder));
            }

            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                File.Copy(file, ToTarget(file));
            }

            EnsureCopyIsOnDisk();
            copied = true;
        }
        catch
        {
            TryDelete(target);
            throw;
        }
    }

    /// <summary>
    /// The old folder is deleted next, so the copy must not only be in the cache. This is a second pass,
    /// because Windows has written most files by then.
    /// </summary>
    private void EnsureCopyIsOnDisk()
    {
        foreach (var file in new DirectoryInfo(source).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var copy = new FileInfo(ToTarget(file.FullName));
            if (!copy.Exists || copy.Length != file.Length)
            {
                throw new IOException($"The copy of '{file.FullName}' is incomplete.");
            }

            DiskFlush.Flush(copy.FullName);
        }
    }

    /// <summary>
    /// The same folder can have different paths, for example with a network drive. Deleting the old folder
    /// would then delete the new one too.
    /// </summary>
    private void ThrowIfTargetIsInsideSource()
    {
        var probe = Directory.CreateDirectory(Path.Combine(target, Guid.NewGuid().ToString("N")));
        var isInside = Directory.EnumerateDirectories(source, probe.Name, SearchOption.AllDirectories).Any();
        probe.Delete();
        if (isInside)
        {
            throw new IOException($"The folder '{target}' is inside the current backup folder.");
        }
    }

    private string ToTarget(string path) => Path.Combine(target, Path.GetRelativePath(source, path));

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static void TryDelete(string folder)
    {
        try
        {
            // Copies of write-protected files are write-protected too.
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.Attributes = FileAttributes.Normal;
            }

            Directory.Delete(folder, true);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Folder {Folder} could not be deleted completely after moving the backups.", folder);
        }
    }
}
