// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.RegularExpressions;
using Serilog;

namespace Brightbits.BSH.Engine.Services.FileCollector;

internal sealed class ExclusionMask
{
    private static readonly ILogger _logger = Log.ForContext<ExclusionMask>();
    private CachedPattern _cachedPattern;

    public bool IsMatch(string pattern, string path)
    {
        var cachedPattern = _cachedPattern;
        if (cachedPattern?.Pattern != pattern)
        {
            cachedPattern = new CachedPattern(pattern, Compile(pattern));
            _cachedPattern = cachedPattern;
        }

        try
        {
            return cachedPattern.Regex?.IsMatch(path) == true;
        }
        catch (RegexMatchTimeoutException ex)
        {
            _logger.Error(ex, "Exclusion mask {Pattern} timed out for {Path}.", pattern, path);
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

    private sealed record CachedPattern(string Pattern, Regex Regex);
}
