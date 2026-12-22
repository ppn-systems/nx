// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Shared services of every account runtime.</summary>
internal sealed record ZaloRuntimeServices(
    IChannelAccountStore Accounts,
    SessionMaterialProtector Protector,
    IZaloClientFactory ClientFactory,
    IZaloSessionApi SessionApi,
    ZaloInboundMapper Inbound,
    TimeProvider Time,
    ILogger Logger);

/// <summary>
/// One live Zalo listener for one channel account. Message events are queued on a bounded channel (no I/O on
/// the Zalo.Net listener thread); status events drive the account state machine. After <c>needs_relogin</c> the
/// runtime stops and is never restarted automatically — a QR login needs a human.
/// </summary>
internal sealed class ZaloAccountRuntime : IAsyncDisposable
{
    private const int MessageQueueCapacity = 1024;

    private static readonly TimeSpan s_connectRetryMin = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_connectRetryMax = TimeSpan.FromSeconds(60);

    private readonly ZaloRuntimeServices _services;
    private readonly OrganizationId _organizationId;
    private readonly Guid _channelAccountId;
    private readonly bool _backfill;
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<ZaloMessageEvent> _messages = Channel.CreateBounded<ZaloMessageEvent>(
        new BoundedChannelOptions(MessageQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });

    private readonly Channel<ZaloSessionStatusChanged> _statuses = Channel.CreateUnbounded<ZaloSessionStatusChanged>(
        new UnboundedChannelOptions { SingleReader = true });

    private Task? _runTask;
    private volatile ZaloSession? _session;
    private volatile bool _terminal;
    private ZaloBackfillCoordinator? _coordinator;
    private bool _wasDown;

    public ZaloAccountRuntime(ZaloRuntimeServices services, OrganizationId organizationId, Guid channelAccountId, bool backfill)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _organizationId = organizationId;
        _channelAccountId = channelAccountId;
        _backfill = backfill;
    }

    public OrganizationId OrganizationId => _organizationId;

    public Guid ChannelAccountId => _channelAccountId;

    /// <summary>The logged-in session while the account is usable for sending; <see langword="null"/> otherwise.</summary>
    public ZaloSession? Session => _terminal ? null : _session;

    /// <summary>Completes when the runtime has stopped (terminal state, cancellation, or listener exit).</summary>
    public Task Completion => _runTask ?? Task.CompletedTask;

    public void Start()
    {
        if (_runTask is not null)
        {
            throw new InvalidOperationException("The runtime is already started.");
        }

        _services.Logger.RuntimeStarted(_channelAccountId, _organizationId.Value);
        _runTask = Task.Run(() => this.RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        if (_runTask is { } run)
        {
            await run.ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await this.StopAsync().ConfigureAwait(false);
        if (_coordinator is not null)
        {
            await _coordinator.DisposeAsync().ConfigureAwait(false);
        }

        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        IZaloClient? client = null;
        Task? statusTask = null;
        Task? messageTask = null;
        ZaloBackfillCoordinator? coordinator = null;
        EventHandler<ZaloMessageEvent>? onMessage = null;
        EventHandler<ZaloSessionStatusChanged>? onStatus = null;
        try
        {
            ZaloSessionMaterial? material = await this.LoadMaterialAsync(ct).ConfigureAwait(false);
            if (material is null)
            {
                return;
            }

            IWebProxy? proxy = await this.LoadProxyAsync(ct).ConfigureAwait(false);
            ZaloSession? session = await this.LoginWithRetryAsync(material, proxy, ct).ConfigureAwait(false);
            if (session is null)
            {
                return;
            }

            _session = session;
            await this.PersistRefreshedMaterialAsync(material, session.Material, ct).ConfigureAwait(false);

            client = _services.ClientFactory.Create(proxy);
            onMessage = this.OnMessage;
            onStatus = this.OnStatus;
            client.MessageReceived += onMessage;
            client.StatusChanged += onStatus;

            IZaloClient listener = client;
            ZaloSession loggedIn = session;
            coordinator = new ZaloBackfillCoordinator(
                _channelAccountId,
                t => listener.GetLastMessagesAsync(loggedIn, null, t),
                (e, t) => _services.Inbound.HandleAsync(_organizationId, _channelAccountId, e, t, _session),
                () => _messages.Reader.Count,
                _services.Time,
                _services.Logger,
                (groupId, t) => listener.GetGroupHistoryAsync(loggedIn, groupId, ZaloBackfillPolicy.MaxEventsPerGroup, t));
            _coordinator = coordinator;

            messageTask = Task.Run(() => this.ReadMessagesAsync(ct), CancellationToken.None);
            statusTask = Task.Run(() => this.ReadStatusesAsync(ct), CancellationToken.None);

            await _services.Accounts
                .SetChannelAccountStateAsync(_organizationId, _channelAccountId, ChannelAccountState.Active, string.Empty, ct)
                .ConfigureAwait(false);

            if (_backfill)
            {
                _ = coordinator.Request(ZaloBackfillTrigger.Login);
            }

            await client.RunWithReconnectAsync(session.Material, proxy, ct).ConfigureAwait(false);

            // Let queued status events (the reason it returned) settle before deciding why the listener stopped.
            _ = _statuses.Writer.TryComplete();
            await AwaitQuietlyAsync(statusTask).ConfigureAwait(false);

            if (!_terminal && !ct.IsCancellationRequested)
            {
                // RunWithReconnectAsync returns normally only after an auth error or a terminal status.
                await this.EnterTerminalAsync("listener_stopped", CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal stop.
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _services.Logger.InboundFailed(ErrorDescription.Of(ex), _channelAccountId);
            await this.EnterTerminalAsync("listener_failed", CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (client is not null)
            {
                client.MessageReceived -= onMessage;
                client.StatusChanged -= onStatus;
            }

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
            _services.Logger.RuntimeStopped(_channelAccountId);
        }
    }

    private async Task<ZaloSessionMaterial?> LoadMaterialAsync(CancellationToken ct)
    {
        byte[]? blob = await _services.Accounts.GetSessionMaterialAsync(_organizationId, _channelAccountId, ct).ConfigureAwait(false);
        if (blob is null)
        {
            await this.EnterTerminalAsync("session_unreadable", CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        try
        {
            return _services.Protector.Unprotect(_organizationId, _channelAccountId, blob);
        }
        catch (SessionMaterialUnreadableException)
        {
            await this.EnterTerminalAsync("session_unreadable", CancellationToken.None).ConfigureAwait(false);
            return null;
        }
    }

    private async Task<IWebProxy?> LoadProxyAsync(CancellationToken ct)
    {
        ChannelAccountRecord? account = await _services.Accounts
            .GetChannelAccountAsync(_organizationId, _channelAccountId, ct)
            .ConfigureAwait(false);
        return account?.ProxyUrl is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
            ? new WebProxy(uri)
            : null;
    }

    /// <summary>Logs in; auth failures are terminal, transport failures back off 5 s → 60 s. Never loops on an auth error.</summary>
    private async Task<ZaloSession?> LoginWithRetryAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct)
    {
        TimeSpan delay = s_connectRetryMin;
        while (true)
        {
            try
            {
                return await _services.SessionApi.LoginWithSessionAsync(material, proxy, ct).ConfigureAwait(false);
            }
            catch (ZaloApiException)
            {
                await this.EnterTerminalAsync("session_expired", CancellationToken.None).ConfigureAwait(false);
                return null;
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TimeoutException)
            {
                await _services.Accounts
                    .SetChannelAccountStateAsync(_organizationId, _channelAccountId, ChannelAccountState.Degraded, "connect_failed", ct)
                    .ConfigureAwait(false);
                await Task.Delay(delay, _services.Time, ct).ConfigureAwait(false);
                delay = delay * 2 > s_connectRetryMax ? s_connectRetryMax : delay * 2;
            }
        }
    }

    private async Task PersistRefreshedMaterialAsync(ZaloSessionMaterial before, ZaloSessionMaterial after, CancellationToken ct)
    {
        if (string.Equals(before.SecretKey, after.SecretKey, StringComparison.Ordinal))
        {
            return;
        }

        ChannelAccountRecord? account = await _services.Accounts
            .GetChannelAccountAsync(_organizationId, _channelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return;
        }

        byte[] blob = _services.Protector.Protect(_organizationId, _channelAccountId, after);
        await _services.Accounts
            .SaveSessionMaterialAsync(_organizationId, _channelAccountId, blob, after.Uid, account.DisplayName, ct)
            .ConfigureAwait(false);
    }

    // Runs on the Zalo.Net listener thread: no I/O here, only the in-memory queue (blocks when full = back-pressure).
    private void OnMessage(object? sender, ZaloMessageEvent message)
    {
        if (!_messages.Writer.TryWrite(message))
        {
            try
            {
                _messages.Writer.WriteAsync(message, _cts.Token).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
            {
                // Stopping; the message is replayed after the next login.
            }
        }
    }

    private void OnStatus(object? sender, ZaloSessionStatusChanged status)
        => _ = _statuses.Writer.TryWrite(status);

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failed write is recovered by the listener's history replay, so one bad message must not stop the reader.")]
    private async Task ReadMessagesAsync(CancellationToken ct)
    {
        await foreach (ZaloMessageEvent message in _messages.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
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

    private async Task ReadStatusesAsync(CancellationToken ct)
    {
        await foreach (ZaloSessionStatusChanged status in _statuses.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (_terminal)
            {
                continue;
            }

            try
            {
                switch (status.Status)
                {
                    case ZaloConnectionStatus.Connected:
                        await this.SetStateAsync(ChannelAccountState.Active, string.Empty, ct).ConfigureAwait(false);
                        if (_wasDown)
                        {
                            _wasDown = false;
                            _ = _coordinator?.Request(ZaloBackfillTrigger.Reconnect);
                        }

                        break;
                    case ZaloConnectionStatus.Reconnecting:
                    case ZaloConnectionStatus.Disconnected:
                        _wasDown = true;
                        await this.SetStateAsync(ChannelAccountState.Degraded, "reconnecting", ct).ConfigureAwait(false);
                        break;
                    case ZaloConnectionStatus.SessionExpired:
                        await this.EnterTerminalAsync("session_expired", CancellationToken.None).ConfigureAwait(false);
                        break;
                    case ZaloConnectionStatus.DuplicateConnection:
                        await this.EnterTerminalAsync("duplicate_connection", CancellationToken.None).ConfigureAwait(false);
                        break;
                    default:
                        break;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Stopping.
            }
        }
    }

    private async Task EnterTerminalAsync(string reason, CancellationToken ct)
    {
        if (_terminal)
        {
            return;
        }

        _terminal = true;
        await this.SetStateAsync(ChannelAccountState.NeedsRelogin, reason, ct).ConfigureAwait(false);
        await _cts.CancelAsync().ConfigureAwait(false);
    }

    private async Task SetStateAsync(ChannelAccountState state, string reason, CancellationToken ct)
    {
        await _services.Accounts
            .SetChannelAccountStateAsync(_organizationId, _channelAccountId, state, reason, ct)
            .ConfigureAwait(false);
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
}
