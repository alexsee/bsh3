// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

public class MediumNotEmptyException : Exception
{
    public MediumNotEmptyException() : base(Resources.ERROR_MEDIUM_NOT_EMPTY) { }
}
