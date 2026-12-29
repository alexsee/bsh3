// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Brightbits.BSH.Engine.Utils;

public static class DiskSpacePreflight
{
    public const long DefaultSlackBytes = 16L * 1024 * 1024;

    public static long EstimateRequiredBytes(IEnumerable<double> fileSizes, long slackBytes = DefaultSlackBytes)
    {
        ArgumentNullException.ThrowIfNull(fileSizes);

        long total = slackBytes > 0 ? slackBytes : 0;
        foreach (var size in fileSizes)
        {
            if (size > 0)
            {
                total += (long)size;
            }
        }

        return total;
    }

    public static bool IsClearlyInsufficient(long freeSpaceBytes, long estimatedRequiredBytes)
        => freeSpaceBytes > 0 && estimatedRequiredBytes > freeSpaceBytes;
}
