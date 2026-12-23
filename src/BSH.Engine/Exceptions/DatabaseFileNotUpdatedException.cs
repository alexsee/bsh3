// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

public class DatabaseFileNotUpdatedException : Exception
{
    public DatabaseFileNotUpdatedException() : base(Resources.ERROR_DATABASE_NOT_UPDATED) { }
}
