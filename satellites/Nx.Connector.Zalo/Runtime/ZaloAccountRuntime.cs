// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;
using Nx.Connector.Zalo.Backfill;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Shared services of every account runtime.</summary>
internal sealed record ZaloRuntimeServices(
    IChannelAccountStore Accounts,
    SessionMaterialProtector Protector,
    IZaloClientFactory ClientFactory,
    IZaloSessionApi SessionApi,
    ZaloInboundMapper Inbound,
    TimeProvider Time,
    ILogger Logger)
{
    /// <summary>Opens the egress proxy of an account; without it an account with a proxy does not connect.</summary>
    public ZaloProxyFactory? Proxies { get; init; }

    /// <summary>The limit of one Zalo call (<c>NX_ZALO_CALL_TIMEOUT_SECONDS</c>).</summary>
    public TimeSpan CallTimeout { get; init; } = ZaloMessageSender.DefaultCallTimeout;

    /// <summary>Optional store for transient live signals (typing, receipts, VoIP, sync).</summary>
    public IChannelLiveSignalStore? LiveSignals { get; init; }

    /// <summary>Optional callback invoked when a conversation sync event arrives from another device.</summary>
    public Action<Guid>? OnConversationSync { get; init; }

    /// <summary>Optional callback invoked when a group event arrives.</summary>
    public Action<OrganizationId, Guid, ZaloGroupEvent>? OnGroupEvent { get; init; }

    /// <summary>Optional recall marker for realtime <see cref="ZaloUndoEvent"/> frames.</summary>
    public ZaloRecallMarker? Recalls { get; init; }

    /// <summary>Optional reaction mapper for realtime <see cref="ZaloReactionEvent"/> frames.</summary>
    public ZaloInboundReactionMapper? Reactions { get; init; }
}

/// <summary>
/// One live Zalo listener for one channel account. Message and friend events are queued in order on one bounded channel (no I/O on
/// the Zalo.Net listener thread); status events drive the account state machine. Only a refused login, an expired
/// session, a duplicate connection and unreadable material end in <c>needs_relogin</c>, which needs a human. Every
/// other fault leaves the account degraded and ends the runtime; the supervisor starts a new one after a delay.
/// The account is active only while the library reports its listener connected, and a listener that is not connected
/// and says nothing for <see cref="SilenceLimit"/> is such a fault.
/// </summary>
internal sealed class ZaloAccountRuntime : IAsyncDisposable
{
    private const int MessageQueueCapacity = 1024;

    /// <summary>How long a listener that is not connected may report nothing.</summary>
    // Zalo.Net 1.1.3 reports before each wait and after each login of RunWithReconnectAsync, so its longest normal silence
    // is its longest wait (60 s and 1.5 s of jitter) followed by the three requests of a login, one after the other:
    // getLoginInfo on its first host, getLoginInfo on its fallback host, then getServerInfo, each bounded by HttpClient's
    // default of 100 s: 361.5 s. The WebSocket connect after that has no limit of its own. The limit stays below
    // ZaloRestartState.StableRun, so a run ended by it does not count as healthy and the restart delay keeps growing.
    // Check this again when the package version changes.
    internal static readonly TimeSpan SilenceLimit = TimeSpan.FromMinutes(7);

    private static readonly TimeSpan s_stateRetry = TimeSpan.FromSeconds(5);

    private readonly ZaloRuntimeServices _services;
    private readonly OrganizationId _organizationId;
    private readonly Guid _channelAccountId;
    private readonly bool _backfill;
    private readonly ZaloRestartState _restart;
    private readonly Action<OrganizationId, Guid>? _becameSendable;
    private readonly CancellationTokenSource _cts = new();

    // Ends the listener and the state writes of its run: cancelled by a stop, a terminal status or the listener's end.
    private readonly CancellationTokenSource _listening;

    // Cancels the listener: armed while it is not connected, re-armed by everything the library reports.
    private readonly CancellationTokenSource _silence;
    private readonly Channel<Delivery> _messages = Channel.CreateBounded<Delivery>(
        new BoundedChannelOptions(MessageQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });

    // Not single-reader: that channel cannot be peeked, and a newer status supersedes a failing state write.
    private readonly Channel<StatusReport> _statuses = Channel.CreateUnbounded<StatusReport>();

    private Task? _runTask;
    private volatile Task? _listener;
    private volatile ZaloSession? _session;
    private volatile string? _terminalReason;
    private volatile bool _activeStored;
    private volatile bool _retired;
    private readonly CancellationTokenSource _proxyRefused = new();
    private volatile StrongBox<EgressProxyBinding>? _appliedProxy;
    private volatile ZaloEgressProxy? _proxy;
    private ZaloBackfillCoordinator? _coordinator;
    private long _listeningSince;
    private TimeSpan _listened;
    private bool _wasDown;
    private bool _hasConnected;
    private int _faultRecorded;

    // Only the listener thread touches these two. Zero while no connection is established.
    private long _connectedSince;
    private int _losses;

    public ZaloAccountRuntime(
        ZaloRuntimeServices services,
        OrganizationId organizationId,
        Guid channelAccountId,
        bool backfill,
        ZaloRestartState? restart = null,
        Action<OrganizationId, Guid>? becameSendable = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _organizationId = organizationId;
        _channelAccountId = channelAccountId;
        _restart = restart ?? new ZaloRestartState();
        _backfill = backfill || _restart.Backfill;
        _becameSendable = becameSendable;
        _listening = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        _silence = new CancellationTokenSource(Timeout.InfiniteTimeSpan, services.Time);
    }

    public OrganizationId OrganizationId => _organizationId;

    public Guid ChannelAccountId => _channelAccountId;

    /// <summary>The logged-in session while the account is usable for sending; <see langword="null"/> otherwise.</summary>
    public ZaloSession? Session => _terminalReason is null ? _session : null;

    /// <summary>
    /// Whether outbound jobs may be handed to the sender, which fails a job of an account without a session or not
    /// stored as active. Until then, and while restarting or reconnecting, the jobs stay pending.
    /// </summary>
    public bool CanSend => _activeStored && !_retired && this.Session is not null;

    /// <summary>The assignment this run connected with; <see langword="null"/> until it has read it.</summary>
    public EgressProxyBinding? AppliedProxy => _appliedProxy?.Value;

    /// <summary>No further job may be handed to the sender: the runtime is about to be replaced.</summary>
    public void Retire() => _retired = true;

    /// <summary>
    /// The proxy opens no way to Zalo, although the listener's connection may still stand. No further job is claimed
    /// and the run ends as <c>proxy_unavailable</c>, to be started again after the usual delay.
    /// </summary>
    public void RefuseProxy()
    {
        _retired = true;
        try
        {
            _proxyRefused.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already stopped.
        }
    }

    /// <summary>Completes when the runtime has stopped (terminal state, fault or cancellation) and stored why.</summary>
    public Task Completion => _runTask ?? Task.CompletedTask;

    /// <summary>
    /// Completes when the library's listener task has really ended. After <see cref="Completion"/> it can still be running,
    /// when it did not end within the limit of its stop.
    /// </summary>
    public Task ListenerEnded => _listener ?? Task.CompletedTask;

    public void Start()
    {
        if (_runTask is not null)
        {
            throw new InvalidOperationException("The runtime is already started.");
        }

        _services.Logger.RuntimeStarted(_channelAccountId, _organizationId.Value);
        CancellationToken listening = _listening.Token;
        _runTask = Task.Run(() => this.RunAsync(listening));
    }

    public async Task StopAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_runTask is { } run)
        {
            // A run that ended with a failure is reported once, by the registry's observer of Completion; a stop goes on.
            await run.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Stops a runtime that lost its lease: a fault like any other, so the next start here waits. No state is
    /// written, because the account now belongs to whoever takes the lease next.
    /// </summary>
    public async Task InterruptAsync()
    {
        await this.StopAsync().ConfigureAwait(false);
        if (_terminalReason is null)
        {
            this.RecordFault(_listened);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await this.StopAsync().ConfigureAwait(false);
        if (_coordinator is not null)
        {
            await _coordinator.DisposeAsync().ConfigureAwait(false);
        }

        _silence.Dispose();
        _proxyRefused.Dispose();
        _listening.Dispose();
        _cts.Dispose();
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier of the runtime task: every unexpected failure becomes a degraded account and a later restart.")]
    private async Task RunAsync(CancellationToken ct)
    {
        IZaloClient? client = null;
        Task? statusTask = null;
        Task? messageTask = null;
        ZaloBackfillCoordinator? coordinator = null;
        EventHandler<ZaloMessageEvent>? onMessage = null;
        EventHandler<ZaloFriendEvent>? onFriend = null;
        EventHandler<ZaloSessionStatusChanged>? onStatus = null;
        EventHandler<ZaloUndoEvent>? onUndone = null;
        EventHandler<ZaloReactionEvent>? onReaction = null;
        EventHandler<ZaloTypingEvent>? onTyping = null;
        EventHandler<ZaloReceiptEvent>? onReceipt = null;
        EventHandler<ZaloConversationSyncEvent>? onConvSync = null;
        EventHandler<ZaloGroupEvent>? onGroupEvent = null;
        EventHandler<ZaloSyncControlEvent>? onSyncEvent = null;
        EventHandler<ZaloVoipEvent>? onVoipEvent = null;
        string faultReason = "connect_failed";
        string? fault = null;
        try
        {
            ZaloBootstrapResult boot = await new ZaloSessionBootstrap(_services, _organizationId, _channelAccountId)
                .RunAsync(this.ProxyRead, ct)
                .ConfigureAwait(false);
            if (boot is { Session: { } session })
            {
                faultReason = "listener_failed";
                _proxy = boot.Proxy;
                _session = session;

                client = _services.ClientFactory.Create(boot.Proxy);
                _services.ClientFactory.LimitSilence(client, _restart.SilenceTimeout);
                onMessage = this.OnMessage;
                onStatus = this.OnStatus;
                onUndone = this.OnMessageUndone;
                onReaction = this.OnReactionReceived;
                onTyping = this.OnTypingReceived;
                onReceipt = this.OnReceiptReceived;
                onConvSync = this.OnConversationSyncReceived;
                onGroupEvent = this.OnGroupEventReceived;
                onSyncEvent = this.OnSyncEventReceived;
                onVoipEvent = this.OnVoipEventReceived;
                client.MessageReceived += onMessage;
                onFriend = this.OnFriend;
                client.FriendEventReceived += onFriend;
                client.StatusChanged += onStatus;
                client.MessageUndone += onUndone;
                client.ReactionReceived += onReaction;
                client.TypingReceived += onTyping;
                client.ReceiptReceived += onReceipt;
                client.ConversationSyncReceived += onConvSync;
                client.GroupEventReceived += onGroupEvent;
                client.SyncEventReceived += onSyncEvent;
                client.VoipEventReceived += onVoipEvent;

                IZaloClient listener = client;
                ZaloSession loggedIn = session;
                coordinator = new ZaloBackfillCoordinator(
                    _channelAccountId,
                    t => this.ReadAsync(c => listener.GetLastMessagesAsync(loggedIn, null, c), t),
                    (e, t) => _services.Inbound.HandleAsync(_organizationId, _channelAccountId, e, t, _session),
                    () => _messages.Reader.Count,
                    _services.Time,
                    _services.Logger,
                    (groupId, t) => this.ReadAsync(c => listener.GetGroupHistoryAsync(loggedIn, groupId, ZaloBackfillPolicy.MaxEventsPerGroup, c), t));
                _coordinator = coordinator;

                CancellationToken stopping = _cts.Token;
                messageTask = Task.Run(() => this.ReadMessagesAsync(stopping), CancellationToken.None);
                statusTask = Task.Run(() => this.ReadStatusesAsync(ct), CancellationToken.None);

                _listeningSince = _services.Time.GetTimestamp();
                // The listener lives as long as the account, so only its stop is bounded: by the time closing the sessions has.
                // A proxy that stopped being usable ends the listener too.
                CancellationToken lost = boot.Proxy?.Lost ?? CancellationToken.None;
                using CancellationTokenSource run = CancellationTokenSource.CreateLinkedTokenSource(ct, _silence.Token, lost, _proxyRefused.Token);
                _silence.CancelAfter(SilenceLimit);
                await ProviderCall.RunUntilStoppedAsync(
                    ShutdownTiming.SessionCloseBudget,
                    _services.Time,
                    call => _listener = listener.RunWithReconnectAsync(loggedIn.Material, boot.Proxy, call),
                    run.Token).ConfigureAwait(false);

                // It returns normally on a terminal status (already recorded by OnStatus), when that event was lost, or
                // when the silence limit cancelled it.
                fault = lost.IsCancellationRequested || _proxyRefused.IsCancellationRequested ? ConnectorCommandReasons.ProxyUnavailable
                    : _silence.IsCancellationRequested ? this.SilentListenerFault()
                    : "listener_stopped";
            }
            else if (boot.TerminalReason is { } reason)
            {
                this.EnterTerminal(reason);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal stop.
        }
        catch (OperationCanceledException) when (_proxy is { Lost.IsCancellationRequested: true } || _proxyRefused.IsCancellationRequested)
        {
            fault = ConnectorCommandReasons.ProxyUnavailable;
        }
        catch (OperationCanceledException) when (_silence.IsCancellationRequested)
        {
            fault = this.SilentListenerFault();
        }
        catch (ZaloProxyUnavailableException)
        {
            fault = ConnectorCommandReasons.ProxyUnavailable;
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                if (ZaloSessionBootstrap.IsRefusedLogin(ex))
                {
                    this.EnterTerminal("session_expired");
                }
                else
                {
                    _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
                    fault = _proxy is not null && ZaloProxyUnavailableException.IsTransportFailure(ex)
                        ? ConnectorCommandReasons.ProxyUnavailable
                        : faultReason;
                }
            }
        }

        if (_listener is { IsCompleted: false })
        {
            _services.Logger.ListenerAbandoned(_channelAccountId);
        }

        _listened = _listeningSince == 0 ? TimeSpan.Zero : _services.Time.GetElapsedTime(_listeningSince);
        try
        {
            if (client is not null)
            {
                client.MessageReceived -= onMessage;
                client.FriendEventReceived -= onFriend;
                client.StatusChanged -= onStatus;
                client.MessageUndone -= onUndone;
                client.ReactionReceived -= onReaction;
                client.TypingReceived -= onTyping;
                client.ReceiptReceived -= onReceipt;
                client.ConversationSyncReceived -= onConvSync;
                client.GroupEventReceived -= onGroupEvent;
                client.SyncEventReceived -= onSyncEvent;
                client.VoipEventReceived -= onVoipEvent;
            }

            await _listening.CancelAsync().ConfigureAwait(false);
            if (coordinator is not null)
            {
                await coordinator.DisposeAsync().ConfigureAwait(false);
            }

            _ = _messages.Writer.TryComplete();
            _ = _statuses.Writer.TryComplete();
            await AwaitQuietlyAsync(messageTask).ConfigureAwait(false);
            await AwaitQuietlyAsync(statusTask).ConfigureAwait(false);
            (client as IDisposable)?.Dispose();
            _session = null;
            _proxy?.Dispose();

            await this.StoreOutcomeAsync(fault).ConfigureAwait(false);
        }
        finally
        {
            _services.Logger.RuntimeStopped(_channelAccountId);
        }
    }

    private void ProxyRead(EgressProxyBinding binding)
    {
        _appliedProxy = new StrongBox<EgressProxyBinding>(binding);
        _restart.ConnectingThrough(binding);
    }

    private string SilentListenerFault()
    {
        _services.Logger.ListenerSilent(_channelAccountId);
        return "listener_failed";
    }

    // The final state of the run. A terminal status is written even during a stop; a fault is not.
    private async Task StoreOutcomeAsync(string? fault)
    {
        if (_terminalReason is { } reason)
        {
            if (await this.StoreStateAsync(ChannelAccountState.NeedsRelogin, reason).ConfigureAwait(false))
            {
                _restart.TerminalReason = null;
            }
        }
        else if (fault is not null && !_cts.IsCancellationRequested)
        {
            this.RecordFault(_listened);
            _ = await this.StoreStateAsync(ChannelAccountState.Degraded, fault).ConfigureAwait(false);
        }
    }

    // Writes until it succeeds or the runtime is stopped; returns whether the state is stored.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: the write is retried, whatever failed.")]
    private async Task<bool> StoreStateAsync(ChannelAccountState state, string reason)
    {
        while (true)
        {
            try
            {
                await this.SetStateAsync(state, reason, CancellationToken.None).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
            }

            try
            {
                await Task.Delay(s_stateRetry, _services.Time, _cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    private Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
        => ProviderCall.ReadAsync(_services.CallTimeout, _services.Time, call, ct);

    // Once per run: a lost lease can interrupt a runtime that is still storing its own fault.
    private void RecordFault(TimeSpan listened)
    {
        if (Interlocked.Exchange(ref _faultRecorded, 1) != 0)
        {
            return;
        }

        _restart.Backfill = _backfill || _listeningSince != 0;
        _restart.RecordFault(_services.Time.GetUtcNow(), listened);
    }

    // No I/O: a terminal status is kept in memory at once, so no failed or cancelled write can lose it.
    private void EnterTerminal(string reason)
    {
        _terminalReason ??= reason;
        _restart.TerminalReason = _terminalReason;
    }

    // Runs on the Zalo.Net listener thread: no I/O here, only the in-memory queue (blocks when full = back-pressure).
    private void OnMessage(object? sender, ZaloMessageEvent message) => this.Queue(new Delivery(message, null, string.Empty));

    // The key is made here, once, so that every try to store the event uses the same one.
    private void OnFriend(object? sender, ZaloFriendEvent friend)
        => this.Queue(new Delivery(null, friend, ZaloInboundMapper.FriendEventKey(friend)));

    private void OnMessageUndone(object? sender, ZaloUndoEvent undo)
        => this.Queue(new Delivery(null, null, string.Empty, Undo: undo));

    private void OnReactionReceived(object? sender, ZaloReactionEvent reaction)
        => this.Queue(new Delivery(null, null, string.Empty, Reaction: reaction));

    private void OnTypingReceived(object? sender, ZaloTypingEvent typing)
    {
        if (!string.IsNullOrEmpty(typing.ThreadId))
        {
            this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
                typing.ThreadId,
                ChannelLiveSignalKind.Typing,
                typing.IsPc ? "pc" : "mobile",
                typing.TimestampMs ?? _services.Time.GetUtcNow().ToUnixTimeMilliseconds())));
        }
    }

    private void OnReceiptReceived(object? sender, ZaloReceiptEvent receipt)
    {
        if (!string.IsNullOrEmpty(receipt.ThreadId))
        {
            this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
                receipt.ThreadId,
                receipt.Kind == ZaloReceiptKind.Seen ? ChannelLiveSignalKind.Seen : ChannelLiveSignalKind.Delivered,
                receipt.IsSelf ? "self" : "peer",
                receipt.TimestampMs ?? _services.Time.GetUtcNow().ToUnixTimeMilliseconds())));
        }
    }

    private void OnConversationSyncReceived(object? sender, ZaloConversationSyncEvent sync)
    {
        _services.OnConversationSync?.Invoke(_channelAccountId);
        this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
            sync.ThreadId ?? string.Empty,
            ChannelLiveSignalKind.ConversationSync,
            sync.Kind.ToString(),
            _services.Time.GetUtcNow().ToUnixTimeMilliseconds())));
    }

    private void OnGroupEventReceived(object? sender, ZaloGroupEvent groupEvent)
    {
        _services.OnGroupEvent?.Invoke(_organizationId, _channelAccountId, groupEvent);
        this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
            groupEvent.GroupId ?? string.Empty,
            ChannelLiveSignalKind.GroupChanged,
            groupEvent.Kind.ToString(),
            groupEvent.TimestampMs)));
    }

    private void OnSyncEventReceived(object? sender, ZaloSyncControlEvent syncEvent)
        => this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
            string.Empty,
            ChannelLiveSignalKind.CloudSync,
            syncEvent.Action ?? string.Empty,
            _services.Time.GetUtcNow().ToUnixTimeMilliseconds())));

    private void OnVoipEventReceived(object? sender, ZaloVoipEvent voip)
    {
        string threadId = !string.IsNullOrEmpty(voip.GroupId)
            ? voip.GroupId
            : (voip.IsSelf ? voip.CalleeUid : voip.CallerUid) ?? string.Empty;
        this.Queue(new Delivery(null, null, string.Empty, Signal: new LiveSignalItem(
            threadId,
            ChannelLiveSignalKind.Voip,
            voip.CallType.ToString(),
            voip.TimestampMs ?? _services.Time.GetUtcNow().ToUnixTimeMilliseconds())));
    }

    private void Queue(Delivery delivery)
    {
        if (!_messages.Writer.TryWrite(delivery))
        {
            try
            {
                _messages.Writer.WriteAsync(delivery, _cts.Token).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
            {
                // Stopping; the message is replayed after the next login.
            }
        }
    }

    private void OnStatus(object? sender, ZaloSessionStatusChanged status)
    {
        string? terminal = status.Status switch
        {
            ZaloConnectionStatus.SessionExpired => "session_expired",
            ZaloConnectionStatus.DuplicateConnection => "duplicate_connection",
            ZaloConnectionStatus.Connected or ZaloConnectionStatus.Reconnecting or ZaloConnectionStatus.Disconnected => null,
            _ => null,
        };
        if (terminal is null)
        {
            _ = _statuses.Writer.TryWrite(new StatusReport(status.Status, this.TrackConnection((IZaloClient)sender!, status.Status)));
            _silence.CancelAfter(status.Status == ZaloConnectionStatus.Connected ? Timeout.InfiniteTimeSpan : SilenceLimit);
            return;
        }

        this.EnterTerminal(terminal);
        _ = _listening.CancelAsync();
    }

    // Measured here, on the listener thread: the status reader can be held up by a slow state write. A loss is the first
    // status after an established connection that is not Connected. A stop for the proxy counts as a loss; a stop, a lost
    // lease and a terminal status do not. The library waits for this handler, so the new timeout is set before it connects again.
    private LostConnection? TrackConnection(IZaloClient client, ZaloConnectionStatus status)
    {
        if (status == ZaloConnectionStatus.Connected)
        {
            if (_connectedSince == 0)
            {
                _connectedSince = _services.Time.GetTimestamp();
            }

            return null;
        }

        if (_connectedSince == 0 || _listening.IsCancellationRequested)
        {
            return null;
        }

        TimeSpan lasted = _services.Time.GetElapsedTime(_connectedSince);
        _connectedSince = 0;
        TimeSpan timeout = _restart.RecordLoss(lasted);
        _services.ClientFactory.LimitSilence(client, timeout);
        return new LostConnection(lasted, ++_losses);
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failed write is recovered by the listener's history replay, so one bad message must not stop the reader.")]
    private async Task ReadMessagesAsync(CancellationToken ct)
    {
        await foreach (Delivery delivery in _messages.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (delivery.Friend is { } friend)
            {
                await this.StoreFriendEventAsync(friend, delivery.EventKey, ct).ConfigureAwait(false);
                continue;
            }

            if (delivery.Undo is { } undo)
            {
                await this.ApplyUndoAsync(undo, ct).ConfigureAwait(false);
                continue;
            }

            if (delivery.Reaction is { } reaction)
            {
                await this.ApplyReactionAsync(reaction, ct).ConfigureAwait(false);
                continue;
            }

            if (delivery.Signal is { } signal)
            {
                await this.PublishSignalAsync(signal, ct).ConfigureAwait(false);
                continue;
            }

            ZaloMessageEvent message = delivery.Message!;
            try
            {
                InboundOutcome outcome = await _services.Inbound.HandleAsync(_organizationId, _channelAccountId, message, ct, _session).ConfigureAwait(false);
                if (outcome is InboundOutcome.Enqueued or InboundOutcome.Duplicate or InboundOutcome.SkippedHistory
                    && long.TryParse(message.TimestampMs, NumberStyles.None, CultureInfo.InvariantCulture, out long ts))
                {
                    string threadId = message.ThreadId ?? string.Empty;
                    if (ZaloThreadTypes.IsGroup(message.ThreadType))
                    {
                        _coordinator?.NoteGroupActivity(threadId, ts);
                    }
                    else
                    {
                        _coordinator?.NoteStored(threadId, ts);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Stopping.
            }
            catch (Exception ex)
            {
                // The listener replays recent history, so a lost write is recovered by the next replay.
                _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failed undo write must not stop the inbound reader.")]
    private async Task ApplyUndoAsync(ZaloUndoEvent undo, CancellationToken ct)
    {
        if (_services.Recalls is null || string.IsNullOrEmpty(undo.ThreadId) || string.IsNullOrEmpty(undo.GlobalMsgId))
        {
            return;
        }

        try
        {
            await _services.Recalls.MarkAsync(_organizationId, _channelAccountId, undo.ThreadId, [undo.GlobalMsgId], fromHistory: false, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failed reaction write must not stop the inbound reader.")]
    private async Task ApplyReactionAsync(ZaloReactionEvent reaction, CancellationToken ct)
    {
        if (_services.Reactions is null)
        {
            return;
        }

        try
        {
            await _services.Reactions.ApplyAsync(_organizationId, _channelAccountId, reaction, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failed live signal publish must not stop the inbound reader.")]
    private async Task PublishSignalAsync(LiveSignalItem signal, CancellationToken ct)
    {
        if (_services.LiveSignals is null)
        {
            return;
        }

        try
        {
            await _services.LiveSignals
                .PublishLiveSignalAsync(_organizationId, _channelAccountId, signal.ProviderThreadId, (int)signal.Kind, signal.SummaryCode, signal.TimestampUnixMs, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex)
        {
            _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
        }
    }

    // Nobody knows that Zalo sends a friend event again, so it is tried until it is stored or the runtime stops.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: the write is retried, whatever failed.")]
    private async Task StoreFriendEventAsync(ZaloFriendEvent friend, string eventKey, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _services.Inbound.HandleFriendAsync(_organizationId, _channelAccountId, friend, eventKey, ct, _session).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
            }

            try
            {
                await Task.Delay(s_stateRetry, _services.Time, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: one failed state write must not end status handling; it is retried.")]
    private async Task ReadStatusesAsync(CancellationToken ct)
    {
        await foreach ((ZaloConnectionStatus status, LostConnection? loss) in _statuses.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (loss is { } lost)
            {
                _services.Logger.ConnectionLost(_channelAccountId, (long)lost.Lasted.TotalSeconds, lost.Count);
            }

            bool connected = status == ZaloConnectionStatus.Connected;
            _wasDown |= !connected;
            while (_terminalReason is null && !ct.IsCancellationRequested)
            {
                try
                {
                    await this.SetStateAsync(
                        connected ? ChannelAccountState.Active : ChannelAccountState.Degraded,
                        connected ? string.Empty : await this.ReconnectReasonAsync(ct).ConfigureAwait(false),
                        ct).ConfigureAwait(false);
                    if (connected)
                    {
                        // One pass for the first connection of a login or a restart, and one for every reconnect.
                        if (_wasDown || (_backfill && !_hasConnected))
                        {
                            _wasDown = false;
                            _restart.Backfill = false;
                            _ = _coordinator?.Request();
                        }

                        _hasConnected = true;
                    }

                    break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
                }

                if (!await this.WaitForStateRetryAsync(ct).ConfigureAwait(false))
                {
                    break;
                }
            }
        }
    }

    // The library reconnects on its own, so a dead proxy shows only as a lasting reconnect: look at it to say so.
    private async Task<string> ReconnectReasonAsync(CancellationToken ct)
    {
        if (_proxy is not { } proxy)
        {
            return "reconnecting";
        }

        return proxy.Address is { } address
            && await ZaloProxyProbe.RunAsync(proxy.Kind, address, proxy.Credential, ct).ConfigureAwait(false) == EgressProxyCheckOutcome.Works
                ? "reconnecting"
                : ConnectorCommandReasons.ProxyUnavailable;
    }

    // False when the failed write must not be tried again: a newer status supersedes it, or the run is ending.
    private async Task<bool> WaitForStateRetryAsync(CancellationToken ct)
    {
        if (_statuses.Reader.TryPeek(out _))
        {
            return false;
        }

        try
        {
            await Task.Delay(s_stateRetry, _services.Time, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        return !_statuses.Reader.TryPeek(out _);
    }

    private async Task SetStateAsync(ChannelAccountState state, string reason, CancellationToken ct)
    {
        // Not sendable from before the write of another state until after a stored Active.
        _activeStored &= state == ChannelAccountState.Active;
        await _services.Accounts
            .SetChannelAccountStateAsync(_organizationId, _channelAccountId, state, reason, ct)
            .ConfigureAwait(false);
        bool couldSend = _activeStored;
        _activeStored = state == ChannelAccountState.Active;
        if (!couldSend && this.CanSend)
        {
            _becameSendable?.Invoke(_organizationId, _channelAccountId);
        }
        if (state != ChannelAccountState.Active)
        {
            _services.Logger.AccountStateChanged(_channelAccountId, state, reason);
        }
    }

    private static async Task AwaitQuietlyAsync(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled on stop.
        }
    }

    private readonly record struct Delivery(
        ZaloMessageEvent? Message,
        ZaloFriendEvent? Friend,
        string EventKey,
        ZaloUndoEvent? Undo = null,
        ZaloReactionEvent? Reaction = null,
        LiveSignalItem? Signal = null);

    private readonly record struct LiveSignalItem(
        string ProviderThreadId,
        ChannelLiveSignalKind Kind,
        string SummaryCode,
        long TimestampUnixMs);

    private readonly record struct LostConnection(TimeSpan Lasted, int Count);

    private readonly record struct StatusReport(ZaloConnectionStatus Status, LostConnection? Loss);
}
