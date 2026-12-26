// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

public class NoSourceFolderSelectedException : Exception
{
    public NoSourceFolderSelectedException() : base(Resources.ERROR_NO_SOURCE_FOLDER) { }
}
