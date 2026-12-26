// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

namespace BSH.MainApp.Helpers;

/// <summary>
/// Reports errors that an async event handler or command throws after its first await. WinUI does not raise
/// <c>Application.UnhandledException</c> for them. Windows ends the process without a log entry or a message.
/// </summary>
internal sealed class ErrorReportingSynchronizationContext : SynchronizationContext
{
    private readonly SynchronizationContext inner;
    private readonly Action<Exception> reportError;

    public ErrorReportingSynchronizationContext(SynchronizationContext inner, Action<Exception> reportError)
    {
        this.inner = inner;
        this.reportError = reportError;
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        inner.Post(
            callbackState =>
            {
                try
                {
                    d(callbackState);
                }
                catch (Exception ex)
                {
                    reportError(ex);
                }
            },
            state);
    }

    public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);

    public override SynchronizationContext CreateCopy() => new ErrorReportingSynchronizationContext(inner.CreateCopy(), reportError);
}
