// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
using Nx.Socket.Discovery;
using Nx.Socket.Identity;

namespace Nx.Socket.Session;

/// <summary>
/// Single-flight encrypted WebSocket transport wrapper around Nalix <see cref="WebSocketSession"/>
/// with mandatory X25519 key pinning (<c>AllowTofu = false</c>) and <see cref="WireHello"/> negotiation.
/// </summary>
public sealed partial class NxSocketSession : IAsyncDisposable
{
    private const int DefaultHelloTimeoutMs = 5_000;
    private const int DefaultAuthTimeoutMs = 10_000;

    private readonly NxSocketOptions _options;
    private readonly WebSocketSession _session;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly string _host;
    private readonly ushort _port;
    private bool _isNegotiated;
    private bool _isAuthenticated;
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

    /// <summary>Gets a value indicating whether an authenticated member session is active on this connection.</summary>
    public bool IsAuthenticated => _isAuthenticated && this.IsNegotiated;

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
            _isAuthenticated = false;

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

    /// <summary>Mints a single-use server OIDC nonce bound to this connection.</summary>
    public async Task<BeginSignInOutcome> BeginOidcSignInAsync(
        OidcProvider provider,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<BeginOidcSignIn> lease = PacketFactory<BeginOidcSignIn>.Acquire();
        lease.Value.Provider = provider;

        using BeginOidcSignInReply reply = await this
            .RequestAsync<BeginOidcSignInReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return new BeginSignInOutcome(reply.Status, reply.Failure, reply.Nonce, reply.ExpiresAtUnixMs);
    }

    /// <summary>Completes OIDC sign-in on this negotiated connection and marks it authenticated on success.</summary>
    public async Task<CompleteSignInOutcome> CompleteOidcSignInAsync(
        OidcProvider provider,
        string idToken,
        string authorizationCode,
        string codeVerifier,
        string redirectUri,
        Guid deviceId,
        string deviceName,
        string organizationSlugHint = "",
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<CompleteOidcSignIn> lease = PacketFactory<CompleteOidcSignIn>.Acquire();
        CompleteOidcSignIn packet = lease.Value;
        packet.Provider = provider;
        packet.IdToken = idToken ?? string.Empty;
        packet.AuthorizationCode = authorizationCode ?? string.Empty;
        packet.CodeVerifier = codeVerifier ?? string.Empty;
        packet.RedirectUri = redirectUri ?? string.Empty;
        packet.DeviceId = deviceId;
        packet.DeviceName = deviceName ?? string.Empty;
        packet.OrganizationSlugHint = organizationSlugHint ?? string.Empty;

        using CompleteOidcSignInReply reply = await this
            .RequestAsync<CompleteOidcSignInReply>(packet, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        return new CompleteSignInOutcome(
            reply.Status,
            reply.Failure,
            reply.SessionToken,
            reply.OrganizationId,
            reply.MemberId,
            reply.DeviceSessionId,
            reply.DisplayName,
            reply.Role,
            reply.Capabilities,
            reply.HomeNodeWebSocketUrl);
    }

    /// <summary>Authenticates and rotates an existing <c>nxs_</c> device session token after <see cref="WireHello"/>.</summary>
    public async Task<SessionAuthOutcome> AuthenticateSessionAsync(
        string sessionToken,
        Guid deviceId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<AuthenticateSession> lease = PacketFactory<AuthenticateSession>.Acquire();
        lease.Value.SessionToken = sessionToken ?? string.Empty;
        lease.Value.DeviceId = deviceId;

        using AuthenticateSessionReply reply = await this
            .RequestAsync<AuthenticateSessionReply>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = true;
        }

        return new SessionAuthOutcome(
            reply.Status,
            reply.Failure,
            reply.RotatedSessionToken,
            reply.OrganizationId,
            reply.MemberId,
            reply.DeviceSessionId,
            reply.DisplayName,
            reply.Role,
            reply.Capabilities);
    }

    /// <summary>Signs out the current device session or all active sessions for the authenticated member.</summary>
    public async Task<OpStatus> SignOutAsync(bool allDevices = false, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<SignOutSession> lease = PacketFactory<SignOutSession>.Acquire();
        lease.Value.AllDevices = allDevices;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        if (reply.Status == OpStatus.Ok)
        {
            _isAuthenticated = false;
        }

        return reply.Status;
    }

    /// <summary>Revokes a specific device session (caller's own or, for admins, another member's).</summary>
    public async Task<OpStatus> RevokeDeviceSessionAsync(
        Guid targetMemberId,
        Guid targetDeviceSessionId,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using PacketScope<RevokeDeviceSession> lease = PacketFactory<RevokeDeviceSession>.Acquire();
        lease.Value.TargetMemberId = targetMemberId;
        lease.Value.TargetDeviceSessionId = targetDeviceSessionId;

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, DefaultAuthTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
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
}
