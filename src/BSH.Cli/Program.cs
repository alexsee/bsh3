// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Runtime.InteropServices;
using Brightbits.BSH.Cli;
using CommandLine;
using Serilog;

if (OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This program is for Linux and macOS. Use the Backup Service Home app on Windows.");
    return ExitCode.Error;
}

// The engine texts would otherwise be German on some systems, while this program is English.
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

// Compressed and encrypted files do not keep their permissions, so new files are private to the user.
_ = NativeMethods.SetFileModeMask(0b000_111_111);

using var cancel = new CancellationTokenSource();
using var interrupt = new CancellationTokenSource();
using var ctrlC = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal => Stop(signal, keepCopiedFiles: false));
using var shutdown = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => Stop(signal, keepCopiedFiles: true));
using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, signal => Stop(signal, keepCopiedFiles: true));

return await Parser.Default
    .ParseArguments<InitOptions, BackupOptions, ListOptions, FilesOptions, RestoreOptions>(args)
    .MapResult(
        (InitOptions options) => RunAsync(options, commands => commands.InitAsync(options)),
        (BackupOptions options) => RunAsync(options, commands => commands.BackupAsync(options)),
        (ListOptions options) => RunAsync(options, commands => commands.ListAsync()),
        (FilesOptions options) => RunAsync(options, commands => commands.FilesAsync(options)),
        (RestoreOptions options) => RunAsync(options, commands => commands.RestoreAsync(options)),
        errors => Task.FromResult(errors.All(error =>
            error.Tag is ErrorType.HelpRequestedError or ErrorType.HelpVerbRequestedError or ErrorType.VersionRequestedError)
            ? ExitCode.Success
            : ExitCode.Usage));

void Stop(PosixSignalContext signal, bool keepCopiedFiles)
{
    signal.Cancel = true;
    if (keepCopiedFiles)
    {
        interrupt.Cancel();
    }

    cancel.Cancel();
}

async Task<int> RunAsync(CommonOptions options, Func<Commands, Task<int>> command)
{
    try
    {
        var dataFolder = options.DataFolder == null ? BackupSession.DefaultDataFolder : PathRules.Normalize(options.DataFolder);
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(
                Path.Combine(dataFolder, "log.txt"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 10,
                formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();
        return await command(new Commands(dataFolder, cancel.Token, interrupt.Token));
    }
    catch (CliException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return ExitCode.Error;
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
    {
        Console.Error.WriteLine("Canceled.");
        return ExitCode.Canceled;
    }
    catch (Exception ex)
    {
        Log.Error(ex, "The command failed.");
        Console.Error.WriteLine(ex.Message);
        return ExitCode.Error;
    }
    finally
    {
        await Log.CloseAndFlushAsync();
    }
}

internal static class NativeMethods
{
    [DllImport("libc", EntryPoint = "umask")]
    internal static extern int SetFileModeMask(int mask);
}
