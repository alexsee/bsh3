// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

public class AmbiguousRestoreLocationException : Exception
{
    public AmbiguousRestoreLocationException(IReadOnlyList<string> candidates)
        : base(string.Format(CultureInfo.CurrentCulture, Resources.ERROR_RESTORE_LOCATION_AMBIGUOUS, string.Join(Environment.NewLine, candidates)))
    {
        Candidates = candidates;
    }

    public IReadOnlyList<string> Candidates
    {
        get;
    }
}
