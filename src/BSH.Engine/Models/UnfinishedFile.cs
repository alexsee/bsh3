// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Engine.Models;

public sealed record UnfinishedFile(long FileVersionId, FileTypeKind FileType, string LongFileName, string Folder);
