// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Primitives;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.SDK.Options;
using Nalix.SDK.Transport;
using Nalix.SDK.Transport.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.C2S;
using Nx.Contracts.Common.S2C;
using Nx.Socket.Abstractions;

namespace Nx.Socket.Session;

/// <summary>
/// Single-flight encrypted WebSocket transport wrapper around Nalix <see cref="WebSocketSession"/>
/// with strict X25519 key pinning (<c>AllowTofu = false</c>) or temporary SSH-style TOFU probing,
/// plus <see cref="WireHello"/> negotiation.
/// </summary>
public sealed partial class SocketSession : ISocketSession
{
    private const int DefaultHelloTimeoutMs = 5_000;
    private const int DefaultRequestTimeoutMs = 10_000;
    private const int SignOutTimeoutMs = 3_000;

    private readonly SocketSessionOptions _options;
    private readonly WebSocketSession _session;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly string _host;
    private readonly ushort _port;
    private bool _isNegotiated;
    private bool _isAuthenticated;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="SocketSession"/>.</summary>
    /// <param name="options">Connection and key-pinning/probe options.</param>
    public SocketSession(SocketSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.WebSocketUri);

        if (options.WebSocketUri.Scheme is not ("ws" or "wss"))
        {
            throw new ArgumentException("WebSocketUri must use ws:// or wss:// scheme.", nameof(options));
        }

        bool hasPinnedKey = IsValidPublicKeyHex(options.ServerPublicKeyHex);
        if (!hasPinnedKey && !options.AllowTofuProbe)
        {
            throw new ArgumentException(
                "ServerPublicKeyHex must be a valid 64-character hex X25519 key unless AllowTofuProbe is enabled.",
                nameof(options));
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
            ServerPublicKey = hasPinnedKey ? options.ServerPublicKeyHex!.Trim().ToLowerInvariant() : string.Empty,
            AllowTofu = !hasPinnedKey && options.AllowTofuProbe,
            PersistTofuKey = false,
            TofuKeyPersister = null,
            EncryptRequestsByDefault = true,
            KeepAliveIntervalMillis = 15_000,
            KeepAliveTimeoutMillis = 5_000,
            KeepAliveMissThreshold = 3,
            ResumeEnabled = !options.AllowTofuProbe,
            ResumeFallbackToHandshake = true,
            TimeSyncEnabled = true,
            AutoReconnectEnabled = false,
        };

        WebSocketTransportOptions wsOptions = new()
        {
            Path = NormalizePath(options.WebSocketUri.AbsolutePath),
            UseTls = string.Equals(options.WebSocketUri.Scheme, "wss", StringComparison.OrdinalIgnoreCase),
        };

        _session = new WebSocketSession(transportOptions, wsOptions);
    }

    /// <summary>Gets a value indicating whether <see cref="WireHello"/> succeeded on this session.</summary>
    public bool IsNegotiated => _isNegotiated && _session.IsConnected;

    /// <summary>Gets a value indicating whether an authenticated member session is active on this connection.</summary>
    public bool IsAuthenticated => _isAuthenticated && this.IsNegotiated;

    /// <summary>Gets the server's X25519 public key (64 hex chars) observed or pinned on this session.</summary>
    public string NegotiatedServerPublicKeyHex
        => string.IsNullOrWhiteSpace(_session.Options.ServerPublicKey)
            ? string.Empty
            : _session.Options.ServerPublicKey.Trim().ToLowerInvariant();

    /// <summary>
    /// Connects over WebSocket, completes the X25519 handshake, and negotiates <see cref="WireHello"/>.
    /// </summary>
    public async Task<WireHelloOutcome> ConnectAndNegotiateAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _isNegotiated = false;
            _isAuthenticated = false;

            if (_options.AllowTofuProbe)
            {
                await _session.ConnectAsync(_host, _port, ct).ConfigureAwait(false);
                await _session.HandshakeAsync(ct).ConfigureAwait(false);
            }
            else
            {
                _ = await _session.ConnectWithResumeAsync(_host, _port, ct).ConfigureAwait(false);
            }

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

    /// <summary>Sends a typed request packet and awaits its correlated response.</summary>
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

    /// <summary>Subscribes to unsolicited server push packets of type <typeparamref name="TPacket"/>.</summary>
    public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
        where TPacket : class, IPacket, IPacketStaticOpcode
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        return _session.On(callback);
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
        _isAuthenticated = false;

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

    private async Task<OpStatus> SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
        Action<TRequest> populate,
        CancellationToken ct)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    private async Task<TResult> RequestPooledAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
        TResult>(
        Action<TRequest> populate,
        Func<TReply, TResult> map,
        CancellationToken ct)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using TReply reply = await this
            .RequestAsync<TReply>(lease.Value, DefaultRequestTimeoutMs, ct)
            .ConfigureAwait(false);

        return map(reply);
    }

    /// <summary>Test hook: closes the transport without disposing the session.</summary>
    internal Task DropConnectionAsync() => this.DisconnectCoreAsync();

    private async Task DisconnectCoreAsync()
    {
        _isNegotiated = false;
        _isAuthenticated = false;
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

    internal static bool IsValidPublicKeyHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        try
        {
            Bytes32 parsed = Bytes32.Parse(hex.Trim());
            return !parsed.IsZero;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
