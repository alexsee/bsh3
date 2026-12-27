// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using BSH.MainApp.Models;

namespace BSH.MainApp.Contracts;

public interface IStatusReport
{
    void ReportAction(ActionType action, bool silent);

    void ReportState(JobState jobState);

    /// <summary>
    /// The user canceled the running job. It may still finish a file or undo its changes.
    /// </summary>
    void ReportCanceling();

    void ReportStatus(string title, string text);

    void ReportProgress(int total, int current);

    void ReportFileProgress(string file);

    void ReportSystemStatus(SystemStatus systemStatus);
}