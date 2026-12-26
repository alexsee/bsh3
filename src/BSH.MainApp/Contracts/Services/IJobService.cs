// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Models;
using Brightbits.BSH.Engine.Runtime;

namespace BSH.MainApp.Contracts.Services;

public interface IJobService
{
    void Cancel();
    void Interrupt();
    Task<bool> CheckMediaAsync(ActionType action, bool silent = false);
    Task<JobSessionResult> CreateBackupAsync(string title, string description, bool statusDialog = true, bool fullBackup = false, bool shutdownPC = false, string sourceFolders = "", bool deferDiskSpaceError = false);
    Task ReportInsufficientDiskSpaceAsync(JobSessionResult result);
    Task<JobSessionResult> DeleteBackupAsync(string version, bool statusDialog = true);
    Task<JobSessionResult> DeleteBackupsAsync(List<string> versions, bool statusDialog = true);
    Task DeleteSingleFileAsync(string fileFilter, string folderFilter, bool statusDialog = true, IReadOnlyList<int>? versionIds = null);
    Task DeleteSelectedFilesAsync(IReadOnlyList<DeleteContentTarget> targets);
    Task<bool> RequestPassword(ActionType action);
    Task RestoreBackupAsync(string version, List<string> files, string destination, bool statusDialog = true);
    Task RestoreBackupAsync(string version, string file, string destination, bool statusDialog = true);
    Task ModifyBackupAsync(bool statusDialog = true);
}
