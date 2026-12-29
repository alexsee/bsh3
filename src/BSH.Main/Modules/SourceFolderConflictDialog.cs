// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using Brightbits.BSH.Engine.Services.FileCollector;
using BSH.Main.Properties;

namespace Brightbits.BSH.Main;

static class SourceFolderConflictDialog
{
    public static bool ShowIfConflicting(IEnumerable<string> sources, string newSource)
    {
        var conflicts = SourceFolders.FindConflictsWithNewSource(sources, newSource, BackupLogic.ConfigurationManager);
        if (conflicts.Count == 0)
        {
            return false;
        }

        MessageBox.Show(
            string.Format(CultureInfo.CurrentCulture, Resources.DLG_UC_CONFIG_MSG_ERROR_STORED_NAME_CONFLICT_TEXT, string.Join(Environment.NewLine, conflicts)),
            Resources.DLG_UC_CONFIG_MSG_ERROR_SAME_DIRECTORY_NAME_TITLE,
            MessageBoxButtons.OK,
            MessageBoxIcon.Exclamation);
        return true;
    }
}
