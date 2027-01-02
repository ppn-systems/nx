// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Exceptions;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Primitives;
using Nalix.Codec.Pooling;
using Nalix.SDK.Options;
using Nalix.SDK.Transport;
using Nalix.SDK.Transport.Extensions;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Common.Wire.C2S;
using Nx.Contracts.Common.Wire.S2C;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Contracts.Identity.Sessions.S2C;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Administration;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Oversee;
using Nx.Socket.Chat.Polls;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Organizations;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Socket.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Operations;
using Nx.Socket.Omnichannel.Routing;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.Socket.Trust;

namespace Nx.Socket.Connection;

/// <summary>
/// Single-flight encrypted WebSocket transport wrapper around Nalix <see cref="WebSocketSession"/>
/// with strict X25519 key pinning (<c>AllowTofu = false</c>) or temporary SSH-style TOFU probing,
/// plus <see cref="WireHello"/> negotiation.
/// </summary>
public sealed class SocketSession : ISocketSession, ISocketRequestChannel
{
    private const int DefaultHelloTimeoutMs = 5_000;

    /// <summary>
    /// Largest server message that a session with a pinned key accepts; Nalix's default of 1 MiB ends the connection on a
    /// large list, again after every sign-in. Derived from the largest list with a row cap, the administrative member list:
    /// 5,000 members (<c>MemberAdminService</c>) of at most about 2,010 bytes each (an address may hold non-ASCII characters)
    /// is about 9.6 MiB. A session that probes an unknown server keeps the default, because nothing vouches for it yet.
    /// </summary>
    private const int PinnedMaxInboundMessageBytes = 10 * 1024 * 1024;

    private readonly SocketSessionOptions _options;
    private readonly TransportOptions _transportOptions;
    private readonly WebSocketTransportOptions _webSocketOptions;
    private readonly Lock _subscriptionsLock = new();
    private readonly List<Subscription> _subscriptions = [];

    // One Nalix session per connect. A request only ever goes to the one whose hello succeeded, and a retry stays on
    // it: that one is never connected again, so nothing of the app can follow onto a server still to be proved.
    private WebSocketSession _session;
    private volatile WebSocketSession? _negotiated;
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "A connect may still be on its way to it; it never allocates a wait handle here.")]
    private readonly SemaphoreSlim _connectGate = new(1, 1);

    // Cancelled once, by dispose. Neither this nor the gate is disposed: a connect may still be on its way to them.
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "A connect may still link to it; it has no timer and no wait handle.")]
    private readonly CancellationTokenSource _closing = new();
    private readonly string _host;
    private readonly ushort _port;
    private bool _isAuthenticated;

    // Who is signed in on which connection, for the pure reads that wait for the next one.
    private readonly SignInTracker _signIns = new();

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
            // Every connect has a new Nalix session, so there is never anything to resume. Nalix's default is on.
            ResumeEnabled = false,
            TimeSyncEnabled = true,
            AutoReconnectEnabled = false,
        };

        WebSocketTransportOptions wsOptions = new()
        {
            Path = NormalizePath(options.WebSocketUri.AbsolutePath),
            UseTls = string.Equals(options.WebSocketUri.Scheme, "wss", StringComparison.OrdinalIgnoreCase),
        };

        if (hasPinnedKey)
        {
            wsOptions.MaxMessageSize = PinnedMaxInboundMessageBytes;
        }

        _transportOptions = transportOptions;
        _webSocketOptions = wsOptions;
        _session = new WebSocketSession(transportOptions, wsOptions);

        this.Messages = new ChatMessageSocketClient(this);
        this.Polls = new PollSocketClient(this);
        this.Rooms = new RoomSocketClient(this);
        this.Contacts = new ContactSocketClient(this);
        this.Labels = new ConversationLabelSocketClient(this);
        this.Oversee = new OverseeSocketClient(this);
        this.RoomAdministration = new RoomAdministrationSocketClient(this);
        this.DeviceSessions = new DeviceSessionSocketClient(this);
        this.Members = new MemberSocketClient(this);
        this.Roles = new RoleSocketClient(this);
        this.Compliance = new ComplianceSocketClient(this);
        this.Units = new OrganizationUnitSocketClient(this);
        this.Settings = new OrganizationSettingsSocketClient(this);
        this.StaffRecords = new StaffRecordSocketClient(this);
        this.Announcements = new AnnouncementSocketClient(this);
        this.ChannelAccounts = new ChannelAccountSocketClient(this);
        this.ChannelOperations = new ChannelOperationSocketClient(this);
        this.Conversations = new ConversationSocketClient(this);
        this.ChannelMessages = new ChannelMessageSocketClient(this);
        this.ChannelContacts = new ChannelContactSocketClient(this);
        this.ChannelFriends = new ChannelFriendSocketClient(this);
        this.GroupParticipants = new GroupParticipantSocketClient(this);
        this.Tags = new TagSocketClient(this);
        this.Deals = new DealSocketClient(this);
        this.FollowUps = new FollowUpSocketClient(this);
        this.Customers = new CustomerSocketClient(this);
        this.CustomerBook = new CustomerBookSocketClient(this);
        this.QuickReplies = new QuickReplySocketClient(this);
        this.Routing = new RoutingSocketClient(this);
        this.CareReports = new CareReportSocketClient(this);
        this.Storage = new StorageSocketClient(this);
        this.Library = new FileLibrarySocketClient(this);
        this.PushDevices = new PushDeviceSocketClient(this);

        // A session the server ended sends nothing again.
        _ = this.Subscribe<SessionRevokedEvent>(_ => _signIns.EndWaits());
    }

    /// <inheritdoc />
    public IChatMessageSocketClient Messages { get; }

    /// <inheritdoc />
    public IPollSocketClient Polls { get; }

    /// <inheritdoc />
    public IRoomSocketClient Rooms { get; }

    /// <inheritdoc />
    public IContactSocketClient Contacts { get; }

    /// <inheritdoc />
    public IConversationLabelSocketClient Labels { get; }

    /// <inheritdoc />
    public IOverseeSocketClient Oversee { get; }

    /// <inheritdoc />
    public IRoomAdministrationSocketClient RoomAdministration { get; }

    /// <inheritdoc />
    public IDeviceSessionSocketClient DeviceSessions { get; }

    /// <inheritdoc />
    public IMemberSocketClient Members { get; }

    /// <inheritdoc />
    public IRoleSocketClient Roles { get; }

    /// <inheritdoc />
    public IComplianceSocketClient Compliance { get; }

    /// <inheritdoc />
    public IOrganizationUnitSocketClient Units { get; }

    /// <inheritdoc />
    public IOrganizationSettingsSocketClient Settings { get; }

    /// <inheritdoc />
    public IStaffRecordSocketClient StaffRecords { get; }

    /// <inheritdoc />
    public IAnnouncementSocketClient Announcements { get; }

    /// <inheritdoc />
    public IChannelAccountSocketClient ChannelAccounts { get; }

    /// <inheritdoc />
    public IChannelOperationSocketClient ChannelOperations { get; }

    /// <inheritdoc />
    public IConversationSocketClient Conversations { get; }

    /// <inheritdoc />
    public IChannelMessageSocketClient ChannelMessages { get; }

    /// <inheritdoc />
    public IChannelContactSocketClient ChannelContacts { get; }

    /// <inheritdoc />
    public IChannelFriendSocketClient ChannelFriends { get; }

    /// <inheritdoc />
    public IGroupParticipantSocketClient GroupParticipants { get; }

    /// <inheritdoc />
    public ITagSocketClient Tags { get; }

    /// <inheritdoc />
    public IDealSocketClient Deals { get; }

    /// <inheritdoc />
    public IFollowUpSocketClient FollowUps { get; }

    /// <inheritdoc />
    public ICustomerSocketClient Customers { get; }

    /// <inheritdoc />
    public ICustomerBookSocketClient CustomerBook { get; }

    /// <inheritdoc />
    public IQuickReplySocketClient QuickReplies { get; }

    /// <inheritdoc />
    public IRoutingSocketClient Routing { get; }

    /// <inheritdoc />
    public ICareReportSocketClient CareReports { get; }

    /// <inheritdoc />
    public IStorageSocketClient Storage { get; }

    /// <inheritdoc />
    public IFileLibrarySocketClient Library { get; }

    /// <inheritdoc />
    public IPushDeviceSocketClient PushDevices { get; }

    /// <summary>Test-only hook that a connect awaits when it reaches a <see cref="ConnectStage"/>.</summary>
    internal Func<ConnectStage, Task>? StageReached { get; set; }

    /// <summary>Test-only override of how long a connect waits for the answer to its hello.</summary>
    internal int HelloTimeoutMs { get; set; } = DefaultHelloTimeoutMs;

    /// <summary>Test-only override of the deadline within which a pure read is sent again on the next connection.</summary>
    internal int? RepeatDeadlineMs { get; set; }

    /// <summary>Test-only hook called when a pure read starts to wait for a next connection.</summary>
    internal Action? ReadWaits { get; set; }

    private bool IsDisposed => _closing.IsCancellationRequested;

    /// <summary>Gets a value indicating whether <see cref="WireHello"/> succeeded on this session.</summary>
    public bool IsNegotiated => _negotiated is { IsConnected: true };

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
    /// <exception cref="ObjectDisposedException">The session was disposed before or while connecting.</exception>
    public async Task<WireHelloOutcome> ConnectAndNegotiateAsync(CancellationToken ct = default)
    {
        using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, _closing.Token);
        try
        {
            WireHelloOutcome outcome = await this.ConnectInTurnAsync(attempt.Token).ConfigureAwait(false);

            // The answer may have been in before dispose: a closed session still reports no success.
            ObjectDisposedException.ThrowIf(this.IsDisposed, this);
            return outcome;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && this.IsDisposed)
        {
            // What the attempt ran into while the session was closing says nothing to its caller.
            ct.ThrowIfCancellationRequested();
            throw new ObjectDisposedException(this.GetType().FullName);
        }
    }

    private async Task<WireHelloOutcome> ConnectInTurnAsync(CancellationToken ct)
    {
        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _isAuthenticated = false;
            await this.ReachAsync(ConnectStage.Renewing).ConfigureAwait(false);
            await this.RenewConnectionAsync().ConfigureAwait(false);

            try
            {
                ct.ThrowIfCancellationRequested();
                await this.ReachAsync(ConnectStage.Dialing).ConfigureAwait(false);
                await this.DialAsync(ct).ConfigureAwait(false);
                await _session.HandshakeAsync(ct).ConfigureAwait(false);

                // The handshake is done: the server holds the pinned key, whatever becomes of the hello.
                try
                {
                    using PacketScope<WireHello> lease = PacketFactory<WireHello>.Acquire();
                    WireHello hello = lease.Value;
                    hello.ProtocolVersion = _options.ProtocolVersionOverride ?? WireProtocol.Version;
                    hello.Platform = _options.Platform;
                    hello.Build = _options.Build ?? string.Empty;

                    RequestOptions reqOptions = RequestOptions.Default
                        .WithTimeout(this.HelloTimeoutMs)
                        .WithEncrypt(true)
                        .WithFailOnDirective();

                    using WireHelloReply reply = await _session
                        .RequestAsync<WireHelloReply>(hello, reqOptions, predicate: null, ct)
                        .ConfigureAwait(false);

                    await this.ReachAsync(ConnectStage.Answered).ConfigureAwait(false);
                    if (reply.Status == WireHelloStatus.Ok)
                    {
                        _negotiated = _session;
                        return new WireHelloOutcome(reply.Status, reply.RequiredVersion);
                    }

                    await this.DisconnectCoreAsync().ConfigureAwait(false);
                    return new WireHelloOutcome(reply.Status, reply.RequiredVersion);
                }
                catch (Exception ex)
                {
                    ServerKeyMismatch.MarkProved(ex);
                    throw;
                }
            }
            catch
            {
                // A caller that gets an exception has no connection: nothing more goes to a server that may not be ours.
                await this.CloseAfterFailureAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _ = _connectGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> PingAsync(TimeSpan limit, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(this.IsDisposed, this);
        if (_negotiated is not { IsConnected: true } connection)
        {
            return false;
        }

        try
        {
            _ = await connection.PingAsync((int)limit.TotalMilliseconds, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            // A timeout, a send that failed or a connection that closed meanwhile: no sign of life either way.
            return false;
        }
    }

    private Task ReachAsync(ConnectStage stage) => this.StageReached?.Invoke(stage) ?? Task.CompletedTask;

    // Nalix has no way to end a dial: cancelling its ConnectAsync only stops the wait. A dial nobody wants any more is
    // therefore taken out of the session, so that nothing waits for it or speaks on it, and closed in the background.
    private async Task DialAsync(CancellationToken ct)
    {
        WebSocketSession dialing = _session;
        Task connect = dialing.ConnectAsync(_host, _port, CancellationToken.None);
        try
        {
            await connect.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            _ = this.ReplaceConnection();
            _ = CloseAbandonedAsync(dialing, connect);
            throw;
        }
    }

    // Nalix's DisposeAsync waits for the dial to end, so it also closes one that opens late. A dial that fails is
    // observed here: nobody else is left to see it.
    private static async Task CloseAbandonedAsync(WebSocketSession abandoned, Task connect)
    {
        await connect.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        await abandoned.DisposeAsync().ConfigureAwait(false);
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

    /// <summary>Builds the standard Nalix request options for a call.</summary>
    internal static RequestOptions BuildRequestOptions(int timeoutMs, RequestRetryMode retry)
    {
        RequestOptions options = RequestOptions.Default
            .WithTimeout(timeoutMs)
            .WithEncrypt(true)
            .WithFailOnDirective();

        if (retry is RequestRetryMode.Idempotent or RequestRetryMode.PureRead)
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
        ObjectDisposedException.ThrowIf(this.IsDisposed, this);
        ArgumentNullException.ThrowIfNull(request);

        // A sign-in by hand or a sign-out ends what was under way for the member before it.
        if (request is SignInWithPassword or SignOutSession)
        {
            _signIns.EndWaits();
        }

        RequestOptions reqOptions = BuildRequestOptions(timeoutMs, retry);
        try
        {
            _options.RequestOptionsObserver?.Invoke(reqOptions);

            // Nothing of the app is written to a server that has not proved its key and answered the hello.
            WebSocketSession connection = _negotiated ?? throw new NetworkException("The connection is not negotiated.");

            // Taken before the send: who may be sent the answer of a second one. Only a pinned key can be proved again,
            // and a read that starts without a connection fails at once.
            SignInTracker.SignIn? sender = retry == RequestRetryMode.PureRead && !_transportOptions.AllowTofu && connection.IsConnected
                ? _signIns.On(connection)
                : null;
            long startedAt = Environment.TickCount64;
            TResponse response;
            try
            {
                response = await connection
                    .RequestAsync<TResponse>(request, reqOptions, predicate: null, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (sender is not null && !ct.IsCancellationRequested && this.IsLost(connection, ex))
            {
                long deadline = startedAt + (this.RepeatDeadlineMs ?? reqOptions.DeadlineMs);
                if (await this.SendOnNextConnectionAsync<TResponse>(request, timeoutMs, sender, deadline, ct).ConfigureAwait(false)
                    is not { } repeated)
                {
                    throw;
                }

                response = repeated;
            }

            this.NoteSignIn(connection, response);
            return response;
        }
        catch (RequestRejectedException ex) when (ex.Reason == ProtocolReason.RATE_LIMITED)
        {
            this.RateLimitRejected?.Invoke();
            throw;
        }
        catch (RequestRejectedException ex) when (typeof(TResponse) == typeof(MutationResult) && IsAccessRefusal(ex.Reason))
        {
            // The server refuses every request shape with a FAIL directive. A mutation's answer is a status, so its
            // caller gets the refusal as one.
            return (TResponse)(IPacket)new MutationResult
            {
                Status = RequestRejectionMapper.ToStatus(ex),
                RequestOpCode = ex.OpCode,
            };
        }
    }

    // What a request ends with when its connection went, as opposed to an answer of the server or a wait that ran out.
    private bool IsLost(WebSocketSession connection, Exception ex)
        => ex is NetworkException or OperationCanceledException or ObjectDisposedException
            && (!connection.IsConnected || !ReferenceEquals(_session, connection));

    // The second and last send of a pure read. Null when it may not be sent, or no connection came in time: the caller
    // then gets what the first send ended with.
    private async Task<TResponse?> SendOnNextConnectionAsync<TResponse>(
        IPacket request,
        int timeoutMs,
        SignInTracker.SignIn sender,
        long deadline,
        CancellationToken ct)
        where TResponse : class, IPacket, IPacketStaticOpcode
    {
        this.ReadWaits?.Invoke();
        WebSocketSession? next = await _signIns.NextAsync(sender, deadline, ct).ConfigureAwait(false);
        int left = (int)(deadline - Environment.TickCount64);
        if (next is null || left <= 0 || !ReferenceEquals(next, _negotiated) || !next.IsConnected)
        {
            return null;
        }

        RequestOptions once = BuildRequestOptions(Math.Min(timeoutMs, left), RequestRetryMode.None);
        _options.RequestOptionsObserver?.Invoke(once);
        return await next.RequestAsync<TResponse>(request, once, predicate: null, ct).ConfigureAwait(false);
    }

    // Read here and not told by the sign-in client, so that the member is tied to the connection that answered.
    private void NoteSignIn(WebSocketSession connection, IPacket response)
    {
        switch (response)
        {
            case SignInWithPasswordReply { Status: OpStatus.Ok, MustChangePassword: false, Principal: { } principal }:
                _signIns.Note(connection, principal.OrganizationId, principal.MemberId);
                break;
            case AuthenticateSessionReply { Status: OpStatus.Ok, MustChangePassword: false, Principal: { } principal }:
                _signIns.Note(connection, principal.OrganizationId, principal.MemberId);
                break;

            // Refused for good, or held on its password: nothing waits on. A busy server is asked again.
            case AuthenticateSessionReply { Status: not (OpStatus.RateLimited or OpStatus.Unavailable or OpStatus.Fault) }:
                _signIns.EndWaits();
                break;
            default:
                break;
        }
    }

    private static bool IsAccessRefusal(ProtocolReason reason)
        => reason is ProtocolReason.UNAUTHENTICATED or ProtocolReason.UNAUTHORIZED or ProtocolReason.FORBIDDEN;

    /// <summary>Subscribes to unsolicited server push packets of type <typeparamref name="TPacket"/>.</summary>
    public IDisposable Subscribe<TPacket>(Action<TPacket> callback)
        where TPacket : class, IPacket, IPacketStaticOpcode
    {
        ObjectDisposedException.ThrowIf(this.IsDisposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        Subscription subscription = new(this, session => session.On(callback));
        lock (_subscriptionsLock)
        {
            _subscriptions.Add(subscription);
            subscription.Attach(_session);
        }

        return subscription;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // Ends a running connect and every waiting one, then takes its turn after it: a second dispose does the same,
        // so no caller returns while a connection is still open.
        await _closing.CancelAsync().ConfigureAwait(false);
        _signIns.EndWaits();
        await _connectGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await _session.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _ = _connectGate.Release();
        }
    }

    async Task<OpStatus> ISocketRequestChannel.SendMutationAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest>(
        Action<TRequest> populate,
        CancellationToken ct,
        int timeoutMs)
    {
        ObjectDisposedException.ThrowIf(this.IsDisposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using MutationResult reply = await this
            .RequestAsync<MutationResult>(lease.Value, timeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }

    async Task<TResult> ISocketRequestChannel.RequestPooledAsync<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TRequest,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TReply,
        TResult>(
        Action<TRequest> populate,
        Func<TReply, TResult> map,
        CancellationToken ct,
        RequestRetryMode retry)
    {
        ObjectDisposedException.ThrowIf(this.IsDisposed, this);

        using PacketScope<TRequest> lease = PacketFactory<TRequest>.Acquire();
        populate(lease.Value);

        using TReply reply = await this
            .SendAsync<TReply>(lease.Value, RequestTimeouts.Default, retry, ct)
            .ConfigureAwait(false);

        return map(reply);
    }

    void ISocketRequestChannel.ThrowIfDisposed() => ObjectDisposedException.ThrowIf(this.IsDisposed, this);

    void ISocketRequestChannel.MarkAuthenticated() => _isAuthenticated = true;

    /// <summary>Test hook: closes the transport without disposing the session.</summary>
    internal Task DropConnectionAsync() => this.DisconnectCoreAsync();

    // Takes no token, so a cancelled caller still closes; its own failure never replaces the one being thrown.
    private async Task CloseAfterFailureAsync()
    {
        try
        {
            await this.DisconnectCoreAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The connect failure is what the caller needs to see.
        }
    }

    // The previous connection is closed for good before the next one opens; subscriptions move to the new one.
    private async Task RenewConnectionAsync()
    {
        WebSocketSession previous = this.ReplaceConnection();
        try
        {
            await previous.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // It is gone either way.
        }
    }

    private WebSocketSession ReplaceConnection()
    {
        WebSocketSession previous = _session;
        WebSocketSession next = new(_transportOptions, _webSocketOptions);
        lock (_subscriptionsLock)
        {
            _session = next;
            foreach (Subscription subscription in _subscriptions)
            {
                subscription.Attach(next);
            }
        }

        return previous;
    }

    private async Task DisconnectCoreAsync()
    {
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

    /// <summary>The points of a connect that a test can hold it at.</summary>
    internal enum ConnectStage
    {
        /// <summary>It has its turn and has not yet replaced the previous connection.</summary>
        Renewing,

        /// <summary>It is about to open the new connection.</summary>
        Dialing,

        /// <summary>The server has answered the hello.</summary>
        Answered,
    }

    // A subscription outlives the connection it was made on.
    private sealed class Subscription(SocketSession owner, Func<WebSocketSession, IDisposable> attach) : IDisposable
    {
        private IDisposable? _current;

        public void Attach(WebSocketSession session)
        {
            _current?.Dispose();
            _current = attach(session);
        }

        public void Dispose()
        {
            lock (owner._subscriptionsLock)
            {
                _ = owner._subscriptions.Remove(this);
                _current?.Dispose();
                _current = null;
            }
        }
    }
}
