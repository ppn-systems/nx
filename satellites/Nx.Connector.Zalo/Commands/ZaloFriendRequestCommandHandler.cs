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
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Runs one friend lookup, friend request or withdrawal command: at most one provider call, never retried. The command result
/// and every log line carry ids and short codes only; the phone, the provider user id, the greeting and provider text are
/// never copied out. The commands of one channel account run one after another (<see cref="ZaloFriendTurns"/>).
/// </summary>
internal sealed class ZaloFriendRequestCommandHandler
{
    private readonly IChannelFriendRequestStore _friends;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly ZaloFriendTurns _turns;
    private readonly ZaloCommandResultWriter _results;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;

    public ZaloFriendRequestCommandHandler(
        IChannelFriendRequestStore friends,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        ZaloFriendTurns turns,
        ZaloCommandResultWriter results,
        TimeProvider time,
        ILogger logger,
        TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(friends);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _friends = friends;
        _api = api;
        _sessions = sessions;
        _turns = turns;
        _results = results;
        _time = time;
        _logger = logger;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    private enum FriendRequestMode
    {
        Find,
        Send,
        Undo,
    }

    public Task FindAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendRequestMode.Find, ct);

    public Task SendAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendRequestMode.Send, ct);

    public Task UndoAsync(ConnectorCommandRecord command, CancellationToken ct) => this.RunAsync(command, FriendRequestMode.Undo, ct);

    private async Task RunAsync(ConnectorCommandRecord command, FriendRequestMode mode, CancellationToken ct)
    {
        if (command.ChannelAccountId is not { } account)
        {
            await this.RunAloneAsync(command, mode, ct).ConfigureAwait(false);
            return;
        }

        // A stop while waiting cancels here: nothing was asked of Zalo, so the command goes back to pending.
        SemaphoreSlim gate = _turns.GateFor(account);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await this.RunAloneAsync(command, mode, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    // Reads the clock, the row and the pause only now: all of them may have changed while the command waited.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the write raised, the provider call succeeded.")]
    private async Task RunAloneAsync(ConnectorCommandRecord command, FriendRequestMode mode, CancellationToken ct)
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
            && (mode == FriendRequestMode.Find ? !string.IsNullOrEmpty(request.Phone) : !string.IsNullOrEmpty(request.ProviderUserId));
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

        if (mode == FriendRequestMode.Undo && !await this.TargetStillSentAsync(command, row, accountId, request.ProviderUserId!, ct).ConfigureAwait(false))
        {
            await this.RefuseAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ChannelFriendBlockStreak streak = await _friends
            .GetBlockStreakAsync(command.OrganizationId, accountId, now - ChannelFriendRequestPolicy.Window, ct)
            .ConfigureAwait(false);
        if (_turns.IsPaused(accountId, streak, now))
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
            _results.ReportUnrecorded(command, ex);
        }
        catch (OperationCanceledException) when (called && ct.IsCancellationRequested)
        {
            // The contract has no "not known" outcome: the row stays pending and the Host expires it, and it is never made again.
            _results.ReportOutcomeUnknown(command);
        }
    }

    // The one provider call of a command and the writes of its outcome; <paramref name="calling"/> runs just before the call leaves,
    // <paramref name="answered"/> once Zalo has done what was asked.
    private async Task CallAndRecordAsync(
        ConnectorCommandRecord command,
        FriendRequestMode mode,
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
                        case FriendRequestMode.Find:
                            return await _api.FindUserByPhoneAsync(session, request.Phone!, call).ConfigureAwait(false);
                        case FriendRequestMode.Send:
                            await _api.SendFriendRequestAsync(session, request.ProviderUserId!, request.Greeting, call).ConfigureAwait(false);
                            return null;
                        case FriendRequestMode.Undo:
                            await _api.UndoFriendRequestAsync(session, request.ProviderUserId!, call).ConfigureAwait(false);
                            return null;
                        default:
                            throw new UnreachableException();
                    }
                },
                ct).ConfigureAwait(false);
        }
        catch (ProviderCallTimedOutException) when (mode != FriendRequestMode.Find)
        {
            // Zalo may have taken the request or the undo: the row stays pending, as after a stop, and the call is never made again.
            _results.ReportOutcomeUnknown(command);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = ZaloFriendErrorMap.Classify(ex);

            // The other outcomes name their cause; these two also swallow a broken session or a defect.
            if (failure is ZaloFriendOutcome.Rejected or ZaloFriendOutcome.Transient)
            {
                _results.ReportProviderFailure(command, ex);
            }
        }

        // A lookup that found nobody is an answer too.
        if (failure == ZaloFriendOutcome.Ok || (failure == ZaloFriendOutcome.NotFound && mode == FriendRequestMode.Find))
        {
            answered();
        }

        if (failure != ZaloFriendOutcome.Ok)
        {
            await this.FinishFailureAsync(command, mode == FriendRequestMode.Find, failure, ct).ConfigureAwait(false);
            return;
        }

        if (mode == FriendRequestMode.Undo)
        {
            await this.FinishUndoAsync(command, ct).ConfigureAwait(false);
            return;
        }

        if (mode == FriendRequestMode.Send)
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

    private static ChannelFriendRequestKind ExpectedKind(FriendRequestMode mode) => mode switch
    {
        FriendRequestMode.Find => ChannelFriendRequestKind.Lookup,
        FriendRequestMode.Send => ChannelFriendRequestKind.Send,
        FriendRequestMode.Undo => ChannelFriendRequestKind.Undo,
        _ => throw new UnreachableException(),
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
        await _results.WriteFriendAsync(command, ConnectorCommandState.Succeeded, FriendCommandResultPayload.Of(ConnectorCommandStatuses.Withdrawn), _time, stop).ConfigureAwait(false);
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
            _turns.BlockFound(blockedAccount, _time.GetUtcNow());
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
        string code)
    {
        _ = await _friends
            .SetOutcomeAsync(command.OrganizationId, command.Id, ChannelFriendRequestStatus.Failed, null, code, _time.GetUtcNow(), CancellationToken.None)
            .ConfigureAwait(false);
        await _results.WriteFriendAsync(command, state, FriendCommandResultPayload.Of(resultStatus) with { ErrorCode = code }, _time, CancellationToken.None).ConfigureAwait(false);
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
            _turns.BlockRecorded(accountId);
        }

        await _results.WriteFriendAsync(command, state, result, _time, stop).ConfigureAwait(false);
        _logger.FriendCommandFinished(command.Id, command.Kind, status);
    }
}
