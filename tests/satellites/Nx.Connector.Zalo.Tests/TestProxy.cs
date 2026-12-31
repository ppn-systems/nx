// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Connector.Zalo.Tests;

/// <summary>
/// A real HTTP or SOCKS5 proxy on loopback that also plays the provider behind it: whatever it is asked to reach, it
/// answers itself. So a request that arrives here went through the proxy, and one to a <c>.invalid</c> name cannot
/// arrive any other way.
/// </summary>
internal sealed class TestProxy : IAsyncDisposable
{
    private int _disposed;
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<string> _requests = new();
    private readonly ConcurrentQueue<Task> _serving = new();
    private readonly bool _socks;
    private readonly string? _userName;
    private readonly string? _password;
    private readonly Task _accepting;

    private TestProxy(bool socks, string? userName, string? password)
    {
        _socks = socks;
        _userName = userName;
        _password = password;
        _listener.Start();
        _accepting = this.AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Tunnel targets (<c>CONNECT host:port</c>) and request lines, in order.</summary>
    public IReadOnlyCollection<string> Requests => _requests;

    /// <summary>The status of a tunnel request: an HTTP status, or for SOCKS5 a reply code where 200 means success.</summary>
    public int TunnelStatus { get; set; } = 200;

    /// <summary>One task for each accepted connection.</summary>
    public IReadOnlyCollection<Task> Connections => _serving;

    /// <summary>Awaited when the proxy is done with a connection, so that a test can hold that connection's task open.</summary>
    public Func<Task>? Closing { get; set; }

    public static TestProxy Start(bool socks, string? userName = null, string? password = null) => new(socks, userName, password);

    public async ValueTask DisposeAsync()
    {
        // A test may stop the proxy early and let "await using" stop it again.
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        _listener.Stop();
        await _accepting.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Nothing is added once the accept loop has ended. Every connection reads _stop, so it must end first.
        await Task.WhenAll(_serving).ConfigureAwait(false);
        _listener.Dispose();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            _serving.Enqueue(this.ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                if (_socks)
                {
                    await this.ServeSocksAsync(stream).ConfigureAwait(false);
                }
                else
                {
                    await this.ServeHttpProxyAsync(stream).ConfigureAwait(false);
                }

                // Closing at once can reset the connection before the client has read the answer, so the proxy ends
                // its own side and reads until the client ends the other.
                client.Client.Shutdown(SocketShutdown.Send);
                byte[] rest = new byte[256];
                while (await stream.ReadAsync(rest, _stop.Token).ConfigureAwait(false) > 0)
                {
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or EndOfStreamException)
            {
                // The other side went away.
            }

            if (this.Closing is { } closing)
            {
                await closing().ConfigureAwait(false);
            }
        }
    }

    private async Task ServeHttpProxyAsync(NetworkStream stream)
    {
        while (await this.ReadHeadAsync(stream).ConfigureAwait(false) is { } head)
        {
            string[] line = head[..head.IndexOf('\r', StringComparison.Ordinal)].Split(' ');
            bool authorized = _userName is null
                || head.Contains("Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(_userName + ":" + _password)), StringComparison.OrdinalIgnoreCase);
            if (!authorized)
            {
                await this.WriteAsync(stream, "HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm=\"test\"\r\nContent-Length: 0\r\n\r\n").ConfigureAwait(false);
                continue;
            }

            if (line[0] != "CONNECT")
            {
                _requests.Enqueue(line[0] + " " + line[1]);
                await this.WriteOkAsync(stream).ConfigureAwait(false);
                return;
            }

            _requests.Enqueue("CONNECT " + line[1]);
            await this.WriteAsync(stream, $"HTTP/1.1 {this.TunnelStatus} Answer\r\nContent-Length: 0\r\n\r\n").ConfigureAwait(false);
            if (this.TunnelStatus == 200)
            {
                await this.ServeProviderAsync(stream).ConfigureAwait(false);
            }

            return;
        }
    }

    private async Task ServeSocksAsync(NetworkStream stream)
    {
        byte[] two = new byte[2];
        await stream.ReadExactlyAsync(two, _stop.Token).ConfigureAwait(false);
        byte[] methods = new byte[two[1]];
        await stream.ReadExactlyAsync(methods, _stop.Token).ConfigureAwait(false);
        byte wanted = _userName is null ? (byte)0 : (byte)2;
        if (Array.IndexOf(methods, wanted) < 0)
        {
            await stream.WriteAsync(new byte[] { 5, 0xFF }, _stop.Token).ConfigureAwait(false);
            return;
        }

        await stream.WriteAsync(new byte[] { 5, wanted }, _stop.Token).ConfigureAwait(false);
        if (_userName is not null)
        {
            await stream.ReadExactlyAsync(two, _stop.Token).ConfigureAwait(false);
            string user = await this.ReadStringAsync(stream, two[1]).ConfigureAwait(false);
            await stream.ReadExactlyAsync(two.AsMemory(0, 1), _stop.Token).ConfigureAwait(false);
            string password = await this.ReadStringAsync(stream, two[0]).ConfigureAwait(false);
            bool right = user == _userName && password == _password;
            await stream.WriteAsync(new byte[] { 1, right ? (byte)0 : (byte)1 }, _stop.Token).ConfigureAwait(false);
            if (!right)
            {
                return;
            }
        }

        byte[] request = new byte[4];
        await stream.ReadExactlyAsync(request, _stop.Token).ConfigureAwait(false);
        string host;
        if (request[3] == 3)
        {
            await stream.ReadExactlyAsync(two.AsMemory(0, 1), _stop.Token).ConfigureAwait(false);
            host = await this.ReadStringAsync(stream, two[0]).ConfigureAwait(false);
        }
        else
        {
            byte[] address = new byte[request[3] == 4 ? 16 : 4];
            await stream.ReadExactlyAsync(address, _stop.Token).ConfigureAwait(false);
            host = new IPAddress(address).ToString();
        }

        await stream.ReadExactlyAsync(two, _stop.Token).ConfigureAwait(false);
        _requests.Enqueue($"CONNECT {host}:{BinaryPrimitives.ReadUInt16BigEndian(two)}");
        byte code = this.TunnelStatus == 200 ? (byte)0 : (byte)4;
        await stream.WriteAsync(new byte[] { 5, code, 0, 1, 0, 0, 0, 0, 0, 0 }, _stop.Token).ConfigureAwait(false);
        if (code == 0)
        {
            await this.ServeProviderAsync(stream).ConfigureAwait(false);
        }
    }

    private async Task ServeProviderAsync(NetworkStream stream)
    {
        if (await this.ReadHeadAsync(stream).ConfigureAwait(false) is { } head)
        {
            string[] line = head[..head.IndexOf('\r', StringComparison.Ordinal)].Split(' ');
            _requests.Enqueue(line[0] + " " + line[1]);
            await this.WriteOkAsync(stream).ConfigureAwait(false);
        }
    }

    private async Task<string?> ReadHeadAsync(NetworkStream stream)
    {
        StringBuilder head = new();
        byte[] one = new byte[1];
        while (head.Length < 16_384)
        {
            if (await stream.ReadAsync(one, _stop.Token).ConfigureAwait(false) == 0)
            {
                return null;
            }

            // A TLS hello is not a request line: the tunnel was what was to be seen.
            if (head.Length == 0 && one[0] == 0x16)
            {
                return null;
            }

            _ = head.Append((char)one[0]);
            if (one[0] == '\n' && head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                return head.ToString();
            }
        }

        return null;
    }

    private async Task<string> ReadStringAsync(NetworkStream stream, int length)
    {
        byte[] bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, _stop.Token).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private Task WriteOkAsync(NetworkStream stream)
        => this.WriteAsync(stream, "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");

    private async Task WriteAsync(NetworkStream stream, string text)
        => await stream.WriteAsync(Encoding.ASCII.GetBytes(text), _stop.Token).ConfigureAwait(false);
}
