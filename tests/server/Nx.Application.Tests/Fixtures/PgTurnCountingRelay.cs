// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Application.Tests.Fixtures;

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
    private int _exchanges;
    private int _connectionsAccepted;
    private readonly Lock _traceGate = new();
    private readonly System.Text.StringBuilder _trace = new();

    internal PgTurnCountingRelay(string upstreamHost, int upstreamPort)
    {
        _upstreamHost = upstreamHost;
        _upstreamPort = upstreamPort;
    }

    internal int Port { get; private set; }

    internal int Turns => Volatile.Read(ref _turns);

    /// <summary>PostgreSQL Sync + Query messages seen client-to-server since <see cref="Reset"/>, independent of socket slicing.</summary>
    internal int Exchanges => Volatile.Read(ref _exchanges);

    /// <summary>Connections accepted since the relay started (not cleared by <see cref="Reset"/>).</summary>
    internal int ConnectionsAccepted => Volatile.Read(ref _connectionsAccepted);

    /// <summary>Per-message protocol tags since <see cref="Reset"/> (newest 256), plus the current <see cref="Turns"/>.</summary>
    internal string Trace
    {
        get
        {
            lock (_traceGate)
            {
                return $"turns={this.Turns} exchanges={this.Exchanges} tags={_trace}";
            }
        }
    }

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
        _ = Interlocked.Exchange(ref _exchanges, 0);
        lock (_traceGate)
        {
            _ = _trace.Clear();
        }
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
                _ = Interlocked.Increment(ref _connectionsAccepted);
                PgFrameCounter counter = new(this.OnMessage);
                _tasks.Add(Task.Run(() => this.PumpAsync(client, upstream, DirectionClientToServer, ct, counter), ct));
                _tasks.Add(Task.Run(() => this.PumpAsync(upstream, client, DirectionServerToClient, ct), ct));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Listener stopped.
        }
    }

    private void OnMessage(char tag)
    {
        if (tag is 'S' or 'Q')
        {
            _ = Interlocked.Increment(ref _exchanges);
        }

        lock (_traceGate)
        {
            _ = _trace.Append(tag);
            if (_trace.Length > PgFrameCounter.TraceCapacity)
            {
                _ = _trace.Remove(0, _trace.Length - PgFrameCounter.TraceCapacity);
            }
        }
    }

    private async Task PumpAsync(TcpClient source, TcpClient target, int direction, CancellationToken ct, PgFrameCounter? counter = null)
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

                counter?.Feed(buffer.AsSpan(0, read));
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
