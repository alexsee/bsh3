// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace BSH.Test.Helpers;

/// <summary>Answers one update check on the loopback address and keeps its User-Agent.</summary>
public sealed class UpdateFeedServer : IDisposable
{
    private const string UserAgentHeader = "User-Agent: ";

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly Task request;

    public UpdateFeedServer(string version)
    {
        listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/feed.xml";
        request = AnswerAsync($"<item><version>{version}</version><url>http://127.0.0.1/setup.exe</url></item>");
    }

    public string Url { get; }

    public string UserAgent { get; private set; } = string.Empty;

    public void Dispose()
    {
        listener.Stop();
        try
        {
            request.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
            // No check connected before the server stopped.
        }
    }

    private async Task AnswerAsync(string body)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        while (await reader.ReadLineAsync() is { Length: > 0 } line)
        {
            if (line.StartsWith(UserAgentHeader, StringComparison.OrdinalIgnoreCase))
            {
                UserAgent = line[UserAgentHeader.Length..];
            }
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/xml\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
    }
}
