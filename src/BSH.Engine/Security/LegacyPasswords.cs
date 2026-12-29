// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Linq;

namespace Brightbits.BSH.Engine.Security;

/// <remarks>
/// The WinForms password window used to remove quotation marks and apostrophes without telling the user.
/// Backups encrypted with such a password need the shortened form.
/// </remarks>
public static class LegacyPasswords
{
    private static readonly char[] RemovedCharacters = ['"', '\''];

    public static IEnumerable<string> GetCandidates(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return [];
        }

        var parts = password.Split(RemovedCharacters);

        // Pasting only lost the characters. While typing, each removal also moved the cursor to the start,
        // so the text typed after it ended up in front.
        return new[] { password, string.Concat(parts), string.Concat(parts.Reverse()) }
            .Where(candidate => candidate.Length > 0)
            .Distinct();
    }
}
