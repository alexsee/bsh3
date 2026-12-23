// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using BSH.MainApp.Helpers;
using NUnit.Framework;

namespace BSH.Test;

public class LatestValueUpdaterTests
{
    [Test]
    public void OnlyTheLatestValueIsShown()
    {
        var queue = new Queue<Action>();
        var shown = new List<int>();
        var updater = new LatestValueUpdater<int>(action => { queue.Enqueue(action); return true; }, shown.Add);

        updater.Report(1);
        updater.Report(2);
        updater.Report(3);
        Assert.That(queue, Has.Count.EqualTo(1));

        queue.Dequeue()();
        updater.Report(4);
        queue.Dequeue()();

        Assert.That(shown, Is.EqualTo(new[] { 3, 4 }));
    }

    [Test]
    public void AFailedEnqueueDoesNotBlockLaterValues()
    {
        var canEnqueue = false;
        var shown = new List<int>();
        var updater = new LatestValueUpdater<int>(
            action =>
            {
                if (canEnqueue)
                {
                    action();
                }

                return canEnqueue;
            },
            shown.Add);

        updater.Report(1);
        canEnqueue = true;
        updater.Report(2);

        Assert.That(shown, Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void AFailedUpdateDoesNotBlockLaterValues()
    {
        var shown = new List<int>();
        var updater = new LatestValueUpdater<int>(
            action => { action(); return true; },
            value =>
            {
                if (value == 1)
                {
                    throw new InvalidOperationException("ui");
                }

                shown.Add(value);
            });

        Assert.That(() => updater.Report(1), Throws.InvalidOperationException);
        updater.Report(2);

        Assert.That(shown, Is.EqualTo(new[] { 2 }));
    }
}
