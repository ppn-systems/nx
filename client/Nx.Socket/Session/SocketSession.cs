// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Primitives;
using Nalix.Codec.DataFrames;
using Nalix.Codec.Pooling;
using Nalix.SDK.Options;
using Nalix.SDK.Transport;
using Nalix.SDK.Transport.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Socket.Abstractions;

namespace Nx.Socket.Session;

/// <summary>
/// Single-flight encrypted WebSocket transport wrapper around Nalix <see cref="WebSocketSession"/>
/// with strict X25519 key pinning (<c>AllowTofu = false</c>) or temporary SSH-style TOFU probing,
/// plus <see cref="WireHello"/> negotiation.
/// </summary>
public sealed partial class SocketSession : ISocketSession, IRateLimitSignal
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
                .WithEncrypt(true)
                .WithFailOnDirective();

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

    /// <inheritdoc />
    public event Action? RateLimitRejected;

    /// <summary>Sends a typed request packet and awaits its correlated response (fail-fast, never retried).</summary>
    public ValueTask<TResponse> RequestAsync<TResponse>(
        IPacket request,
        int timeoutMs = 10_000,
        CancellationToken ct = default)
        where TResponse : class, IPacket, IPacketStaticOpcode
        => this.SendAsync<TResponse>(request, timeoutMs, RequestRetryMode.None, ct);

    /// <summary>Sends an idempotent request; the SDK retries rate-limit rejections within a bounded budget.</summary>
    internal ValueTask<TResponse> RequestIdempotentAsync<TResponse>(
        IPacket request,
        int timeoutMs,
        CancellationToken ct)
        where TResponse : class, IPacket, IPacketStaticOpcode
        => this.SendAsync<TResponse>(request, timeoutMs, RequestRetryMode.Idempotent, ct);

    /// <summary>Builds the standard Nalix request options for a call.</summary>
    internal static RequestOptions BuildRequestOptions(int timeoutMs, RequestRetryMode retry)
    {
        RequestOptions options = RequestOptions.Default
            .WithTimeout(timeoutMs)
            .WithEncrypt(true)
            .WithFailOnDirective();

        if (retry == RequestRetryMode.Idempotent)
        {
            // 2 retries (3 attempts) cover one typical rate-limit window without stacking user-visible latency.
            // RetryAfter is capped at 5 s (SDK default 30 s) so the UI never parks on a hostile or misconfigured hint.
            // DeadlineMs bounds the total including the 10 s per-attempt timeout (at most two timed-out attempts),
            // because WithRetry also retries timeouts, which is only safe for idempotent calls.
            options = options
                .WithRetryOnRejection()
                .WithRetry(2)
                .WithRetryDelay(300)
                .WithDeadline(20_000);
            options = options with { MaxRetryAfterMs = 5_000 };
        }

        return options;
    }

    private async ValueTask<TResponse> SendAsync<TResponse>(
        IPacket request,
        int timeoutMs,
        RequestRetryMode retry,
        CancellationToken ct)
        where TResponse : class, IPacket, IPacketStaticOpcode
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(request);

        RequestOptions reqOptions = BuildRequestOptions(timeoutMs, retry);
        _options.RequestOptionsObserver?.Invoke(reqOptions);

        try
        {
            return await _session
                .RequestAsync<TResponse>(request, reqOptions, predicate: null, ct)
                .ConfigureAwait(false);
        }
        catch (RequestRejectedException ex) when (ex.Reason == ProtocolReason.RATE_LIMITED)
        {
            this.RateLimitRejected?.Invoke();
            throw;
        }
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
        CancellationToken ct,
        int timeoutMs = DefaultRequestTimeoutMs)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, timeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    private async Task<TResult> RequestPooledAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
        TResult>(
        Action<TRequest> populate,
        Func<TReply, TResult> map,
        CancellationToken ct,
        RequestRetryMode retry = RequestRetryMode.None)
        where TRequest : PacketBase<TRequest>, IPacketStaticOpcode, new()
        where TReply : class, IPacket, IPacketStaticOpcode, IDisposable
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using TReply reply = await this
            .SendAsync<TReply>(lease.Value, DefaultRequestTimeoutMs, retry, ct)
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

/// <summary>Retry policy applied to a request by <see cref="SocketSession"/>.</summary>
internal enum RequestRetryMode
{
    /// <summary>Fail fast on rejection; never retry.</summary>
    None,

    /// <summary>Idempotent call: SDK retries retryable rejections within a bounded budget.</summary>
    Idempotent,
}
