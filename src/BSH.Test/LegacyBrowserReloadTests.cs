// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Main;
using NUnit.Framework;

namespace BSH.Test;

public class LegacyBrowserReloadTests
{
    [TestCase(JobState.FINISHED)]
    [TestCase(JobState.CANCELED)]
    public void KeepsTheSelectedBackupAfterARestore(JobState jobState)
    {
        Assert.That(frmBrowser.ShouldReloadAfterReport(jobState, ActionType.Restore), Is.False);
    }

    [TestCase(JobState.FINISHED, ActionType.Backup)]
    [TestCase(JobState.CANCELED, ActionType.Backup)]
    [TestCase(JobState.FINISHED, ActionType.Delete)]
    [TestCase(JobState.CANCELED, ActionType.Delete)]
    [TestCase(JobState.FINISHED, ActionType.Modify)]
    public void ReloadsAfterAJobThatMayChangeBackups(JobState jobState, ActionType action)
    {
        Assert.That(frmBrowser.ShouldReloadAfterReport(jobState, action), Is.True);
    }

    [TestCase(JobState.FINISHED)]
    [TestCase(JobState.CANCELED)]
    public void ReloadsWhenTheBrowserWasOpenedDuringTheJob(JobState jobState)
    {
        Assert.That(frmBrowser.ShouldReloadAfterReport(jobState, null), Is.True);
    }

    [TestCase(JobState.RUNNING)]
    [TestCase(JobState.ERROR)]
    public void DoesNotReloadBeforeAJobEndsOrAfterAnError(JobState jobState)
    {
        Assert.That(frmBrowser.ShouldReloadAfterReport(jobState, ActionType.Backup), Is.False);
    }
}
