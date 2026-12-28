// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading.Tasks;
using Brightbits.BSH.Analyzers;
using BSH.Test.Helpers;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace BSH.Test;

public class AsyncCompletionAnalyzerTests
{
    // #654 (f52d7d2): synchronous scheduler adapters dropped ScheduleJob's task.
    [TestCase("scheduler.ScheduleJob(GetJob(action), trigger);", "BSH0001")]
    // #472 (0fcab14): these exact expressions produced Task<Task>, which was
    // stored as Task and completed before the backup/restore operation did.
    [TestCase("currentTask = Task.Factory.StartNew(async () => await backupJob.BackupAsync(cancellationToken));", "BSH0002")]
    [TestCase("currentTask = Task.Factory.StartNew(() => restoreJob.RestoreAsync(cancellationToken));", "BSH0002")]
    [TestCase("new ValueTask(Task.CompletedTask);", "BSH0001")]
    [TestCase("scheduler?.ScheduleJob(GetJob(action), trigger);", "BSH0001")]
    [TestCase("new TaskFactory<Task>().StartNew(() => Task.CompletedTask);", "BSH0001,BSH0002")]
    // The original scheduler callback became async void when converted to Action.
    [TestCase("action = async () => await backupJob.BackupAsync(cancellationToken);", "BSH0003")]
    [TestCase("AcceptAction(async () => await Task.Yield());", "BSH0003")]
    [TestCase("Action<int> callback = async value => await Task.Yield();", "BSH0003")]
    [TestCase("action = async delegate { await Task.Yield(); };", "BSH0003")]
    [TestCase("action = AsyncVoid;", "BSH0003")]
    // Ownership may be awaited, returned, synchronously observed, or retained.
    [TestCase("await scheduler.ScheduleJob(GetJob(action), trigger);", "")]
    [TestCase("return scheduler.ScheduleJob(GetJob(action), trigger);", "")]
    [TestCase("scheduler.ScheduleJob(GetJob(action), trigger).GetAwaiter().GetResult();", "")]
    [TestCase("currentTask = scheduler.ScheduleJob(GetJob(action), trigger);", "")]
    [TestCase("_ = scheduler.ScheduleJob(GetJob(action), trigger);", "")]
    [TestCase("currentTask = Task.Run(async () => await backupJob.BackupAsync(cancellationToken));", "")]
    [TestCase("currentTask = Task.Factory.StartNew(() => 42);", "")]
    [TestCase("Func<Task> callback = async () => await Task.Yield();", "")]
    [TestCase("action = () => { };", "")]
    [TestCase("Changed += async (sender, args) => await Task.Yield();", "")]
    [TestCase("ActionChanged += async () => await Task.Yield();", "")]
    public async Task DiagnosesTaskOwnership(string statement, string expectedIds)
    {
        var isAsync = statement.StartsWith("await ", StringComparison.Ordinal);
        var body = statement.StartsWith("return ", StringComparison.Ordinal)
            ? statement : statement + " return Task.CompletedTask;";
        var source = $$"""
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            class Example
            {
                Task currentTask;
                Example scheduler, backupJob, restoreJob;
                Action action;
                event EventHandler Changed;
                event Action ActionChanged;
                object trigger;
                CancellationToken cancellationToken;
                object GetJob(Action action) => null;
                Task ScheduleJob(object job, object trigger) => Task.CompletedTask;
                Task BackupAsync(CancellationToken token) => Task.CompletedTask;
                Task RestoreAsync(CancellationToken token) => Task.CompletedTask;
                void AcceptAction(Action callback) { }
                async void AsyncVoid() { await Task.Yield(); }
                {{(isAsync ? "async Task" : "Task")}} Run()
                {
                    {{(isAsync ? statement : body)}}
                }
            }
            """;
        var diagnostics = await AnalyzerRunner.RunAsync(new AsyncCompletionAnalyzer(), "Example", source);

        Assert.That(diagnostics.Select(d => d.Id).OrderBy(id => id),
            Is.EqualTo(expectedIds.Split(',', StringSplitOptions.RemoveEmptyEntries).OrderBy(id => id)));
        Assert.That(diagnostics.All(d => d.Severity == DiagnosticSeverity.Error), Is.True);
    }
}
