// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace Brightbits.BSH.Cli;

public static class ExitCode
{
    public const int Success = 0;
    public const int Error = 1;
    public const int Usage = 2;

    /// <summary>
    /// The backup was stored, but some files are missing in it.
    /// </summary>
    public const int FilesFailed = 3;

    public const int Canceled = 130;
}
