// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Reflection;
using BSH.MainApp.Models;
using Serilog;

namespace BSH.MainApp.Services;

/// <summary>
/// Logs unhandled exceptions, shows a Continue/Exit prompt, and exits when needed.
/// </summary>
public sealed class UnhandledExceptionHandler
{
    private readonly Func<UnexpectedErrorReport, Task<bool>> askContinueAsync;
    private readonly Action exitApplication;
    private readonly Action<string, string> showFatalError;
    private readonly Action<Exception> logError;
    private readonly Action flushLogs;
    private int isPresenting;
    private volatile Exception? startupError;

    public UnhandledExceptionHandler(
        Func<UnexpectedErrorReport, Task<bool>> askContinueAsync,
        Action exitApplication,
        Action<string, string> showFatalError,
        Action<Exception>? logError = null,
        Action? flushLogs = null)
    {
        this.askContinueAsync = askContinueAsync;
        this.exitApplication = exitApplication;
        this.showFatalError = showFatalError;
        this.logError = logError ?? DefaultLog;
        this.flushLogs = flushLogs ?? Log.CloseAndFlush;
    }

    /// <summary>
    /// The app cannot run after this error, so it exits after the message.
    /// </summary>
    public Task HandleStartupFailureAsync(Exception exception)
    {
        startupError = exception;
        return HandleAsync(exception);
    }

    public async Task HandleAsync(Exception? exception, string? preferredMessage = null)
    {
        var resolved = Resolve(exception, preferredMessage);
        logError(resolved);

        if (Interlocked.Exchange(ref isPresenting, 1) == 1)
        {
            return;
        }

        try
        {
            var report = CreateReport(resolved, preferredMessage);
            var continueRunning = await askContinueAsync(report);
            if (startupError is { } failure && report.CanContinue)
            {
                // The start failed while this message for an earlier error was open.
                TryShowFatalError(failure);
            }

            if (!continueRunning || startupError != null)
            {
                exitApplication();
            }
        }
        catch (Exception ex)
        {
            // Without a window, the app would disappear without an explanation.
            logError(ex);
            TryShowFatalError(resolved);
            exitApplication();
        }
        finally
        {
            Interlocked.Exchange(ref isPresenting, 0);
        }
    }

    /// <summary>
    /// Windows ends the process after this call, so there is nothing to choose. A WinUI window would never
    /// appear if the failed thread is the UI thread.
    /// </summary>
    public void HandleTerminating(Exception? exception)
    {
        try
        {
            var resolved = Resolve(exception, preferredMessage: null);
            logError(resolved);
            TryShowFatalError(resolved);
        }
        finally
        {
            flushLogs();
        }
    }

    private void TryShowFatalError(Exception exception)
    {
        try
        {
            showFatalError(
                "AppDisplayName".GetLocalizedOrKey(),
                string.Format("Unhandled_Fatal_Text".GetLocalizedOrKey(), CreateReport(exception).Message));
        }
        catch (Exception ex)
        {
            // The app exits anyway.
            Log.Warning(ex, "The fatal error message could not be shown.");
        }
    }

    private UnexpectedErrorReport CreateReport(Exception exception, string? preferredMessage = null) =>
        new(exception, preferredMessage, Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown", DateTime.Now)
        {
            CanContinue = startupError == null
        };

    private static Exception Resolve(Exception? exception, string? preferredMessage) =>
        exception ?? new InvalidOperationException(
            string.IsNullOrWhiteSpace(preferredMessage)
                ? "Unhandled_NoExceptionDetails".GetLocalizedOrKey()
                : preferredMessage);

    private static void DefaultLog(Exception exception)
    {
        Log.Error(
            exception,
            "An unexpected error occurred. Source: {Source}. Message: {Message}",
            string.IsNullOrWhiteSpace(exception.Source) ? "(unknown)" : exception.Source,
            exception.Message);
    }
}
