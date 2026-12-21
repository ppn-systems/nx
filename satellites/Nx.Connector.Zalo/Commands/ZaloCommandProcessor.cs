// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Processes <c>omni_connector_command</c> rows for Zalo: QR login (poll every 2 s, result JSON written on every
/// change), cancel, disconnect, reconnect, plus ephemeral seen and recall. QR images live only in non-terminal results.
/// </summary>
internal sealed class ZaloCommandProcessor
{
    private const int ClaimLimit = 10;

    private static readonly TimeSpan s_expireGrace = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_pollInterval = TimeSpan.FromSeconds(2);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IMessageStateStore _states;
    private readonly IZaloClientFactory _clients;
    private readonly IZaloSessionApi _api;
    private readonly SessionMaterialProtector _protector;
    private readonly IZaloRuntimeController _runtimes;
    private readonly IZaloSessionProvider? _sessions;
    private readonly IChannelAccountAuditStore? _audit;
    private readonly ZaloFriendCommandHandler? _friend;
    private readonly ZaloHistoryCommandHandler _history;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<(OrganizationId Organization, MemberId Member), CancellationTokenSource> _inFlight = new();
    private readonly ConcurrentDictionary<Guid, Task> _running = new();

    public ZaloCommandProcessor(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IMessageStateStore states,
        IZaloClientFactory clients,
        IZaloSessionApi api,
        SessionMaterialProtector protector,
        IZaloRuntimeController runtimes,
        TimeProvider time,
        ILogger logger,
        ZaloHistoryCommandHandler history,
        IZaloSessionProvider? sessions = null,
        IChannelAccountAuditStore? audit = null,
        IChannelFriendRequestStore? friends = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(history);
        _accounts = accounts;
        _commands = commands;
        _states = states;
        _clients = clients;
        _api = api;
        _protector = protector;
        _runtimes = runtimes;
        _sessions = sessions;
        _audit = audit;
        _history = history;
        _friend = friends is null ? null : new ZaloFriendCommandHandler(friends, commands, api, sessions, time, logger);
        _time = time;
        _logger = logger;
    }

    /// <summary>Claims pending commands of one organization and starts handling them (QR polls continue in the background).</summary>
    public async Task ProcessOrganizationAsync(OrganizationId organizationId, CancellationToken ct)
    {
        ConnectorCommandClaim claim = await _commands
            .ClaimConnectorCommandsAsync(organizationId, ChannelKind.ZaloPersonal, ClaimLimit, s_expireGrace, ct)
            .ConfigureAwait(false);
        if (claim.Expired > 0)
        {
            _logger.CommandsExpired(claim.Expired);
        }

        foreach (ConnectorCommandRecord command in claim.Commands)
        {
            Task handling = this.HandleSafelyAsync(command, ct);
            _running[command.Id] = handling;

            // A handler that finished synchronously already ran its own cleanup before the entry existed.
            if (handling.IsCompleted)
            {
                _ = _running.TryRemove(command.Id, out _);
            }
        }
    }

    /// <summary>Waits for every command handler started so far (used on shutdown and in tests).</summary>
    public async Task WhenIdleAsync()
    {
        while (!_running.IsEmpty)
        {
            foreach (KeyValuePair<Guid, Task> running in _running)
            {
                await running.Value.ConfigureAwait(false);
                _ = _running.TryRemove(running.Key, out _);
            }
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: one failing command must not stop the connector; it is logged and the command marked failed.")]
    private async Task HandleSafelyAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        try
        {
            await this.HandleAsync(command, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down; the command stays running and the expiry sweep in ProcessOrganizationAsync expires it.
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ex, command.Id);
            await this.TryFinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "internal_error")).ConfigureAwait(false);
        }
        finally
        {
            _ = _running.TryRemove(command.Id, out _);
        }
    }

    private Task HandleAsync(ConnectorCommandRecord command, CancellationToken ct)
        => command.Kind switch
        {
            ConnectorCommandKind.BeginLogin => this.StartQrLoginAsync(command, ct),
            ConnectorCommandKind.CancelLogin => this.CancelQrLoginAsync(command),
            ConnectorCommandKind.DisconnectAccount => this.DisconnectAsync(command, ct),
            ConnectorCommandKind.ReconnectAccount => this.ReconnectAsync(command, ct),
            ConnectorCommandKind.Seen => this.SeenAsync(command, ct),
            ConnectorCommandKind.Recall => this.RecallAsync(command, ct),
            ConnectorCommandKind.LoadOlderHistory => _history.RunAsync(command, ct),
            ConnectorCommandKind.FindUserByPhone => _friend is null ? this.UnsupportedAsync(command) : _friend.FindAsync(command, ct),
            ConnectorCommandKind.SendFriendRequest => _friend is null ? this.UnsupportedAsync(command) : _friend.SendAsync(command, ct),
            ConnectorCommandKind.UndoFriendRequest => _friend is null ? this.UnsupportedAsync(command) : _friend.UndoAsync(command, ct),
            _ => this.UnsupportedAsync(command),
        };

    private Task UnsupportedAsync(ConnectorCommandRecord command)
        => this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "unsupported_command"));

    // Seen is best-effort: an expired command makes no provider call and a failure is never retried.
    private async Task SeenAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await this.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
            return;
        }

        ThreadActionRequest? request = ParseRequest(command.ResultJson);
        ZaloSession? session = command.ChannelAccountId is { } accountId ? _sessions?.GetSession(accountId) : null;
        if (request is null || string.IsNullOrEmpty(request.ThreadId) || string.IsNullOrEmpty(request.MsgId))
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "invalid_request")).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(request.Kind, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal), AgentOutboundAction.Seen))
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "group_not_supported")).ConfigureAwait(false);
            return;
        }

        if (session is null)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_active")).ConfigureAwait(false);
            return;
        }

        try
        {
            await _api.SendSeenAsync(session, request.ThreadId, ZaloThreadTypes.ForKind(request.Kind), request.MsgId, ct).ConfigureAwait(false);
            await this.FinishAsync(command, ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("seen", null, 0, null, null, null)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "provider_error")).ConfigureAwait(false);
        }
    }

    // Recall is at-most-once: a timeout may have reached Zalo; the message then stays un-recalled in Nx.
    private async Task RecallAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await this.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
            return;
        }

        ThreadActionRequest? request = ParseRequest(command.ResultJson);
        if (request is null || string.IsNullOrEmpty(request.ThreadId) || string.IsNullOrEmpty(request.MsgId) || string.IsNullOrEmpty(request.CliMsgId))
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "invalid_request")).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(request.Kind, ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal), AgentOutboundAction.Recall))
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "group_not_supported")).ConfigureAwait(false);
            return;
        }

        ZaloSession? session = command.ChannelAccountId is { } accountId ? _sessions?.GetSession(accountId) : null;
        if (session is null || command.ChannelAccountId is not { } account)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_active")).ConfigureAwait(false);
            return;
        }

        try
        {
            await _api.UndoMessageAsync(session, request.ThreadId, ZaloThreadTypes.ForKind(request.Kind), request.MsgId, request.CliMsgId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "provider_error")).ConfigureAwait(false);
            return;
        }

        _ = await _states.MarkRecalledByProviderIdAsync(command.OrganizationId, account, request.ThreadId, request.MsgId, _time.GetUtcNow(), ct).ConfigureAwait(false);
        await this.FinishAsync(command, ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("recalled", null, 0, null, null, null)).ConfigureAwait(false);
    }

    private static ThreadActionRequest? ParseRequest(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.ThreadActionRequest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task StartQrLoginAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _inFlight[(command.OrganizationId, command.RequestedByMemberId)] = cts;
        IZaloClient client = _clients.Create(null);
        try
        {
            ZaloQrSession qr = await client.StartQrLoginAsync(cts.Token).ConfigureAwait(false);
            await this.WriteAsync(
                command,
                ConnectorCommandState.Running,
                new ConnectorCommandResultPayload("pending", qr.QrImageBase64, qr.ExpiresAt.ToUnixTimeMilliseconds(), null, null, null),
                cts.Token).ConfigureAwait(false);

            ZaloLoginStatus last = ZaloLoginStatus.Pending;
            string? displayName = null;
            while (true)
            {
                ZaloLoginState state = await client.PollQrStatusAsync(qr.SessionId, cts.Token).ConfigureAwait(false);
                displayName = state.DisplayName ?? displayName;
                if (state.Status != last && state.Status == ZaloLoginStatus.Scanned)
                {
                    await this.WriteAsync(
                        command,
                        ConnectorCommandState.Running,
                        new ConnectorCommandResultPayload("scanned", null, 0, null, displayName, null),
                        cts.Token).ConfigureAwait(false);
                }

                last = state.Status;
                switch (state.Status)
                {
                    case ZaloLoginStatus.Pending:
                    case ZaloLoginStatus.Scanned:
                        await Task.Delay(s_pollInterval, _time, cts.Token).ConfigureAwait(false);
                        continue;
                    case ZaloLoginStatus.Connected:
                        await this.CompleteLoginAsync(command, client, qr.SessionId, displayName, ct).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Expired:
                        await this.FinishAsync(command, ConnectorCommandState.Expired, new ConnectorCommandResultPayload("expired", null, 0, null, null, null)).ConfigureAwait(false);
                        return;
                    case ZaloLoginStatus.Declined:
                    case ZaloLoginStatus.Failed:
                    case ZaloLoginStatus.NotFound:
                    default:
                        await this.FinishAsync(
                            command,
                            ConnectorCommandState.Failed,
                            new ConnectorCommandResultPayload(state.Status.ToString().ToLowerInvariant(), null, 0, null, null, null)).ConfigureAwait(false);
                        return;
                }
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            await this.FinishAsync(command, ConnectorCommandState.Cancelled, new ConnectorCommandResultPayload("cancelled", null, 0, null, null, null)).ConfigureAwait(false);
        }
        finally
        {
            _ = _inFlight.TryRemove(new KeyValuePair<(OrganizationId, MemberId), CancellationTokenSource>((command.OrganizationId, command.RequestedByMemberId), cts));
            (client as IDisposable)?.Dispose();
        }
    }

    private async Task CompleteLoginAsync(
        ConnectorCommandRecord command,
        IZaloClient client,
        Guid qrSessionId,
        string? displayName,
        CancellationToken ct)
    {
        ZaloSessionMaterial? material = client.ConsumePendingMaterial(qrSessionId);
        if (material is null)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "material_missing")).ConfigureAwait(false);
            return;
        }

        ZaloSession session;
        try
        {
            session = await _api.LoginWithSessionAsync(material, null, ct).ConfigureAwait(false);
        }
        catch (ZaloApiException)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "login_failed")).ConfigureAwait(false);
            return;
        }

        ZaloSessionMaterial confirmed = session.Material;
        ChannelAccountRecord? existing;
        if (command.ChannelAccountId is { } targetId)
        {
            existing = await _accounts.GetChannelAccountAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_found")).ConfigureAwait(false);
                return;
            }

            if (!string.Equals(existing.ExternalAccountUid, confirmed.Uid, StringComparison.Ordinal))
            {
                // Refuse a silent account swap: the new material is discarded and nothing stored is touched.
                await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("account_mismatch", null, 0, targetId, null, "uid_mismatch")).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            // A scan of a Zalo account that already has a row in this organization restores that row, so its
            // conversations stay attached and the unique uid index is never violated.
            existing = await _accounts.FindChannelAccountByExternalUidAsync(command.OrganizationId, ChannelKind.ZaloPersonal, confirmed.Uid, ct).ConfigureAwait(false);
        }

        Guid accountId;
        string accountName;
        bool relogin = existing is not null;
        if (existing is not null)
        {
            accountId = existing.Id;
            accountName = existing.DisplayName;
        }
        else
        {
            accountId = Guid.CreateVersion7();
            accountName = string.IsNullOrWhiteSpace(displayName) ? "Zalo" : displayName;
            _ = await _accounts.UpsertChannelAccountAsync(
                new ChannelAccountRecord
                {
                    OrganizationId = command.OrganizationId,
                    Id = accountId,
                    Kind = ChannelKind.ZaloPersonal,
                    DisplayName = accountName,
                    ExternalAccountUid = confirmed.Uid,
                    State = ChannelAccountState.Connecting,
                    CreatedByMemberId = command.RequestedByMemberId,
                },
                ct).ConfigureAwait(false);
        }

        byte[] blob = _protector.Protect(command.OrganizationId, accountId, confirmed);
        await _accounts.SaveSessionMaterialAsync(command.OrganizationId, accountId, blob, confirmed.Uid, accountName, ct).ConfigureAwait(false);
        await _accounts.SetChannelAccountStateAsync(command.OrganizationId, accountId, ChannelAccountState.Connecting, relogin ? "relogin" : string.Empty, ct).ConfigureAwait(false);
        await this.AuditAsync(command, relogin ? AuditAction.ChannelAccountRelogin : AuditAction.ChannelAccountConnected, accountId, ct).ConfigureAwait(false);
        bool started = await _runtimes.StartAsync(command.OrganizationId, accountId, relogin, ct).ConfigureAwait(false);
        if (!started)
        {
            // Material is stored; the supervisor sweep retries the start while the account stays connecting.
            await this.FinishAsync(
                command,
                ConnectorCommandState.Failed,
                new ConnectorCommandResultPayload("failed", null, 0, accountId, accountName, "listener_unavailable")).ConfigureAwait(false);
            return;
        }

        await this.FinishAsync(
            command,
            ConnectorCommandState.Succeeded,
            new ConnectorCommandResultPayload("connected", null, 0, accountId, accountName, null)).ConfigureAwait(false);
    }

    // Audits the real outcome of a connect, relogin or disconnect. The row carries ids only (see IChannelAccountAuditStore).
    // A failed write is logged and never fails or retries the command: the account change has already been applied.
    private async Task AuditAsync(ConnectorCommandRecord command, AuditAction action, Guid accountId, CancellationToken ct)
    {
        if (_audit is null)
        {
            return;
        }

        try
        {
            await _audit
                .RecordChannelAccountEventAsync(command.OrganizationId, command.RequestedByMemberId, action, accountId, _time.GetUtcNow(), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.ChannelAccountAuditFailed(command.OrganizationId.Value, accountId, (byte)action);
        }
    }

    // A cancel matches the in-flight QR login of the same requester in the same organization.
    private async Task CancelQrLoginAsync(ConnectorCommandRecord command)
    {
        bool found = _inFlight.TryGetValue((command.OrganizationId, command.RequestedByMemberId), out CancellationTokenSource? target);
        if (found)
        {
            await target!.CancelAsync().ConfigureAwait(false);
        }

        await this.FinishAsync(
            command,
            found ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            new ConnectorCommandResultPayload(found ? "cancelled" : "failed", null, 0, null, null, found ? null : "no_login_in_progress")).ConfigureAwait(false);
    }

    private async Task DisconnectAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } accountId)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_required")).ConfigureAwait(false);
            return;
        }

        // Fail closed: the account must belong to the command's organization before anything is stopped.
        if (await _accounts.GetChannelAccountAsync(command.OrganizationId, accountId, ct).ConfigureAwait(false) is null)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_not_found")).ConfigureAwait(false);
            return;
        }

        await _runtimes.StopAsync(accountId, ct).ConfigureAwait(false);
        await _accounts.SetChannelAccountStateAsync(command.OrganizationId, accountId, ChannelAccountState.Disabled, "disconnected", ct).ConfigureAwait(false);
        await this.AuditAsync(command, AuditAction.ChannelAccountDisconnected, accountId, ct).ConfigureAwait(false);
        await this.FinishAsync(command, ConnectorCommandState.Succeeded, new ConnectorCommandResultPayload("disconnected", null, 0, accountId, null, null)).ConfigureAwait(false);
    }

    private async Task ReconnectAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } accountId)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "account_required")).ConfigureAwait(false);
            return;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(command.OrganizationId, accountId, ct).ConfigureAwait(false);
        if (account is not { State: ChannelAccountState.Degraded })
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, accountId, null, "not_degraded")).ConfigureAwait(false);
            return;
        }

        bool started = await _runtimes.StartAsync(command.OrganizationId, accountId, false, ct).ConfigureAwait(false);
        await this.FinishAsync(
            command,
            started ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            new ConnectorCommandResultPayload(started ? "reconnecting" : "failed", null, 0, accountId, null, started ? null : "uid_in_use")).ConfigureAwait(false);
    }

    private Task WriteAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result, CancellationToken ct)
        => _commands.UpdateConnectorCommandAsync(
            command.OrganizationId,
            command.Id,
            state,
            JsonSerializer.Serialize(result, OmnichannelPayloadJsonContext.Default.ConnectorCommandResultPayload),
            ct);

    // Terminal results never carry the QR image.
    private async Task FinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result)
    {
        await this.WriteAsync(command, state, result with { QrImageBase64 = null }, CancellationToken.None).ConfigureAwait(false);
        _logger.CommandFinished(command.Id, command.Kind, state);
    }

    private async Task TryFinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, ConnectorCommandResultPayload result)
    {
        try
        {
            await this.FinishAsync(command, state, result).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.CommandCrashed(ex, command.Id);
        }
    }
}
