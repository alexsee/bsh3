// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Brightbits.BSH.Engine.Contracts.Services;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Utils;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

public class FileCollectorService : IFileCollectorService
{
    public List<IFileExclusion> FileExclusionHandlers
    {
        get;
        set;
    } = [];

    public List<IFolderExclusion> FolderExclusionHandlers
    {
        get;
        set;
    } = [];

    public List<FolderTableRow> EmptyFolders
    {
        get; set;
    }

    public List<FileExceptionEntry> UnreadableFolders { get; } = [];

    public List<FileTableRow> GetLocalFileList(string root)
    {
        var result = new List<FileTableRow>();
        EmptyFolders = new List<FolderTableRow>();
        UnreadableFolders.Clear();

        SeekFiles(new DirectoryInfo(root), result, root);

        return result;
    }

    private void SeekFiles(DirectoryInfo directory, List<FileTableRow> fileArray, string baseRoot)
    {
        try
        {
            var fileCount = CollectFiles(directory, fileArray, baseRoot);

            var folders = directory.GetDirectories();

            if (fileCount == 0 && folders.Length == 0)
            {
                EmptyFolders.Add(new FolderTableRow(directory.FullName, baseRoot));
            }

            foreach (var folder in folders)
            {
                SeekSubFolder(folder, fileArray, baseRoot);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddUnreadableFolder(directory, baseRoot, ex);
        }
    }

    private int CollectFiles(DirectoryInfo directory, List<FileTableRow> fileArray, string baseRoot)
    {
        var files = directory.GetFiles();
        foreach (var fileEntry in files)
        {
            if (!OperatingSystem.IsWindows() && !UnixFile.IsRegularFileOrFolder(fileEntry.FullName))
            {
                continue;
            }

            var file = new FileTableRow
            {
                FileName = fileEntry.Name,
                FilePath = IOUtils.GetRelativeFolder(fileEntry.DirectoryName, baseRoot),
                FileRoot = baseRoot,
                FileDateCreated = fileEntry.CreationTimeUtc,
                FileDateModified = fileEntry.LastWriteTimeUtc,
                FileSize = fileEntry.Length,
            };

            if (FileExclusionHandlers.Any(handler => handler.IsFileExcluded(file)))
            {
                continue;
            }

            fileArray.Add(file);
        }

        return files.Length;
    }

    private void SeekSubFolder(DirectoryInfo folder, List<FileTableRow> fileArray, string baseRoot)
    {
        if (!OperatingSystem.IsWindows() && !UnixFile.IsRegularFileOrFolder(folder.FullName))
        {
            return;
        }

        try
        {
            if (FolderExclusionHandlers.Any(handler => handler.IsFolderFiltered(baseRoot, folder)))
            {
                return;
            }

            SeekFiles(folder, fileArray, baseRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddUnreadableFolder(folder, baseRoot, ex);
        }
    }

    private void AddUnreadableFolder(DirectoryInfo folder, string baseRoot, Exception ex)
    {
        Log.Warning(ex, "Directory {Directory} could not be accessed.", folder);

        UnreadableFolders.Add(new FileExceptionEntry
        {
            File = new FileTableRow
            {
                FileRoot = baseRoot,
                FilePath = IOUtils.GetRelativeFolder(folder.FullName, baseRoot),
                FileName = ""
            },
            Exception = ex
        });
    }
}
