// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// The new backup folder is the top level of a drive or network share, so the backups cannot be moved there.
/// </summary>
public class TargetIsDriveRootException : Exception
{
    public TargetIsDriveRootException() : base("Backups cannot be moved to the top level of a drive.") { }
}
