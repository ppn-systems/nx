// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Socket.Tests;

/// <summary>A server that accepts the WebSocket and never answers: it only records what a client sends.</summary>
internal sealed class StalledServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly ConcurrentQueue<byte[]> _messages = new();
    private int _accepted;
    private int _closed;

    public StalledServer()
    {
        using (TcpListener probe = new(IPAddress.Loopback, 0))
        {
            probe.Start();
            this.Uri = new Uri($"ws://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/ws/");
            probe.Stop();
        }

        _listener.Prefixes.Add($"http://127.0.0.1:{this.Uri.Port}/ws/");
        _listener.Start();
        _ = this.AcceptAsync();
    }

    public Uri Uri { get; }

    /// <summary>Gets the number of messages received on every connection together.</summary>
    public int Received => _messages.Count;

    /// <summary>Gets the number of connections the server has accepted.</summary>
    public int Accepted => Volatile.Read(ref _accepted);

    /// <summary>Gets the number of accepted connections that have since ended.</summary>
    public int Closed => Volatile.Read(ref _closed);

    public void Dispose() => _listener.Close();

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                HttpListenerWebSocketContext socket = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
                _ = Interlocked.Increment(ref _accepted);
                _ = this.RecordAsync(socket.WebSocket);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Closed.
        }
    }

    private async Task RecordAsync(WebSocket socket)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        try
        {
            while (true)
            {
                WebSocketReceiveResult part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                await message.WriteAsync(buffer.AsMemory(0, part.Count)).ConfigureAwait(false);
                if (part.EndOfMessage)
                {
                    _messages.Enqueue(message.ToArray());
                    message.SetLength(0);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or HttpListenerException or ObjectDisposedException)
        {
            // The client went away.
        }
        finally
        {
            socket.Dispose();
            _ = Interlocked.Increment(ref _closed);
        }
    }
}
