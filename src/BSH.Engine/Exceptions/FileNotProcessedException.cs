// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

public class FileNotProcessedException : Exception
{
    public bool RequestCancel
    {
        get; set;
    }

    public FileNotProcessedException() : base(Resources.ERROR_FILE_NOT_PROCESSED) { }

    public FileNotProcessedException(Exception ex, bool cancel = false) : base(string.Format(Resources.ERROR_FILE_NOT_PROCESSED_REASON, ex.Message), ex)
    {
        this.RequestCancel = cancel;
    }
}
