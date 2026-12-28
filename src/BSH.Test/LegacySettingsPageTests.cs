// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Exceptions;
using Brightbits.BSH.Engine.Jobs;
using Brightbits.BSH.Main;
using BSH.Test.Fakes;
using NUnit.Framework;

namespace BSH.Test;

/// <summary>
/// Covers the settings page of the classic app.
/// </summary>
[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class LegacySettingsPageTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SettingsStayUsableWhenDecryptingFails(bool failsBeforeItStarts)
    {
        var failure = new DeviceNotReadyException();
        var configuration = new FakeConfigurationManager { Encrypt = 1, RemindSpace = "-1" };
        var backupService = new FailingEditService(failure, failsBeforeItStarts);
        using var backupController = new BackupController(backupService, configuration, () => false, (_, _) => Task.FromResult(false));

        var configurationProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.ConfigurationManager));
        var backupServiceProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.BackupService));
        var backupControllerProperty = typeof(BackupLogic).GetProperty(nameof(BackupLogic.BackupController));
        var previousConfiguration = BackupLogic.ConfigurationManager;
        var previousBackupService = BackupLogic.BackupService;
        var previousBackupController = BackupLogic.BackupController;
        var previousContext = SynchronizationContext.Current;
        var context = new RecordingContext();

        try
        {
            configurationProperty.SetValue(null, configuration);
            backupServiceProperty.SetValue(null, backupService);
            backupControllerProperty.SetValue(null, backupController);
            SynchronizationContext.SetSynchronizationContext(context);

            using var window = new Form();
            using var page = new ucConfig();
            window.Controls.Add(page);
            _ = window.Handle;

            typeof(ucConfig).GetMethod("cmdDeactivateEncrypt_Click", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(page, [page, EventArgs.Empty]);

            Assert.That(backupService.EditCount, Is.EqualTo(1));
            Assert.That(page.Enabled, Is.True);

            // The global error window still has to learn about the failure.
            Assert.That(context.RunPosted, Throws.Exception.SameAs(failure));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
            configurationProperty.SetValue(null, previousConfiguration);
            backupServiceProperty.SetValue(null, previousBackupService);
            backupControllerProperty.SetValue(null, previousBackupController);
        }
    }

    private sealed class FailingEditService(Exception failure, bool failsBeforeItStarts) : FakeBackupService
    {
        public int EditCount { get; private set; }

        public override bool HasPassword() => true;

        public override Task StartEdit(IJobReport jobReport, CancellationToken cancellationToken, bool silent = false)
        {
            EditCount++;
            return failsBeforeItStarts ? throw failure : Task.FromException(failure);
        }
    }

    /// <summary>
    /// Keeps what an event handler posts, so that its exception does not end the test run.
    /// </summary>
    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object State)> posted = new();

        public override void Post(SendOrPostCallback d, object state) => posted.Enqueue((d, state));

        public void RunPosted()
        {
            while (posted.TryDequeue(out var item))
            {
                item.Callback(item.State);
            }
        }
    }
}
