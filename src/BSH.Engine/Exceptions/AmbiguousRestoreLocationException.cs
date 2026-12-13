// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using Brightbits.BSH.Engine.Properties;

namespace Brightbits.BSH.Engine.Exceptions;

/// <summary>
/// A file can't be restored to its original location because several backup
/// sources share its stored root folder. The user must choose a destination.
/// </summary>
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
