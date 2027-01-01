// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Friends;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Runs one friend lookup, friend request or answer command: at most one provider call, never retried. The command result and every log line
/// carry ids and short codes only; the phone, the provider user id, the greeting and provider text are never copied out.
/// The commands of one channel account run one after another, so the outcome of a block is on record before the next one
/// asks whether the account is paused.
/// </summary>
internal sealed class ZaloFriendCommandHandler
{
    private readonly IChannelFriendRequestStore _friends;
    private readonly IConnectorCommandStore _commands;
    private readonly IChannelFriendInviteStore? _invites;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();

    // Blocks whose row could not be written (the write failed, or the Host had already expired the row): they pause too.
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _unrecordedBlocks = new();

    public ZaloFriendCommandHandler(
        IChannelFriendRequestStore friends,
        IConnectorCommandStore commands,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        TimeProvider time,
        ILogger logger,
        TimeSpan? callTimeout = null,
        IChannelFriendInviteStore? invites = null)
    {
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _friends = friends;
        _commands = commands;
        _invites = invites;
        _api = api;
        _sessions = sessions;
        _time = time;
        _logger = logger;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    private enum FriendCommandMode
    {
        Find,
        Send,
        Undo,
        Accept,
        Decline,
    }

    public Task FindAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendCommandMode.Find, ct);

    public Task SendAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendCommandMode.Send, ct);

    public Task UndoAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendCommandMode.Undo, ct);

    /// <summary>Accepts one received friend request: one provider call, never repeated.</summary>
    public Task AcceptAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendCommandMode.Accept, ct);

    /// <summary>Declines one received friend request: one provider call, never repeated.</summary>
    public Task DeclineAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendCommandMode.Decline, ct);

    private async Task RunAsync(ConnectorCommandRecord command, FriendCommandMode mode, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } account)
        {
            await this.RunAloneAsync(command, mode, ct).ConfigureAwait(false);
            return;
        }

        // A stop while waiting cancels here: nothing was asked of Zalo, so the command goes back to pending.
        SemaphoreSlim gate = _accountGates.GetOrAdd(account, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (mode is FriendCommandMode.Accept or FriendCommandMode.Decline)
            {
                await this.AnswerAloneAsync(command, mode, account, ct).ConfigureAwait(false);
            }
            else
            {
                await this.RunAloneAsync(command, mode, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    // Reads the clock, the row and the pause only now: all of them may have changed while the command waited.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the write raised, the provider call succeeded.")]
    private async Task RunAloneAsync(ConnectorCommandRecord command, FriendCommandMode mode, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (command.ExpiresAt <= now)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Expired, ConnectorCommandStatuses.Expired, ConnectorCommandReasons.Expired).ConfigureAwait(false);
            return;
        }

        FriendCommandRequest? request = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.FriendCommandRequest);
        bool valid = request is not null
            && command.ChannelAccountId is not null
            && (mode == FriendCommandMode.Find ? !string.IsNullOrEmpty(request.Phone) : !string.IsNullOrEmpty(request.ProviderUserId));
        if (!valid || request is null || command.ChannelAccountId is not { } accountId)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ChannelFriendRequestRecord? row = await _friends.GetAsync(command.OrganizationId, command.Id, ct).ConfigureAwait(false);
        if (row is null
            || row.ChannelAccountId != accountId
            || row.Status != ChannelFriendRequestStatus.Pending
            || row.Kind != ExpectedKind(mode))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        if (mode == FriendCommandMode.Undo && !await this.TargetStillSentAsync(command, row, accountId, request.ProviderUserId!, ct).ConfigureAwait(false))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(command.OrganizationId, accountId, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (this.IsPaused(accountId, streak, now))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.AccountPaused).ConfigureAwait(false);
            return;
        }

        ZaloSession? session = _sessions?.GetSession(accountId);
        if (session is null)
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.AccountNotActive).ConfigureAwait(false);
            return;
        }

        bool called = false;
        bool answered = false;
        try
        {
            await this.CallAndRecordAsync(command, mode, request, session, () => called = true, () => answered = true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (answered)
        {
            // Zalo did what was asked and the outcome could not be written: "failed" would invite a second request.
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            _logger.CommandOutcomeUnknown(command.Id, command.Kind);
        }
        catch (OperationCanceledException) when (called && ct.IsCancellationRequested)
        {
            // The contract has no "not known" outcome: the row stays pending and the Host expires it, and it is never made again.
            _logger.CommandOutcomeUnknown(command.Id, command.Kind);
        }
    }

    // The one provider call of a command and the writes of its outcome; <paramref name="calling"/> runs just before the call leaves,
    // <paramref name="answered"/> once Zalo has done what was asked.
    private async Task CallAndRecordAsync(
        ConnectorCommandRecord command,
        FriendCommandMode mode,
        FriendCommandRequest request,
        ZaloSession session,
        Action calling,
        Action answered,
        CancellationToken ct)
    {
        ZaloUserProfile? profile = null;
        ZaloFriendOutcome failure = ZaloFriendOutcome.Ok;
        try
        {
            profile = await ProviderCall.RunAsync(
                _callTimeout,
                _time,
                async call =>
                {
                    calling();
                    switch (mode)
                    {
                        case FriendCommandMode.Find:
                            return await _api.FindUserByPhoneAsync(session, request.Phone!, call).ConfigureAwait(false);
                        case FriendCommandMode.Send:
                            await _api.SendFriendRequestAsync(session, request.ProviderUserId!, request.Greeting, call).ConfigureAwait(false);
                            return null;
                        case FriendCommandMode.Undo:
                        case FriendCommandMode.Accept:
                        case FriendCommandMode.Decline:
                        default:
                            await _api.UndoFriendRequestAsync(session, request.ProviderUserId!, call).ConfigureAwait(false);
                            return null;
                    }
                },
                ct).ConfigureAwait(false);
        }
        catch (ProviderCallTimedOutException) when (mode != FriendCommandMode.Find)
        {
            // Zalo may have taken the request or the undo: the row stays pending, as after a stop, and the call is never made again.
            _logger.CommandOutcomeUnknown(command.Id, command.Kind);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ZaloFriendErrorMap.Classify(ex);

            // The other outcomes name their cause; these two also swallow a broken session or a defect.
            if (failure is ZaloFriendOutcome.Rejected or ZaloFriendOutcome.Transient)
            {
                _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
            }
        }

        // A lookup that found nobody is an answer too.
        if (failure == ZaloFriendOutcome.Ok || (failure == ZaloFriendOutcome.NotFound && mode == FriendCommandMode.Find))
        {
            answered();
        }

        if (failure != ZaloFriendOutcome.Ok)
        {
            await this.FinishFailureAsync(command, mode == FriendCommandMode.Find, failure, ct).ConfigureAwait(false);
            return;
        }

        if (mode == FriendCommandMode.Undo)
        {
            await this.FinishUndoAsync(command, ct).ConfigureAwait(false);
            return;
        }

        if (mode == FriendCommandMode.Send)
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.Sent, null, null, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.Sent), ct).ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrEmpty(profile?.Uid))
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.NotFound, null, null, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.NotFound), ct).ConfigureAwait(false);
            return;
        }

        string? name = string.IsNullOrWhiteSpace(profile.DisplayName) ? null : profile.DisplayName;
        await this.FinishAsync(command, ChannelFriendRequestStatus.Found, profile.Uid, null, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.Found) with { DisplayName = name }, ct).ConfigureAwait(false);
    }

    // One answer of a received friend request. Every way out writes the ledger row and gives the card back or closes it.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the call or the write raised, the outcome is recorded as not known and the call is not made again.")]
    private async Task AnswerAloneAsync(ConnectorCommandRecord command, FriendCommandMode mode, Guid accountId, CancellationToken ct)
    {
        if (_invites is not { } invites)
        {
            await this.WriteAsync(command, ConnectorCommandState.Failed, FriendCommandResultPayload.Failed(ConnectorCommandReasons.UnsupportedCommand), ct).ConfigureAwait(false);
            return;
        }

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
            || row.Kind != (mode == FriendCommandMode.Accept ? ChannelFriendRequestKind.Accept : ChannelFriendRequestKind.Decline))
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(command.OrganizationId, accountId, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (this.IsPaused(accountId, streak, now))
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.AccountPaused).ConfigureAwait(false);
            return;
        }

        if (_sessions?.GetSession(accountId) is not { } session)
        {
            await this.RefuseAnswerAsync(command, ConnectorCommandReasons.AccountNotActive).ConfigureAwait(false);
            return;
        }

        switch (await invites.MarkStartedAsync(command.OrganizationId, command.Id, now, ct).ConfigureAwait(false))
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
                    if (mode == FriendCommandMode.Accept)
                    {
                        await _api.AcceptFriendRequestAsync(session, request.ProviderUserId, call).ConfigureAwait(false);
                    }
                    else
                    {
                        await _api.RejectFriendRequestAsync(session, request.ProviderUserId, call).ConfigureAwait(false);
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
                _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
            }
        }

        try
        {
            await this.FinishAnswerAsync(command, mode, outcome, code, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The card stays as it is until the Host expires the answer and gives it back as not known.
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
            _logger.CommandOutcomeUnknown(command.Id, command.Kind);
        }
    }

    private async Task RefuseAnswerAsync(ConnectorCommandRecord command, string code)
    {
        if (_invites is { } invites)
        {
            await invites
                .RecordAsync(command.OrganizationId, command.Id, ChannelFriendAnswerOutcome.NotCalled, code, _time.GetUtcNow(), CancellationToken.None)
                .ConfigureAwait(false);
        }

        await this.WriteAsync(command, ConnectorCommandState.Failed, FriendCommandResultPayload.Failed(code), CancellationToken.None).ConfigureAwait(false);
        _logger.FriendCommandRefused(command.Id, command.Kind, code);
    }

    private async Task FinishAnswerAsync(
        ConnectorCommandRecord command,
        FriendCommandMode mode,
        ChannelFriendAnswerOutcome outcome,
        string? code,
        CancellationToken stop)
    {
        if (outcome == ChannelFriendAnswerOutcome.Blocked && command.ChannelAccountId is { } blockedAccount)
        {
            _unrecordedBlocks[blockedAccount] = _time.GetUtcNow();
        }

        await StopBoundedWrite.RunAsync(
            write => _invites!.RecordAsync(command.OrganizationId, command.Id, outcome, code, _time.GetUtcNow(), write),
            _time,
            stop).ConfigureAwait(false);
        if (outcome == ChannelFriendAnswerOutcome.Blocked && command.ChannelAccountId is { } recorded)
        {
            _ = _unrecordedBlocks.TryRemove(recorded, out _);
        }

        bool done = outcome == ChannelFriendAnswerOutcome.Succeeded;
        string result = done ? (mode == FriendCommandMode.Accept ? ConnectorCommandStatuses.Accepted : ConnectorCommandStatuses.Declined) : ConnectorCommandStatuses.Failed;
        await this.WriteAsync(
            command,
            done ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
            FriendCommandResultPayload.Of(result) with { ErrorCode = code },
            stop).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, done ? ChannelFriendRequestStatus.Sent : ChannelFriendRequestStatus.Failed);
    }

    private bool IsPaused(Guid accountId, ChannelFriendBlockStreak streak, DateTimeOffset now)
    {
        if (streak.LastBlockedAt is DateTimeOffset lastBlocked && now < lastBlocked + ChannelFriendRequestPolicy.PauseFor(streak.Count))
        {
            return true;
        }

        return _unrecordedBlocks.TryGetValue(accountId, out DateTimeOffset unrecorded)
            && now < unrecorded + ChannelFriendRequestPolicy.PauseFor(streak.Count + 1);
    }

    private static ChannelFriendRequestKind ExpectedKind(FriendCommandMode mode) => mode switch
    {
        FriendCommandMode.Find => ChannelFriendRequestKind.Lookup,
        FriendCommandMode.Send => ChannelFriendRequestKind.Send,
        FriendCommandMode.Undo => ChannelFriendRequestKind.Undo,
        FriendCommandMode.Accept => ChannelFriendRequestKind.Accept,
        FriendCommandMode.Decline => ChannelFriendRequestKind.Decline,
        _ => ChannelFriendRequestKind.Undo,
    };

    // The related send row must still be a Sent request of the same account and provider user, else nothing is withdrawn.
    private async Task<bool> TargetStillSentAsync(ConnectorCommandRecord command, ChannelFriendRequestRecord undoRow, Guid accountId, string providerUserId, CancellationToken ct)
    {
        if (undoRow.RelatedRequestId is not Guid targetId)
        {
            return false;
        }

        ChannelFriendRequestRecord? target = await _friends.GetAsync(command.OrganizationId, targetId, ct).ConfigureAwait(false);
        return target is not null
            && target.Kind == ChannelFriendRequestKind.Send
            && target.Status == ChannelFriendRequestStatus.Sent
            && target.ChannelAccountId == accountId
            && string.Equals(target.ProviderUserId, providerUserId, StringComparison.Ordinal);
    }

    private async Task FinishUndoAsync(ConnectorCommandRecord command, CancellationToken stop)
    {
        await StopBoundedWrite.RunAsync(
            async write => _ = await _friends.CompleteUndoAsync(command.OrganizationId, command.Id, _time.GetUtcNow(), write).ConfigureAwait(false),
            _time,
            stop).ConfigureAwait(false);
        await this.WriteAsync(command, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.Withdrawn), stop).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, ChannelFriendRequestStatus.Withdrawn);
    }

    private async Task FinishFailureAsync(ConnectorCommandRecord command, bool isFind, ZaloFriendOutcome failure, CancellationToken stop)
    {
        if (failure == ZaloFriendOutcome.NotFound && isFind)
        {
            await this.FinishAsync(command, ChannelFriendRequestStatus.NotFound, null, null, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.NotFound), stop).ConfigureAwait(false);
            return;
        }

        if (failure == ZaloFriendOutcome.Blocked && command.ChannelAccountId is { } blockedAccount)
        {
            // Held until the row says so itself (FinishAsync drops it then).
            _unrecordedBlocks[blockedAccount] = _time.GetUtcNow();
        }

        string code = ZaloFriendErrorMap.ErrorCode(failure);
        ChannelFriendRequestStatus status = failure == ZaloFriendOutcome.Blocked ? ChannelFriendRequestStatus.Blocked : ChannelFriendRequestStatus.Failed;
        await this.FinishAsync(
            command,
            status,
            null,
            code,
            ConnectorCommandState.Failed,
            status == ChannelFriendRequestStatus.Blocked
                ? FriendCommandResultPayload.Of(ConnectorCommandStatuses.Blocked) with { ErrorCode = code }
                : FriendCommandResultPayload.Failed(code),
            stop).ConfigureAwait(false);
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

        await this.WriteAsync(command, state, FriendCommandResultPayload.Of(resultStatus) with { ErrorCode = code }, CancellationToken.None).ConfigureAwait(false);
        _logger.FriendCommandRefused(command.Id, command.Kind, code);
    }

    private async Task FinishAsync(
        ConnectorCommandRecord command,
        ChannelFriendRequestStatus status,
        string? providerUserId,
        string? errorCode,
        ConnectorCommandState state,
        FriendCommandResultPayload result,
        CancellationToken stop)
    {
        bool recorded = false;
        await StopBoundedWrite.RunAsync(
            async write => recorded = await _friends
                .SetOutcomeAsync(command.OrganizationId, command.Id, status, providerUserId, errorCode, _time.GetUtcNow(), write)
                .ConfigureAwait(false),
            _time,
            stop).ConfigureAwait(false);
        if (recorded && status == ChannelFriendRequestStatus.Blocked && command.ChannelAccountId is { } accountId)
        {
            _ = _unrecordedBlocks.TryRemove(accountId, out _);
        }

        await this.WriteAsync(command, state, result, stop).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, status);
    }

    private Task WriteAsync(ConnectorCommandRecord command, ConnectorCommandState state, FriendCommandResultPayload result, CancellationToken stop)
        => StopBoundedWrite.RunAsync(
            write => _commands.UpdateConnectorCommandAsync(
                command.OrganizationId,
                command.Id,
                state,
                JsonSerializer.Serialize(result, ConnectorCommandJsonContext.Default.FriendCommandResultPayload),
                write),
            _time,
            stop);
}
