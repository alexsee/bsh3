// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// The current backup medium could not get the latest database before a switch. Nothing was switched.
/// </summary>
public class OldMediumNotUpdatedException : Exception
{
    public OldMediumNotUpdatedException(Exception innerException)
        : base(Resources.ERROR_OLD_MEDIUM_NOT_UPDATED, innerException) { }
}
