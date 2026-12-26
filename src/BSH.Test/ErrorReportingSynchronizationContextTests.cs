// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BSH.MainApp.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class ErrorReportingSynchronizationContextTests
{
    [Test]
    public void ErrorAfterAwaitInAsyncVoidMethod_IsReported()
    {
        var queue = new QueueSynchronizationContext();
        var reported = new List<Exception>();
        var previous = SynchronizationContext.Current;
        var gate = new TaskCompletionSource();
        var error = new InvalidOperationException("boom");

        async void Handler()
        {
            await gate.Task;
            throw error;
        }

        try
        {
            SynchronizationContext.SetSynchronizationContext(new ErrorReportingSynchronizationContext(queue, reported.Add));
            Handler();
            gate.SetResult();
            Assert.DoesNotThrow(queue.RunAll);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.That(reported, Is.EqualTo(new[] { error }));
    }

    [Test]
    public void Copy_AlsoReportsErrors()
    {
        var reported = new List<Exception>();
        var queue = new QueueSynchronizationContext();
        var copy = new ErrorReportingSynchronizationContext(queue, reported.Add).CreateCopy();

        copy.Post(_ => throw new InvalidOperationException("boom"), null);
        queue.RunAll();

        Assert.That(reported, Has.Count.EqualTo(1));
    }

    private sealed class QueueSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> queue = new();

        public override void Post(SendOrPostCallback d, object? state) => queue.Enqueue((d, state));

        public override SynchronizationContext CreateCopy() => this;

        public void RunAll()
        {
            while (queue.TryDequeue(out var item))
            {
                item.Callback(item.State);
            }
        }
    }
}
