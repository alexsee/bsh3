// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.RegularExpressions;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

internal sealed class ExclusionMask
{
    private static readonly ILogger _logger = Log.ForContext<ExclusionMask>();
    private readonly Regex _regex;

    public ExclusionMask(string pattern)
    {
        _regex = string.IsNullOrEmpty(pattern) ? null : Compile(pattern);
    }

    public bool IsMatch(string path)
    {
        try
        {
            return _regex?.IsMatch(path) == true;
        }
        catch (RegexMatchTimeoutException ex)
        {
            _logger.Error(ex, "Exclusion mask {Pattern} timed out for {Path}.", _regex, path);
            return false;
        }
    }

    private static Regex Compile(string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.Compiled | RegexOptions.Singleline, TimeSpan.FromSeconds(10));
        }
        catch (RegexParseException ex)
        {
            _logger.Error(ex, "Invalid exclusion mask {Pattern} was ignored.", pattern);
            return null;
        }
    }
}
