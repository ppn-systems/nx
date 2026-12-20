// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Runs one friend lookup or friend request command: at most one provider call, never retried. The command result and every log line
/// carry ids and short codes only; the phone, the provider user id, the greeting and provider text are never copied out.
/// </summary>
internal sealed class ZaloFriendCommandHandler
{
    private readonly IChannelFriendRequestStore _friends;
    private readonly IConnectorCommandStore _commands;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public ZaloFriendCommandHandler(
        IChannelFriendRequestStore friends,
        IConnectorCommandStore commands,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _friends = friends;
        _commands = commands;
        _api = api;
        _sessions = sessions;
        _time = time;
        _logger = logger;
    }

    public Task FindAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, true, ct);

    public Task SendAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, false, ct);

    private static FriendCommandRequest? ParseRequest(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.FriendCommandRequest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task RunAsync(ConnectorCommandRecord command, bool isFind, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (command.ExpiresAt <= now)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Expired, "expired", "expired").ConfigureAwait(false);
            return;
        }

        FriendCommandRequest? request = ParseRequest(command.ResultJson);
        bool valid = request is not null
            && command.ChannelAccountId is not null
            && (isFind ? !string.IsNullOrEmpty(request.Phone) : !string.IsNullOrEmpty(request.ProviderUserId));
        if (!valid || request is null || command.ChannelAccountId is not { } accountId)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, "failed", "invalid_request").ConfigureAwait(false);
            return;
        }

        ChannelFriendRequestRecord? row = await _friends.GetAsync(command.OrganizationId, command.Id, ct).ConfigureAwait(false);
        if (row is null
            || row.ChannelAccountId != accountId
            || row.Status != ChannelFriendRequestStatus.Pending
            || row.Kind != (isFind ? ChannelFriendRequestKind.Lookup : ChannelFriendRequestKind.Send))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, "failed", "invalid_request").ConfigureAwait(false);
            return;
        }

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(command.OrganizationId, accountId, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (streak.LastBlockedAt is DateTimeOffset lastBlocked && now < lastBlocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, "failed", "account_paused").ConfigureAwait(false);
            return;
        }

        ZaloSession? session = _sessions?.GetSession(accountId);
        if (session is null)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, "failed", "account_not_active").ConfigureAwait(false);
            return;
        }

        ZaloUserProfile? profile = null;
        ZaloFriendOutcome failure = ZaloFriendOutcome.Ok;
        try
        {
            if (isFind)
            {
                profile = await _api.FindUserByPhoneAsync(session, request.Phone!, ct).ConfigureAwait(false);
            }
            else
            {
                await _api.SendFriendRequestAsync(session, request.ProviderUserId!, request.Greeting, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ZaloFriendErrorMap.Classify(ex);
        }

        if (failure != ZaloFriendOutcome.Ok)
        {
            await this.FinishFailureAsync(command, isFind, failure).ConfigureAwait(false);
            return;
        }

        if (!isFind)
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.Sent, null, null, ConnectorCommandState.Succeeded, new FriendCommandResultPayload("sent")).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrEmpty(profile?.Uid))
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.NotFound, null, null, ConnectorCommandState.Succeeded, new FriendCommandResultPayload("not_found")).ConfigureAwait(false);
            return;
        }

        string? name = string.IsNullOrWhiteSpace(profile.DisplayName) ? null : profile.DisplayName;
        await this.FinishAsync(command, ChannelFriendRequestStatus.Found, profile.Uid, null, ConnectorCommandState.Succeeded, new FriendCommandResultPayload("found", name)).ConfigureAwait(false);
    }

    private async Task FinishFailureAsync(ConnectorCommandRecord command, bool isFind, ZaloFriendOutcome failure)
    {
        if (failure == ZaloFriendOutcome.NotFound && isFind)
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.NotFound, null, null, ConnectorCommandState.Succeeded, new FriendCommandResultPayload("not_found")).ConfigureAwait(false);
            return;
        }

        string code = ZaloFriendErrorMap.ErrorCode(failure);
        ChannelFriendRequestStatus status = failure == ZaloFriendOutcome.Blocked ? ChannelFriendRequestStatus.Blocked : ChannelFriendRequestStatus.Failed;
        await this.FinishAsync(
            command,
            status,
            null,
            code,
            ConnectorCommandState.Failed,
            new FriendCommandResultPayload(status == ChannelFriendRequestStatus.Blocked ? "blocked" : "failed", null, code)).ConfigureAwait(false);
    }

    private async Task RefuseAsync(
        ConnectorCommandRecord command,
        ConnectorCommandState state,
        string resultStatus,
        string code,
        ChannelFriendRequestStatus? rowStatus = ChannelFriendRequestStatus.Failed)
    {
        if (rowStatus is { } status)
        {
            _ = await _friends
                .SetOutcomeAsync(command.OrganizationId, command.Id, status, null, code, _time.GetUtcNow(), CancellationToken.None)
                .ConfigureAwait(false);
        }

        await this.WriteAsync(command, state, new FriendCommandResultPayload(resultStatus, null, code)).ConfigureAwait(false);
        _logger.FriendCommandRefused(command.Id, command.Kind, code);
    }

    private async Task FinishAsync(
        ConnectorCommandRecord command,
        ChannelFriendRequestStatus status,
        string? providerUserId,
        string? errorCode,
        ConnectorCommandState state,
        FriendCommandResultPayload result)
    {
        _ = await _friends
            .SetOutcomeAsync(command.OrganizationId, command.Id, status, providerUserId, errorCode, _time.GetUtcNow(), CancellationToken.None)
            .ConfigureAwait(false);
        await this.WriteAsync(command, state, result).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, status);
    }

    private Task WriteAsync(ConnectorCommandRecord command, ConnectorCommandState state, FriendCommandResultPayload result)
        => _commands.UpdateConnectorCommandAsync(
            command.OrganizationId,
            command.Id,
            state,
            JsonSerializer.Serialize(result, OmnichannelPayloadJsonContext.Default.FriendCommandResultPayload),
            CancellationToken.None);
}
