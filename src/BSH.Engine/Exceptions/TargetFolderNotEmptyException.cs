// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// The new backup folder already contains files, so the backups cannot be moved there.
/// </summary>
public class TargetFolderNotEmptyException : Exception
{
    public TargetFolderNotEmptyException() : base("The new backup folder already contains files.") { }
}
