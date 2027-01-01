// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Runs the answer an agent gave to one received friend request: at most one provider call, never retried. The command result
/// and every log line carry ids and short codes only. The commands of one channel account run one after another
/// (<see cref="ZaloFriendTurns"/>).
/// </summary>
internal sealed class ZaloFriendAnswerCommandHandler
{
    private readonly IChannelFriendRequestStore _friends;
    private readonly IChannelFriendInviteStore _invites;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly ZaloFriendTurns _turns;
    private readonly ZaloCommandResultWriter _results;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;

    public ZaloFriendAnswerCommandHandler(
        IChannelFriendRequestStore friends,
        IChannelFriendInviteStore invites,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        ZaloFriendTurns turns,
        ZaloCommandResultWriter results,
        TimeProvider time,
        ILogger logger,
        TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(invites);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _friends = friends;
        _invites = invites;
        _api = api;
        _sessions = sessions;
        _turns = turns;
        _results = results;
        _time = time;
        _logger = logger;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    private enum FriendAnswerMode
    {
        Accept,
        Decline,
    }

    /// <summary>Accepts one received friend request: one provider call, never repeated.</summary>
    public Task AcceptAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendAnswerMode.Accept, ct);

    /// <summary>Declines one received friend request: one provider call, never repeated.</summary>
    public Task DeclineAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendAnswerMode.Decline, ct);

    private async Task RunAsync(ConnectorCommandRecord command, FriendAnswerMode mode, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } account)
        {
            await this.RefuseWithoutAccountAsync(command).ConfigureAwait(false);
            return;
        }

        // A stop while waiting cancels here: nothing was asked of Zalo, so the command goes back to pending.
        SemaphoreSlim gate = _turns.GateFor(account);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await this.AnswerAloneAsync(command, mode, account, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    // No card can be named without an account: the request row fails, as that of a lookup or a request does.
    private async Task RefuseWithoutAccountAsync(ConnectorCommandRecord command)
    {
        bool expired = command.ExpiresAt <= _time.GetUtcNow();
        string code = expired ? ConnectorCommandReasons.Expired : ConnectorCommandReasons.InvalidRequest;
        _ = await _friends
            .SetOutcomeAsync(command.OrganizationId, command.Id, ChannelFriendRequestStatus.Failed, null, code, _time.GetUtcNow(), CancellationToken.None)
            .ConfigureAwait(false);
        await _results.WriteFriendAsync(
            command,
            expired ? ConnectorCommandState.Expired : ConnectorCommandState.Failed,
            FriendCommandResultPayload.Of(expired ? ConnectorCommandStatuses.Expired : ConnectorCommandStatuses.Failed) with { ErrorCode = code },
            _time,
            CancellationToken.None).ConfigureAwait(false);
        _logger.FriendCommandRefused(command.Id, command.Kind, code);
    }

    private static ChannelFriendRequestKind ExpectedKind(FriendAnswerMode mode) => mode switch
    {
        FriendAnswerMode.Accept => ChannelFriendRequestKind.Accept,
        FriendAnswerMode.Decline => ChannelFriendRequestKind.Decline,
        _ => throw new UnreachableException(),
    };

    // One answer of a received friend request. Every way out writes the ledger row and gives the card back or closes it.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the call or the write raised, the outcome is recorded as not known and the call is not made again.")]
    private async Task AnswerAloneAsync(ConnectorCommandRecord command, FriendAnswerMode mode, Guid accountId, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        // The call must end while the command still lives: the Host gives an expired answer back to the agents.
        if (command.ExpiresAt - now <= _callTimeout)
        {
            await this.RefuseAnswerAsync(command, ChannelFriendRequestPolicy.ExpiredErrorCode).ConfigureAwait(false);
            return;
        }

        FriendCommandRequest? request = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest);
        ChannelFriendRequestRecord? row = await _friends.GetAsync(command.OrganizationId, command.Id, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(request?.ProviderUserId)
            || row is null
            || row.ChannelAccountId != accountId
            || row.Status != ChannelFriendRequestStatus.Pending
            || row.Kind != ExpectedKind(mode))
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(command.OrganizationId, accountId, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (_turns.IsPaused(accountId, streak, now))
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.AccountPaused).ConfigureAwait(false);
            return;
        }

        if (_sessions?.GetSession(accountId) is not { } session)
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.AccountNotActive).ConfigureAwait(false);
            return;
        }

        switch (await _invites.MarkStartedAsync(command.OrganizationId, command.Id, now, ct).ConfigureAwait(false))
        {
            case ChannelFriendAnswerStart.Marked:
                break;
            case ChannelFriendAnswerStart.AlreadyStarted:
                // Handed out twice: the first run may have sent it, so it is not sent and not known.
                await this.FinishAnswerAsync(command, mode, ChannelFriendAnswerOutcome.Unknown, ConnectorCommandReasons.Unknown, ct).ConfigureAwait(false);
                return;
            case ChannelFriendAnswerStart.Superseded:
            default:
                await this.RefuseAnswerAsync(command, ConnectorCommandReasons.Superseded).ConfigureAwait(false);
                return;
        }

        ChannelFriendAnswerOutcome outcome = ChannelFriendAnswerOutcome.Succeeded;
        string? code = null;
        try
        {
            _ = await ProviderCall.RunAsync(
                _callTimeout,
                _time,
                async call =>
                {
                    switch (mode)
                    {
                        case FriendAnswerMode.Accept:
                            await _api.AcceptFriendRequestAsync(session, request.ProviderUserId, call).ConfigureAwait(false);
                            break;
                        case FriendAnswerMode.Decline:
                            await _api.RejectFriendRequestAsync(session, request.ProviderUserId, call).ConfigureAwait(false);
                            break;
                        default:
                            throw new UnreachableException();
                    }

                    return true;
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            (outcome, code) = ZaloFriendErrorMap.ClassifyAnswer(ex);
            if (outcome != ChannelFriendAnswerOutcome.Blocked)
            {
                _results.ReportProviderFailure(command, ex);
            }
        }

        try
        {
            await this.FinishAnswerAsync(command, mode, outcome, code, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The card stays as it is until the Host expires the answer and gives it back as not known.
            _results.ReportUnrecorded(command, ex);
        }
    }

    private async Task RefuseAnswerAsync(ConnectorCommandRecord command, string code)
    {
        await _invites
            .RecordAsync(command.OrganizationId, command.Id, ChannelFriendAnswerOutcome.NotCalled, code, _time.GetUtcNow(), CancellationToken.None)
            .ConfigureAwait(false);
        await _results.WriteFriendAsync(command, ConnectorCommandState.Failed, FriendCommandResultPayload.Failed(code), _time, CancellationToken.None).ConfigureAwait(false);
        _logger.FriendCommandRefused(command.Id, command.Kind, code);
    }

    private async Task FinishAnswerAsync(
        ConnectorCommandRecord command,
        FriendAnswerMode mode,
        ChannelFriendAnswerOutcome outcome,
        string? code,
        CancellationToken stop)
    {
        if (outcome == ChannelFriendAnswerOutcome.Blocked && command.ChannelAccountId is { } blockedAccount)
        {
            _turns.BlockFound(blockedAccount, _time.GetUtcNow());
        }

        await StopBoundedWrite.RunAsync(
            write => _invites.RecordAsync(command.OrganizationId, command.Id, outcome, code, _time.GetUtcNow(), write),
            _time,
            stop).ConfigureAwait(false);
        if (outcome == ChannelFriendAnswerOutcome.Blocked && command.ChannelAccountId is { } recorded)
        {
            _turns.BlockRecorded(recorded);
        }

        bool done = outcome == ChannelFriendAnswerOutcome.Succeeded;
        string result = done ? (mode == FriendAnswerMode.Accept ? ConnectorCommandStatuses.Accepted : ConnectorCommandStatuses.Declined) : ConnectorCommandStatuses.Failed;
        await _results.WriteFriendAsync(
            command,
            done ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            FriendCommandResultPayload.Of(result) with { ErrorCode = code },
            _time,
            stop).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, done ? ChannelFriendRequestStatus.Sent : ChannelFriendRequestStatus.Failed);
    }
}
