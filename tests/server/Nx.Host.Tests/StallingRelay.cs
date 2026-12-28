// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Host.Tests;

/// <summary>
/// A man in the middle of one host: it relays the first connection until <see cref="Hold"/>, and after that, and on
/// every later connection, records what the client sends and passes nothing on.
/// </summary>
internal sealed class StallingRelay : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Uri _upstream;
    private readonly Lock _lock = new();
    private readonly List<int> _held = [];
    private WebSocket? _first;
    private volatile bool _holding;

    public StallingRelay(Uri upstream)
    {
        _upstream = upstream;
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

    /// <summary>Gets how many messages each connection sent that were not passed on, in the order they connected.</summary>
    public int[] Held
    {
        get
        {
            lock (_lock)
            {
                return [.. _held];
            }
        }
    }

    public void Hold() => _holding = true;

    public Task DropFirstAsync() => _first!.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, statusDescription: null, CancellationToken.None);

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
                HttpListenerWebSocketContext socket = await context.AcceptWebSocketAsync(subProtocol: null).ConfigureAwait(false);
                int connection;
                lock (_lock)
                {
                    connection = _held.Count;
                    _held.Add(0);
                }

                _ = this.ServeAsync(socket.WebSocket, connection);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // Closed.
        }
    }

    private async Task ServeAsync(WebSocket client, int connection)
    {
        using ClientWebSocket server = new();
        try
        {
            if (connection == 0)
            {
                _first = client;
                await server.ConnectAsync(_upstream, CancellationToken.None).ConfigureAwait(false);
                _ = PumpAsync(server, client, _ => false);
            }

            await PumpAsync(client, server, message => this.Keep(connection)).ConfigureAwait(false);
        }
        finally
        {
            client.Dispose();
        }
    }

    private bool Keep(int connection)
    {
        if (connection == 0 && !_holding)
        {
            return false;
        }

        lock (_lock)
        {
            _held[connection]++;
        }

        return true;
    }

    private static async Task PumpAsync(WebSocket from, WebSocket to, Func<int, bool> keep)
    {
        byte[] buffer = new byte[64 * 1024];
        using MemoryStream message = new();
        try
        {
            while (true)
            {
                WebSocketReceiveResult part = await from.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                if (part.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                await message.WriteAsync(buffer.AsMemory(0, part.Count)).ConfigureAwait(false);
                if (!part.EndOfMessage)
                {
                    continue;
                }

                if (!keep((int)message.Length))
                {
                    await to.SendAsync(message.ToArray(), part.MessageType, endOfMessage: true, CancellationToken.None).ConfigureAwait(false);
                }

                message.SetLength(0);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or HttpListenerException or ObjectDisposedException or InvalidOperationException)
        {
            // One side went away.
        }
    }
}
