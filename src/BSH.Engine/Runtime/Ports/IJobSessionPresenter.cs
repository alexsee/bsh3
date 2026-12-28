// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Brightbits.BSH.Engine.Jobs;

namespace Brightbits.BSH.Engine.Runtime.Ports;

public interface IJobSessionPresenter : IJobReport
{
    Task ShowStatusWindowAsync();

    /// <summary>
    /// Handles completion of the job session, including optional shutdown/hibernate actions.
    /// Status-window completion actions should only be honored for a window opened by this session.
    /// </summary>
    Task CompleteAsync(bool triggerShutdown = false, bool honorCompletionActions = true);

    Task ShowErrorTaskRunningAsync();

    Task ShowErrorDeviceNotReadyAsync();

    /// <summary>
    /// Handles password request cancellation.
    /// </summary>
    Task ShowErrorPasswordRequiredAsync();

    /// <param name="action">The action that needs the password, so the prompt can name it.</param>
    Task<JobSessionPasswordRequest> RequestPasswordAsync(ActionType action);

    Task ShowErrorPasswordWrongAsync();

    /// <summary>
    /// Resolves the overwrite mode that should be carried into the next batch restore item.
    /// </summary>
    FileOverwrite ResolveBatchOverwriteChoice(FileOverwrite currentOverwrite);
}
