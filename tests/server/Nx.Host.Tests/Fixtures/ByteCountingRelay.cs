// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Host.Tests.Fixtures;

/// <summary>
/// A loopback TCP relay that counts what the server sends: the bytes as they cross the wire. It can also stop taking
/// them, which the server sees as a device that does not read.
/// </summary>
internal sealed class ByteCountingRelay : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentBag<Task> _pumps = [];
    private readonly Task _accept;
    private readonly int _serverPort;
    private long _bytesFromServer;
    private volatile bool _stalled;

    public ByteCountingRelay(int serverPort)
    {
        _serverPort = serverPort;
        _listener.Start();
        this.Uri = new Uri($"ws://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/ws/");
        _accept = this.AcceptAsync();
    }

    public Uri Uri { get; }

    public long BytesFromServer => Interlocked.Read(ref _bytesFromServer);

    public void StopReadingFromServer() => _stalled = true;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Dispose();
        await _accept.ConfigureAwait(false);
        await Task.WhenAll(_pumps).ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                _pumps.Add(this.RelayAsync(client));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        {
            // The relay is stopping.
        }
    }

    private async Task RelayAsync(TcpClient client)
    {
        using TcpClient server = new();
        using (client)
        {
            try
            {
                await server.ConnectAsync(IPAddress.Loopback, _serverPort, _stop.Token).ConfigureAwait(false);
                Task up = this.PumpAsync(client.GetStream(), server.GetStream(), count: false);
                Task down = this.PumpAsync(server.GetStream(), client.GetStream(), count: true);

                // Either side closing ends the relayed connection.
                _ = await Task.WhenAny(up, down).ConfigureAwait(false);
                client.Close();
                server.Close();
                await Task.WhenAll(up, down).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
                // The relay is stopping.
            }
        }
    }

    private async Task PumpAsync(NetworkStream from, NetworkStream to, bool count)
    {
        byte[] buffer = new byte[65_536];
        try
        {
            int read;
            while ((read = await from.ReadAsync(buffer, _stop.Token).ConfigureAwait(false)) > 0)
            {
                if (count && _stalled)
                {
                    await Task.Delay(Timeout.Infinite, _stop.Token).ConfigureAwait(false);
                }

                if (count)
                {
                    _ = Interlocked.Add(ref _bytesFromServer, read);
                }

                await to.WriteAsync(buffer.AsMemory(0, read), _stop.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // A closed connection ends the pump.
        }
    }
}
