// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Services.FileCollector;

namespace Brightbits.BSH.Engine.Contracts.Services;

public interface IFileCollectorService
{
    List<FolderTableRow> EmptyFolders
    {
        get;
        set;
    }

    /// <summary>
    /// Folders the last <see cref="GetLocalFileList"/> call could not read. The path is empty for the root itself.
    /// </summary>
    List<FileExceptionEntry> UnreadableFolders
    {
        get;
    }

    List<IFileExclusion> FileExclusionHandlers
    {
        get; set;
    }

    List<IFolderExclusion> FolderExclusionHandlers
    {
        get; set;
    }

    List<FileTableRow> GetLocalFileList(string root, bool subFolders = true);
}