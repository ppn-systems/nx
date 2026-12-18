// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Application.Tests;

/// <summary>
/// Test-local TCP relay in front of PostgreSQL that counts client-to-server "turns": a turn is a client write burst that follows
/// server output (or the start of the relay), i.e. one request/response exchange as seen on the wire.
/// </summary>
internal sealed class PgTurnCountingRelay : IAsyncDisposable
{
    private const int DirectionNone = 0;
    private const int DirectionClientToServer = 1;
    private const int DirectionServerToClient = 2;
    private const int BufferSize = 16 * 1024;

    private readonly string _upstreamHost;
    private readonly int _upstreamPort;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<int, (TcpClient Client, TcpClient Upstream)> _connections = new();
    private readonly ConcurrentBag<Task> _tasks = [];

    private TcpListener? _listener;
    private int _turns;
    private int _lastDirection = DirectionNone;
    private int _nextConnectionId;

    internal PgTurnCountingRelay(string upstreamHost, int upstreamPort)
    {
        _upstreamHost = upstreamHost;
        _upstreamPort = upstreamPort;
    }

    internal int Port { get; private set; }

    internal int Turns => Volatile.Read(ref _turns);

    internal void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        this.Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _tasks.Add(Task.Run(() => this.AcceptLoopAsync(_cts.Token), _cts.Token));
    }

    internal void Reset()
    {
        _ = Interlocked.Exchange(ref _turns, 0);
        Volatile.Write(ref _lastDirection, DirectionNone);
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        _listener?.Dispose();
        foreach (System.Collections.Generic.KeyValuePair<int, (TcpClient Client, TcpClient Upstream)> pair in _connections)
        {
            pair.Value.Client.Dispose();
            pair.Value.Upstream.Dispose();
        }

        try
        {
            await Task.WhenAll(_tasks).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or System.IO.IOException or SocketException or ObjectDisposedException)
        {
            // Pumps end with the sockets; nothing to report.
        }

        _cts.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                client.NoDelay = true;
                TcpClient upstream = new() { NoDelay = true };
                await upstream.ConnectAsync(_upstreamHost, _upstreamPort, ct).ConfigureAwait(false);
                int id = Interlocked.Increment(ref _nextConnectionId);
                _connections[id] = (client, upstream);
                _tasks.Add(Task.Run(() => this.PumpAsync(client, upstream, DirectionClientToServer, ct), ct));
                _tasks.Add(Task.Run(() => this.PumpAsync(upstream, client, DirectionServerToClient, ct), ct));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Listener stopped.
        }
    }

    private async Task PumpAsync(TcpClient source, TcpClient target, int direction, CancellationToken ct)
    {
        byte[] buffer = new byte[BufferSize];
        try
        {
            NetworkStream from = source.GetStream();
            NetworkStream to = target.GetStream();
            while (!ct.IsCancellationRequested)
            {
                int read = await from.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (direction == DirectionClientToServer)
                {
                    if (Interlocked.Exchange(ref _lastDirection, DirectionClientToServer) != DirectionClientToServer)
                    {
                        _ = Interlocked.Increment(ref _turns);
                    }
                }
                else
                {
                    Volatile.Write(ref _lastDirection, DirectionServerToClient);
                }

                await to.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or System.IO.IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Connection closed.
        }
        finally
        {
            source.Dispose();
            target.Dispose();
        }
    }
}
