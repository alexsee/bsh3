// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

#nullable enable

using System.Collections.Generic;

namespace Brightbits.BSH.Engine.Models;

/// <summary>
/// A file or folder to delete. A null file name denotes a folder, and null version IDs denote all backups.
/// </summary>
public sealed record DeleteContentTarget(string? FileName, string Path, IReadOnlyList<int>? VersionIds = null);
