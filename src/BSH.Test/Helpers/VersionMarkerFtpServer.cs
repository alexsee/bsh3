// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BSH.Test.Helpers;

internal sealed class VersionMarkerFtpServer : IAsyncDisposable
{
    /// <summary>Returned by <see cref="Intercept"/> to end the connection without a reply.</summary>
    public const string Disconnect = "";

    /// <summary>Like <see cref="Disconnect"/>, but the client can connect again while sessions are left.</summary>
    public const string DropConnection = "drop";

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource cancellation = new(TimeSpan.FromSeconds(15));
    private readonly Task session;
    private readonly byte[] marker;
    private readonly bool rejectUploads;
    private readonly X509Certificate2 certificate;
    private readonly int sessionCount;
    private readonly bool implicitTls;
    private readonly string remoteFileName;

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public bool MarkerDownloaded { get; private set; }
    public bool UploadReceived { get; private set; }
    public bool LoggedIn { get; private set; }
    public List<string> FileChanges { get; } = [];
    public Func<int, bool> RejectRename { get; init; } = _ => false;
    public bool RejectDelete { get; init; }
    /// <summary>Set to serve and store these files by their full path instead of the marker.</summary>
    public ConcurrentDictionary<string, byte[]> Files { get; init; }
    public Func<string, bool> TruncateUpload { get; init; } = _ => false;
    public bool ReportsSizes { get; init; }
    public string TlsUpgradeCommand { get; private set; }

    public VersionMarkerFtpServer(string marker, bool rejectUploads = false, X509Certificate2 certificate = null)
        : this(Encoding.UTF8.GetBytes(marker), rejectUploads, certificate)
    {
    }

    public VersionMarkerFtpServer(byte[] marker, bool rejectUploads = false, X509Certificate2 certificate = null,
        int sessionCount = 1, bool implicitTls = false, string remoteFileName = "backup.bshv")
    {
        this.marker = marker;
        this.rejectUploads = rejectUploads;
        this.certificate = certificate;
        this.sessionCount = sessionCount;
        this.implicitTls = implicitTls;
        this.remoteFileName = remoteFileName;
        listener.Start();
        session = RunAsync();
    }

    private string ListFiles(string directory)
    {
        return Files == null
            ? $"/backups/{remoteFileName}\r\n"
            : string.Concat(Files.Keys
                .Where(path => path[..path.LastIndexOf('/')] == directory.TrimEnd('/'))
                .Select(path => path + "\r\n"));
    }

    private async Task RunAsync()
    {
        // An implicit FTPS endpoint sends no FTP greeting on the initial explicit probe.
        using var explicitProbe = implicitTls ? await listener.AcceptTcpClientAsync(cancellation.Token) : null;
        for (var i = 0; i < sessionCount; i++)
        {
            using var client = await listener.AcceptTcpClientAsync(cancellation.Token);
            await RunSessionAsync(client);
        }
    }

    private async Task RunSessionAsync(TcpClient client)
    {
        using var stream = client.GetStream();
        using var greetingWriter = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" };
        if (!implicitTls)
        {
            await greetingWriter.WriteLineAsync("220 FTP fixture");
        }

        using var tlsStream = certificate == null ? null : new SslStream(stream, leaveInnerStreamOpen: true);
        if (tlsStream != null)
        {
            if (!implicitTls)
            {
                using var greetingReader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                TlsUpgradeCommand = await greetingReader.ReadLineAsync(cancellation.Token);
                await greetingWriter.WriteLineAsync("234 Start TLS");
            }
            try
            {
                await tlsStream.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions { ServerCertificate = certificate }, cancellation.Token);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException)
            {
                return; // The client can reject the fixture certificate.
            }
        }

        Stream controlStream = tlsStream ?? (Stream)stream;
        using var reader = new StreamReader(controlStream, Encoding.ASCII, leaveOpen: true);
        using var writer = new StreamWriter(controlStream, Encoding.ASCII, leaveOpen: true) { AutoFlush = true, NewLine = "\r\n" };
        TcpListener dataListener = null;
        string renameSource = null;
        try
        {
            if (implicitTls)
            {
                await writer.WriteLineAsync("220 FTP fixture");
            }

            while (await ReadCommandAsync(reader, writer) is { } command)
            {
                var argument = command.Contains(' ') ? command[(command.IndexOf(' ') + 1)..] : "";
                byte[] content = null;
                Files?.TryGetValue(argument, out content);
                switch (command.Split(' ')[0])
                {
                    case "USER": await writer.WriteLineAsync("331 Password required"); break;
                    case "PASS":
                        LoggedIn = true;
                        await writer.WriteLineAsync("230 Logged in");
                        break;
                    case "PBSZ":
                    case "PROT": await writer.WriteLineAsync("200 OK"); break;
                    case "SYST": await writer.WriteLineAsync("215 UNIX Type: L8"); break;
                    case "FEAT" when ReportsSizes: await writer.WriteLineAsync("211-Extensions\r\n SIZE\r\n211 End"); break;
                    case "FEAT": await writer.WriteLineAsync("211 No extensions"); break;
                    case "PWD": await writer.WriteLineAsync("257 \"/\""); break;
                    case "CWD": await writer.WriteLineAsync("250 Directory changed"); break;
                    case "TYPE": await writer.WriteLineAsync("200 OK"); break;
                    case "SIZE" or "RETR" when Files != null && content == null:
                        await writer.WriteLineAsync("550 File not found");
                        break;
                    case "DELE":
                        FileChanges.Add(command);
                        Files?.TryRemove(argument, out _);
                        await writer.WriteLineAsync(RejectDelete ? "550 File not found" : "250 File deleted");
                        break;
                    case "RNFR":
                        renameSource = argument;
                        await writer.WriteLineAsync("350 Ready for destination name");
                        break;
                    case "RNTO":
                        FileChanges.Add(command);
                        if (Files != null && Files.TryRemove(renameSource, out var renamed))
                        {
                            Files[argument] = renamed;
                        }

                        await writer.WriteLineAsync(RejectRename(FileChanges.Count(change => change.StartsWith("RNTO", StringComparison.Ordinal)))
                            ? "553 File exists"
                            : "250 Renamed");
                        break;
                    case "SIZE": await writer.WriteLineAsync($"213 {(content ?? marker).Length}"); break;
                    case "MDTM": await writer.WriteLineAsync("213 20260101000000"); break;
                    case "EPSV":
                    case "PASV":
                        dataListener?.Stop();
                        dataListener = new TcpListener(IPAddress.Loopback, 0);
                        dataListener.Start();
                        var port = ((IPEndPoint)dataListener.LocalEndpoint).Port;
                        await writer.WriteLineAsync(command.StartsWith("EPSV", StringComparison.Ordinal)
                            ? $"229 Entering Extended Passive Mode (|||{port}|)"
                            : $"227 Entering Passive Mode (127,0,0,1,{port / 256},{port % 256})");
                        break;
                    case "STOR":
                        FileChanges.Add(command);
                        await writer.WriteLineAsync("150 Opening data connection");
                        using (var uploadClient = await dataListener.AcceptTcpClientAsync(cancellation.Token))
                        {
                            using var upload = new MemoryStream();
                            await uploadClient.GetStream().CopyToAsync(upload, cancellation.Token);
                            if (Files != null)
                            {
                                Files[argument] = TruncateUpload(argument) ? upload.ToArray()[..^1] : upload.ToArray();
                            }
                        }
                        UploadReceived = true;
                        await writer.WriteLineAsync(rejectUploads ? "550 Upload rejected" : "226 Transfer complete");
                        break;
                    case "NLST":
                    case "RETR":
                        await writer.WriteLineAsync("150 Opening data connection");
                        using (var dataClient = await dataListener.AcceptTcpClientAsync(cancellation.Token))
                        {
                            var payload = command.StartsWith("NLST", StringComparison.Ordinal)
                                ? Encoding.ASCII.GetBytes(ListFiles(argument))
                                : content ?? marker;
                            await dataClient.GetStream().WriteAsync(payload, cancellation.Token);
                        }
                        MarkerDownloaded |= command.StartsWith("RETR", StringComparison.Ordinal);
                        await writer.WriteLineAsync("226 Transfer complete");
                        break;
                    case "QUIT": await writer.WriteLineAsync("221 Goodbye"); return;
                    default: await writer.WriteLineAsync("502 Command not implemented"); break;
                }
            }
        }
        catch (IOException) when (tlsStream != null && !LoggedIn)
        {
            // A rejected certificate can also close the connection after server authentication.
        }
        finally
        {
            dataListener?.Stop();
        }
    }

    /// <summary>Set to answer a command with another reply. Return null to handle it normally.</summary>
    public Func<string, string> Intercept { get; init; } = _ => null;

    private async Task<string> ReadCommandAsync(StreamReader reader, StreamWriter writer)
    {
        while (await reader.ReadLineAsync(cancellation.Token) is { } command)
        {
            var reply = Intercept(command);
            if (reply == null)
            {
                return command;
            }

            if (reply == Disconnect)
            {
                // The client must not be able to connect again.
                listener.Stop();
                return null;
            }

            if (reply == DropConnection)
            {
                return null;
            }

            await writer.WriteLineAsync(reply);
        }

        return null;
    }

    public async ValueTask DisposeAsync()
    {
        await cancellation.CancelAsync();
        try { await session; }
        catch (OperationCanceledException) { }
        finally
        {
            // Stopping earlier could close the socket while the session starts to wait for the next client.
            listener.Stop();
            cancellation.Dispose();
        }
    }
}
