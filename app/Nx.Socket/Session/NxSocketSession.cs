using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Codec.Pooling;
using Nalix.SDK.Options;
using Nalix.SDK.Transport;
using Nalix.SDK.Transport.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.C2S;
using Nx.Contracts.Common.S2C;
using Nx.Socket.Discovery;

namespace Nx.Socket.Session;

/// <summary>
/// Single-flight encrypted WebSocket transport wrapper around Nalix <see cref="WebSocketSession"/>
/// with mandatory X25519 key pinning (<c>AllowTofu = false</c>) and <see cref="WireHello"/> negotiation.
/// </summary>
public sealed class NxSocketSession : IAsyncDisposable
{
    private const int DefaultHelloTimeoutMs = 5_000;

    private readonly NxSocketOptions _options;
    private readonly WebSocketSession _session;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly string _host;
    private readonly ushort _port;
    private bool _isNegotiated;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="NxSocketSession"/> with strict server key pinning.</summary>
    /// <param name="options">Validated connection and key-pinning options.</param>
    public NxSocketSession(NxSocketOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.WebSocketUri);

        if (options.WebSocketUri.Scheme is not ("ws" or "wss"))
        {
            throw new ArgumentException("WebSocketUri must use ws:// or wss:// scheme.", nameof(options));
        }

        if (!ServerDiscoveryClient.IsValidHexKey32(options.ServerPublicKeyHex))
        {
            throw new ArgumentException("ServerPublicKeyHex must be a valid 64-character hex X25519 key.", nameof(options));
        }

        _options = options;
        _host = options.WebSocketUri.Host;
        _port = checked((ushort)(options.WebSocketUri.IsDefaultPort
            ? (options.WebSocketUri.Scheme == "wss" ? 443 : 80)
            : options.WebSocketUri.Port));

        TransportOptions transportOptions = new()
        {
            Address = _host,
            Port = _port,
            ServerPublicKey = options.ServerPublicKeyHex.Trim().ToLowerInvariant(),
            AllowTofu = false,
            PersistTofuKey = false,
            EncryptRequestsByDefault = true,
            KeepAliveIntervalMillis = 15_000,
            KeepAliveTimeoutMillis = 5_000,
            KeepAliveMissThreshold = 3,
            ResumeEnabled = true,
            ResumeFallbackToHandshake = true,
            TimeSyncEnabled = true,
        };

        WebSocketTransportOptions wsOptions = new()
        {
            Path = NormalizePath(options.WebSocketUri.AbsolutePath),
            UseTls = string.Equals(options.WebSocketUri.Scheme, "wss", StringComparison.OrdinalIgnoreCase),
        };

        _session = new WebSocketSession(transportOptions, wsOptions);
    }

    /// <summary>Gets a value indicating whether the underlying WebSocket is connected.</summary>
    public bool IsConnected => _session.IsConnected;

    /// <summary>Gets a value indicating whether <see cref="WireHello"/> succeeded on this session.</summary>
    public bool IsNegotiated => _isNegotiated && _session.IsConnected;

    /// <summary>
    /// Connects over WebSocket, completes the pinned X25519 handshake, and negotiates <see cref="WireHello"/>.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The <see cref="WireHello"/> negotiation outcome.</returns>
    public async Task<WireHelloOutcome> ConnectAndNegotiateAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _isNegotiated = false;

            _ = await _session.ConnectWithResumeAsync(_host, _port, ct).ConfigureAwait(false);

            using PacketScope<WireHello> lease = PacketFactory<WireHello>.Acquire();
            WireHello hello = lease.Value;
            hello.ProtocolVersion = _options.ProtocolVersionOverride ?? WireProtocol.Version;
            hello.Platform = _options.Platform;
            hello.Build = _options.Build ?? string.Empty;

            RequestOptions reqOptions = RequestOptions.Default
                .WithTimeout(DefaultHelloTimeoutMs)
                .WithEncrypt(true);

            using WireHelloReply reply = await _session
                .RequestAsync<WireHelloReply>(hello, reqOptions, predicate: null, ct)
                .ConfigureAwait(false);

            if (reply.Status == WireHelloStatus.Ok)
            {
                _isNegotiated = true;
                return new WireHelloOutcome(reply.Status, reply.RequiredVersion);
            }

            await this.DisconnectCoreAsync().ConfigureAwait(false);
            return new WireHelloOutcome(reply.Status, reply.RequiredVersion);
        }
        finally
        {
            _ = _connectGate.Release();
        }
    }

    /// <summary>
    /// Sends a typed request packet and awaits its correlated response.
    /// </summary>
    /// <typeparam name="TResponse">Expected response packet type.</typeparam>
    /// <param name="request">Outbound request packet.</param>
    /// <param name="timeoutMs">Request timeout in milliseconds.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The correlated response packet (caller must dispose).</returns>
    public ValueTask<TResponse> RequestAsync<TResponse>(
        IPacket request,
        int timeoutMs = 10_000,
        CancellationToken ct = default)
        where TResponse : class, IPacket, IPacketStaticOpcode
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);

        RequestOptions reqOptions = RequestOptions.Default
            .WithTimeout(timeoutMs)
            .WithEncrypt(true);

        return _session.RequestAsync<TResponse>(request, reqOptions, predicate: null, ct);
    }

    /// <summary>
    /// Subscribes to unsolicited server push packets of type <typeparamref name="TPacket"/>.
    /// </summary>
    /// <typeparam name="TPacket">Push packet type.</typeparam>
    /// <param name="callback">Callback invoked while the packet is leased.</param>
    /// <returns>Subscription handle that must be disposed.</returns>
    public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
        where TPacket : class, IPacket, IPacketStaticOpcode
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        return _session.On(callback);
    }

    /// <summary>Gracefully disconnects the underlying WebSocket transport.</summary>
    public async Task DisconnectAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _connectGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await this.DisconnectCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _ = _connectGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _isNegotiated = false;

        try
        {
            await this.DisconnectCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Ignore teardown errors during disposal.
        }

        await _session.DisposeAsync().ConfigureAwait(false);
        _connectGate.Dispose();
    }

    private async Task DisconnectCoreAsync()
    {
        _isNegotiated = false;
        if (_session.IsConnected)
        {
            await _session.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private static string NormalizePath(string path)
    {
        string trimmed = string.IsNullOrWhiteSpace(path) ? "/ws/" : path.Trim();
        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        if (!trimmed.EndsWith('/'))
        {
            trimmed += "/";
        }

        return trimmed;
    }
}
