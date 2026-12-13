// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// Several source folders would be stored under the same root folder name, so
/// their files would overwrite each other in the backup.
/// </summary>
public class SourceRootCollisionException : Exception
{
    public SourceRootCollisionException(string storedRoot, IReadOnlyList<string> folders)
        : base(string.Format(CultureInfo.CurrentCulture, Resources.ERROR_SOURCE_ROOT_COLLISION, storedRoot, string.Join(Environment.NewLine, folders)))
    {
        StoredRoot = storedRoot;
        Folders = folders;
    }

    public string StoredRoot
    {
        get;
    }

    public IReadOnlyList<string> Folders
    {
        get;
    }
}
