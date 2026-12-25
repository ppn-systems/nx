// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Media.Tests;

/// <summary>One request as it arrived: the request line, the headers and the bytes of the body, undecoded.</summary>
internal sealed record CapturedRequest(string Method, string Target, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>A loopback listener that keeps the raw request of one call and answers it as a bucket without checksums would.</summary>
internal sealed class S3CaptureServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public S3CaptureServer() => _listener.Start();

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public async Task<CapturedRequest> CaptureAsync(byte[] answerBody, CancellationToken ct)
    {
        using TcpClient client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
        NetworkStream stream = client.GetStream();

        using MemoryStream received = new();
        byte[] chunk = new byte[16 * 1024];
        int headerEnd;
        while ((headerEnd = received.GetBuffer().AsSpan(0, (int)received.Length).IndexOf("\r\n\r\n"u8)) < 0)
        {
            await ReadMoreAsync(stream, chunk, received, ct).ConfigureAwait(false);
        }

        string[] lines = Encoding.ASCII.GetString(received.GetBuffer(), 0, headerEnd).Split("\r\n");
        string[] requestLine = lines[0].Split(' ');
        Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines[1..])
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            headers.Add(line[..colon], line[(colon + 1)..].Trim());
        }

        if (headers.ContainsKey("Expect"))
        {
            await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);
        }

        int bodyStart = headerEnd + 4;
        int length = headers.TryGetValue("Content-Length", out string? value) ? int.Parse(value, CultureInfo.InvariantCulture) : 0;
        while (received.Length < bodyStart + length)
        {
            await ReadMoreAsync(stream, chunk, received, ct).ConfigureAwait(false);
        }

        byte[] body = received.ToArray()[bodyStart..];
        string status = requestLine[0] == "DELETE" ? "204 No Content" : "200 OK";
        string answer = $"HTTP/1.1 {status}\r\nETag: \"d41d8cd98f00b204e9800998ecf8427e-1\"\r\nContent-Length: {answerBody.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), ct).ConfigureAwait(false);
        await stream.WriteAsync(answerBody, ct).ConfigureAwait(false);

        return new CapturedRequest(requestLine[0], requestLine[1], headers, body);
    }

    public void Dispose() => _listener.Dispose();

    private static async Task ReadMoreAsync(NetworkStream stream, byte[] chunk, MemoryStream received, CancellationToken ct)
    {
        int read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
        if (read == 0)
        {
            throw new IOException("The request ended early.");
        }

        await received.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
    }
}
