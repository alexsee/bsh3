// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Brightbits.BSH.Engine.Models;

public class FileDetails
{
    public string RestorePath
    {
        get; set;
    }

    public IReadOnlyList<AvailableFileVersion> AvailableVersions
    {
        get; set;
    } = [];
}
