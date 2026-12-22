// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Models;

/// <summary>
/// A file that an unfinished backup copied to the medium.
/// </summary>
/// <param name="VersionDate">Names the folder of the unfinished backup on the medium.</param>
public sealed record UnfinishedFile(long FileVersionId, FileTypeKind FileType, string LongFileName, string VersionDate);
