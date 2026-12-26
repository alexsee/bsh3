// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BSH.MainApp.Models;
using BSH.MainApp.Services;
using NUnit.Framework;

namespace BSH.Test;

public class UnhandledExceptionHandlerTests
{
    [Test]
    public async Task HandleAsyncLogsExceptionWithMessageAndSource()
    {
        var logged = new List<Exception>();
        var handler = CreateHandler(logged.Add, askContinue: true);
        var exception = CreateException("disk I/O failed", "BSH.MainApp.Services.JobService");

        await handler.HandleAsync(exception);

        Assert.That(logged, Has.Count.EqualTo(1));
        Assert.That(logged[0], Is.SameAs(exception));
        Assert.That(logged[0].Message, Is.EqualTo("disk I/O failed"));
        Assert.That(logged[0].Source, Is.EqualTo("BSH.MainApp.Services.JobService"));
    }

    [Test]
    public async Task HandleAsyncShowsNonCrypticContentWithMessageSourceAndStack()
    {
        UnexpectedErrorReport? shown = null;
        var handler = CreateHandler(
            _ => { },
            askContinue: true,
            onAsk: report => shown = report);
        var exception = CreateException("database is locked", "BSH.Engine.Database");

        await handler.HandleAsync(exception);

        Assert.That(shown!.Message, Is.EqualTo("database is locked"));
        Assert.That(shown.Details, Does.Contain("database is locked"));
        Assert.That(shown.Details, Does.Contain("BSH.Engine.Database"));
        Assert.That(shown.Details, Does.Contain("CreateException"));
    }

    [Test]
    public async Task HandleAsyncNullExceptionStillLogsAndShowsContent()
    {
        var logged = new List<Exception>();
        UnexpectedErrorReport? shown = null;
        var handler = CreateHandler(
            logged.Add,
            askContinue: true,
            onAsk: report => shown = report);

        await handler.HandleAsync(null);

        Assert.That(logged, Has.Count.EqualTo(1));
        Assert.That(shown!.Message, Is.Not.Empty);
    }

    [Test]
    public async Task HandleAsyncPrefersExplicitMessageWhenProvided()
    {
        UnexpectedErrorReport? shown = null;
        var handler = CreateHandler(
            _ => { },
            askContinue: true,
            onAsk: report => shown = report);

        await handler.HandleAsync(
            new InvalidOperationException("generic wrapper"),
            preferredMessage: "Original WinUI fault message");

        Assert.That(shown!.Message, Is.EqualTo("Original WinUI fault message"));
    }

    [Test]
    public async Task HandleAsyncShowsShortMessageWhenWinUiMessageRepeatsTheStackTrace()
    {
        UnexpectedErrorReport? shown = null;
        var handler = CreateHandler(_ => { }, askContinue: true, onAsk: report => shown = report);
        var exception = CreateException("disk I/O failed", "BSH.Engine");

        await handler.HandleAsync(exception, preferredMessage: exception.ToString());

        Assert.That(shown!.Message, Is.EqualTo("disk I/O failed"));
        Assert.That(shown.Details, Does.Contain("CreateException"));
    }

    [Test]
    public async Task HandleAsyncUnwrapsAggregateExceptionForUserContent()
    {
        UnexpectedErrorReport? shown = null;
        var handler = CreateHandler(
            _ => { },
            askContinue: true,
            onAsk: report => shown = report);

        await handler.HandleAsync(new AggregateException(
            new InvalidOperationException("inner disk failure"),
            new IOException("inner path missing")));

        Assert.That(shown!.Message, Does.Contain("inner disk failure"));
        Assert.That(shown.Message, Does.Contain("inner path missing"));
        Assert.That(shown.Message, Does.Not.Contain("One or more errors occurred"));
    }

    [Test]
    public async Task HandleAsyncExitsWhenUserChoosesExit()
    {
        var exited = false;
        var handler = CreateHandler(_ => { }, askContinue: false, onExit: () => exited = true);

        await handler.HandleAsync(new InvalidOperationException("boom"));

        Assert.That(exited, Is.True);
    }

    [Test]
    public async Task HandleAsyncDoesNotExitWhenUserContinues()
    {
        var exited = false;
        var handler = CreateHandler(_ => { }, askContinue: true, onExit: () => exited = true);

        await handler.HandleAsync(new InvalidOperationException("boom"));

        Assert.That(exited, Is.False);
    }

    [Test]
    public async Task HandleAsyncShowsFatalErrorAndExitsWhenPresentationFails()
    {
        var steps = new List<string>();
        var handler = new UnhandledExceptionHandler(
            askContinueAsync: _ => throw new InvalidOperationException("no UI"),
            exitApplication: () => steps.Add("exit"),
            showFatalError: (_, _) => steps.Add("message"),
            logError: _ => { });

        await handler.HandleAsync(new InvalidOperationException("boom"));

        Assert.That(steps, Is.EqualTo(new[] { "message", "exit" }));
    }

    [Test]
    public void HandleTerminatingShowsFatalErrorWithoutAskingAndFlushesLogs()
    {
        var steps = new List<string>();
        var handler = new UnhandledExceptionHandler(
            askContinueAsync: _ =>
            {
                steps.Add("ask");
                return Task.FromResult(true);
            },
            exitApplication: () => steps.Add("exit"),
            showFatalError: (_, _) => steps.Add("message"),
            logError: _ => steps.Add("log"),
            flushLogs: () => steps.Add("flush"));

        handler.HandleTerminating(new InvalidOperationException("fatal"));

        Assert.That(steps, Is.EqualTo(new[] { "log", "message", "flush" }));
    }

    [Test]
    public async Task HandleStartupFailureAsyncExitsWithoutOfferingToContinue()
    {
        UnexpectedErrorReport? shown = null;
        var exits = 0;
        var handler = CreateHandler(_ => { }, askContinue: true, onExit: () => exits++, onAsk: report => shown = report);

        await handler.HandleStartupFailureAsync(new InvalidOperationException("boom"));

        Assert.That(shown!.CanContinue, Is.False);
        Assert.That(exits, Is.EqualTo(1));
    }

    [Test]
    public async Task HandleStartupFailureAsyncWhileAnotherErrorIsOpenShowsItAfterwardsAndExits()
    {
        var answer = new TaskCompletionSource<bool>();
        var steps = new List<string>();
        var handler = new UnhandledExceptionHandler(
            askContinueAsync: _ => answer.Task,
            exitApplication: () => steps.Add("exit"),
            showFatalError: (_, _) => steps.Add("message"),
            logError: _ => { });

        var first = handler.HandleAsync(new InvalidOperationException("first"));
        await handler.HandleStartupFailureAsync(new InvalidOperationException("startup"));
        answer.SetResult(true);
        await first;

        Assert.That(steps, Is.EqualTo(new[] { "message", "exit" }));
    }

    private static UnhandledExceptionHandler CreateHandler(
        Action<Exception> logError,
        bool askContinue,
        Action? onExit = null,
        Action<UnexpectedErrorReport>? onAsk = null)
    {
        return new UnhandledExceptionHandler(
            askContinueAsync: report =>
            {
                onAsk?.Invoke(report);
                return Task.FromResult(askContinue);
            },
            exitApplication: () => onExit?.Invoke(),
            showFatalError: (_, _) => { },
            logError: logError);
    }

    private static Exception CreateException(string message, string source)
    {
        try
        {
            throw new InvalidOperationException(message) { Source = source };
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
