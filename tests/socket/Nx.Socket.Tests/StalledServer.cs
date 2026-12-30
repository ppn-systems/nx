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

/// <summary>A server that accepts the WebSocket and never answers: it records what a client sends, and may then close.</summary>
internal sealed class StalledServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly bool _closeOnFirstMessage;
    private readonly ConcurrentQueue<byte[]> _messages = new();
    private int _accepted;
    private int _closed;
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<int> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="holdUpgrade">True to leave every upgrade unanswered until <see cref="Accept"/> or <see cref="Refuse"/>.</param>
    /// <param name="closeOnFirstMessage">True to close a connection once its first message has arrived.</param>
    public StalledServer(bool holdUpgrade = false, bool closeOnFirstMessage = false)
    {
        _closeOnFirstMessage = closeOnFirstMessage;
        if (!holdUpgrade)
        {
            this.Accept();
        }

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

    /// <summary>Gets a task that completes when the first upgrade request has arrived.</summary>
    public Task Asked => _asked.Task;

    public void Accept() => _ = _answer.TrySetResult(101);

    public void Refuse(int status) => _ = _answer.TrySetResult(status);

    public void Dispose()
    {
        try
        {
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
            // HttpListener writes to a connection it closes, and fails when the connection is closing itself just then.
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                HttpListenerContext context = await _listener.GetContextAsync().ConfigureAwait(false);
                _ = _asked.TrySetResult();
                int status = await _answer.Task.ConfigureAwait(false);
                if (status != 101)
                {
                    context.Response.StatusCode = status;
                    context.Response.Close();
                    continue;
                }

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
                    if (_closeOnFirstMessage)
                    {
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, statusDescription: null, CancellationToken.None).ConfigureAwait(false);
                    }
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
