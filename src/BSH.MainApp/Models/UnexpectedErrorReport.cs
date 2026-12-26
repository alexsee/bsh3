// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Models;

/// <summary>
/// The content of the unexpected error window: a short message, and the full error for support.
/// </summary>
public sealed class UnexpectedErrorReport
{
    public UnexpectedErrorReport(Exception exception, string? preferredMessage, string version, DateTime time)
    {
        Message = GetMessage(exception, preferredMessage);

        // Support reads the details, so they are the same in every language.
        Details = string.Join(
            Environment.NewLine,
            $"Backup Service Home {version}, {time:yyyy-MM-dd HH:mm:ss}",
            $"Message: {Message}",
            $"Source: {exception.Source}",
            "",
            exception.ToString());
    }

    public string Message { get; }

    public string Details { get; }

    /// <summary>
    /// False if the app failed while starting. It would keep running without a tray icon or backups.
    /// </summary>
    public bool CanContinue { get; init; } = true;

    private static string GetMessage(Exception exception, string? preferredMessage)
    {
        var message = GetExceptionMessage(exception);

        // WinUI can repeat the type and the stack trace in its message. The short one is easier to read.
        var preferredAddsNothing = string.IsNullOrWhiteSpace(preferredMessage)
            || (!string.IsNullOrWhiteSpace(message) && preferredMessage.Contains(message, StringComparison.Ordinal));
        if (!preferredAddsNothing)
        {
            return preferredMessage!.Trim();
        }

        return string.IsNullOrWhiteSpace(message) ? "Unhandled_NoMessage".GetLocalizedOrKey() : message;
    }

    private static string GetExceptionMessage(Exception exception)
    {
        if (exception is not AggregateException aggregate)
        {
            return exception.Message;
        }

        var innerMessages = aggregate.Flatten().InnerExceptions
            .Select(inner => inner.Message)
            .Where(message => !string.IsNullOrWhiteSpace(message))
            .Distinct()
            .ToArray();

        return innerMessages.Length > 0 ? string.Join(Environment.NewLine, innerMessages) : exception.Message;
    }
}
