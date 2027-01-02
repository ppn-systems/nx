// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Polls;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Sends one vote, one end or one create of a poll that an agent asked for. The call that changes something at Zalo is made at
/// most once for a command: the ledger notes that it is about to leave, and nothing that was noted is sent again. No log line
/// carries a question, an option, a choice, a name or the poll id.
/// </summary>
internal sealed class ZaloPollActionCommandHandler
{
    private readonly IChannelPollStore _polls;
    private readonly IChannelPollActionStore _actions;
    private readonly ZaloCommandResultWriter _results;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly ZaloAccountThrottle _throttle;
    private readonly ZaloPollTurns _turns;
    private readonly TimeSpan _callTimeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public ZaloPollActionCommandHandler(
        IConnectorCommandStore commands,
        IChannelPollStore polls,
        IChannelPollActionStore actions,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        ZaloAccountThrottle throttle,
        ZaloPollTurns turns,
        TimeSpan callTimeout,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(polls);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _polls = polls;
        _actions = actions;
        _results = new ZaloCommandResultWriter(commands, logger);
        _api = api;
        _sessions = sessions;
        _throttle = throttle;
        _turns = turns;
        _callTimeout = callTimeout;
        _time = time;
        _logger = logger;
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        ChannelPollActionRecord? row = await _actions.GetAsync(command.OrganizationId, command.Id, ct).ConfigureAwait(false);
        if (row is null)
        {
            await this.WriteCommandAsync(command, ConnectorCommandState.Failed, ConnectorCommandReasons.InvalidRequest, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // Ended already, by the Host's expiry: nothing is sent, and the command says so too.
        if (row.Status != ChannelPollActionStatus.Pending)
        {
            await this.WriteCommandAsync(command, ConnectorCommandState.Failed, ConnectorCommandReasons.Ended, CancellationToken.None).ConfigureAwait(false);
            return;
        }

        // Noted as leaving by an earlier run: it may have arrived, so it is not sent again.
        if (row.StartedAt is not null)
        {
            await this.FinishAsync(command, ChannelPollActionStatus.Unknown, null, ct).ConfigureAwait(false);
            return;
        }

        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await this.FinishAsync(command, ChannelPollActionStatus.Expired, null, ct).ConfigureAwait(false);
            return;
        }

        bool creates = command.Kind == ConnectorCommandKind.CreateConversationPoll;
        PollCreateRequest? create = creates ? ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.PollCreateRequest) : null;
        PollChoiceRequest? choice = creates ? null : ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.PollChoiceRequest);
        if (!(IsComplete(create) || IsComplete(choice)) || command.ChannelAccountId is not { } accountId)
        {
            await this.FinishAsync(command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
            return;
        }

        ZaloPollTurns.AccountTurn turn = _turns.For(accountId);
        if (!await ZaloPollTurns.WaitAsync(turn, this.LatestStart(command), _time, ct).ConfigureAwait(false))
        {
            await this.FinishAsync(command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
            return;
        }

        try
        {
            ZaloSession? session = _sessions?.GetSession(accountId);
            if (session is null || _throttle.IsBlocked(accountId, _time.GetUtcNow(), out _) || _time.GetUtcNow() > this.LatestStart(command))
            {
                await this.FinishAsync(command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
                return;
            }

            // Nothing was asked of Zalo yet: after a stop the command goes back to pending.
            ct.ThrowIfCancellationRequested();
            if (create is not null)
            {
                await this.CreateAsync(new Act(command, row, accountId, session, turn), create, ct).ConfigureAwait(false);
                return;
            }

            ChoiceAct act = new(command, row, choice!, accountId, session, turn);
            if (command.Kind == ConnectorCommandKind.VoteConversationPoll)
            {
                await this.VoteAsync(act, ct).ConfigureAwait(false);
            }
            else
            {
                await this.EndAsync(act, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = turn.Gate.Release();
        }
    }

    private async Task VoteAsync(ChoiceAct act, CancellationToken ct)
    {
        ChannelPollSnapshot? before = await this.ReadFirstAsync(act, ct).ConfigureAwait(false);
        if (before is null)
        {
            return;
        }

        if (before.IsClosed || Differs(before, act.Request))
        {
            await this.StoreAsync(act, before, ct).ConfigureAwait(false);
            await this.FinishAsync(act.Command, ChannelPollActionStatus.Changed, null, ct).ConfigureAwait(false);
            return;
        }

        if (!await this.MarkStartedAsync(act, ct).ConfigureAwait(false))
        {
            return;
        }

        long[] wish = [.. act.Request.Wish];
        (ZaloPollDetail? answer, ChannelPollActionStatus? failed) = await this
            .CallOnceAsync(act, call => _api.VotePollAsync(act.Session, act.Request.ProviderPollId, wish, call), ct)
            .ConfigureAwait(false);
        if (failed is { } status)
        {
            await this.FinishAsync(act.Command, status, null, ct).ConfigureAwait(false);
            return;
        }

        // The answer of a vote says what the counts and the choice are now; everything else stays as the read just before it.
        ChannelPollSnapshot? after = this.Snapshot(act, answer);
        if (after is not null && SameOptions(before, after))
        {
            bool done = Holds(after, wish);
            ChannelPollSnapshot counted = before with
            {
                OptionCounts = InOrderOf(before, after, after.OptionCounts),
                OptionChosen = InOrderOf(before, after, after.OptionChosen),
                VotedByMemberId = done ? act.Row.RequestedByMemberId.Value : null,
                ReadStartedAt = after.ReadStartedAt,
            };
            await this.StoreAsync(act, counted, ct).ConfigureAwait(false);
            if (done)
            {
                await this.FinishAsync(act.Command, ChannelPollActionStatus.Done, null, ct).ConfigureAwait(false);
                return;
            }
        }

        ChannelPollSnapshot? again = await this.ReadAgainAsync(act, ct).ConfigureAwait(false);
        bool holds = again is not null && SameOptions(before, again) && Holds(again, wish);
        if (again is not null)
        {
            await this.StoreAsync(act, holds ? again with { VotedByMemberId = act.Row.RequestedByMemberId.Value } : again, ct).ConfigureAwait(false);
        }

        await this.FinishAsync(act.Command, holds ? ChannelPollActionStatus.Done : ChannelPollActionStatus.Unknown, null, ct).ConfigureAwait(false);
    }

    private async Task EndAsync(ChoiceAct act, CancellationToken ct)
    {
        ChannelPollSnapshot? before = await this.ReadFirstAsync(act, ct).ConfigureAwait(false);
        if (before is null)
        {
            return;
        }

        if (before.IsClosed || !before.IsOwn)
        {
            await this.StoreAsync(act, before, ct).ConfigureAwait(false);
            await this.FinishAsync(act.Command, before.IsClosed ? ChannelPollActionStatus.Done : ChannelPollActionStatus.Refused, null, ct).ConfigureAwait(false);
            return;
        }

        if (!await this.MarkStartedAsync(act, ct).ConfigureAwait(false))
        {
            return;
        }

        (bool _, ChannelPollActionStatus? failed) = await this
            .CallOnceAsync(
                act,
                async call =>
                {
                    await _api.LockPollAsync(act.Session, act.Request.ProviderPollId, call).ConfigureAwait(false);
                    return true;
                },
                ct)
            .ConfigureAwait(false);
        if (failed is { } status)
        {
            await this.FinishAsync(act.Command, status, null, ct).ConfigureAwait(false);
            return;
        }

        // The end call has no answer of its own: only a read that says "closed" proves it.
        ChannelPollSnapshot? after = await this.ReadAgainAsync(act, ct).ConfigureAwait(false);
        if (after is not null)
        {
            await this.StoreAsync(act, after, ct).ConfigureAwait(false);
        }

        await this.FinishAsync(act.Command, after is { IsClosed: true } ? ChannelPollActionStatus.Done : ChannelPollActionStatus.Unknown, null, ct)
            .ConfigureAwait(false);
    }

    private async Task CreateAsync(Act act, PollCreateRequest request, CancellationToken ct)
    {
        if (!await this.MarkStartedAsync(act, ct).ConfigureAwait(false))
        {
            return;
        }

        // Every option is passed: the package's own defaults would let members add options.
        ZaloPollCreateOptions options = new(
            request.Question!,
            [.. request.Options],
            ExpiredTime: 0,
            AllowMultiChoices: request.Multiple,
            AllowAddNewOption: false,
            HideVotePreview: false,
            IsAnonymous: request.Anonymous);
        (ZaloPollDetail? answer, ChannelPollActionStatus? failed) = await this
            .CallOnceAsync(act, call => _api.CreatePollAsync(act.Session, request.ThreadId!, options, call), ct)
            .ConfigureAwait(false);

        // The card of the new poll comes from the group, never from this answer.
        await this.FinishAsync(act.Command, failed ?? ChannelPollActionStatus.Done, answer is { PollId: > 0 } made ? made.PollId : null, ct)
            .ConfigureAwait(false);
    }

    // The read before a vote or an end. Null once the command was ended here: nothing left that changes anything.
    private async Task<ChannelPollSnapshot?> ReadFirstAsync(ChoiceAct act, CancellationToken ct)
    {
        act.Turn.NextStart = _time.GetUtcNow() + ZaloPollReadCommandHandler.MinCallSpacing;
        ZaloPollDetail detail;
        try
        {
            detail = await ProviderCall
                .ReadAsync(_callTimeout, _time, call => _api.GetPollDetailAsync(act.Session, act.Request.ProviderPollId, call), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or HttpRequestException or TimeoutException or IOException or ProviderCallTimedOutException
            or InvalidOperationException or FormatException or OverflowException or JsonException)
        {
            if (ZaloAccountThrottle.LooksLikeBlock(ex))
            {
                _ = _throttle.RegisterBlock(act.AccountId, _time.GetUtcNow());
            }

            _logger.CommandProviderFailed(ErrorDescription.Of(ex), act.Command.Id);
            await this.FinishAsync(act.Command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
            return null;
        }

        ChannelPollSnapshot? snapshot = this.Snapshot(act, detail);
        if (snapshot is null)
        {
            await this.FinishAsync(act.Command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
        }

        return snapshot;
    }

    // The read after an act. Whatever happens here leaves the outcome as it was.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "After an act nothing may escape: an unreadable answer only leaves the outcome unknown.")]
    private async Task<ChannelPollSnapshot?> ReadAgainAsync(ChoiceAct act, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || _time.GetUtcNow() > this.LatestStart(act.Command))
        {
            return null;
        }

        act.Turn.NextStart = _time.GetUtcNow() + ZaloPollReadCommandHandler.MinCallSpacing;
        try
        {
            ZaloPollDetail detail = await ProviderCall
                .ReadAsync(_callTimeout, _time, call => _api.GetPollDetailAsync(act.Session, act.Request.ProviderPollId, call), ct)
                .ConfigureAwait(false);
            return this.Snapshot(act, detail);
        }
        catch (Exception ex)
        {
            _logger.CommandProviderFailed(ErrorDescription.Of(ex), act.Command.Id);
            return null;
        }
    }

    // False when the act may not be sent: the command was ended here, or goes back to pending after a stop.
    private async Task<bool> MarkStartedAsync(Act act, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_time.GetUtcNow() > this.LatestStart(act.Command))
        {
            await this.FinishAsync(act.Command, ChannelPollActionStatus.NotStarted, null, ct).ConfigureAwait(false);
            return false;
        }

        bool marked = false;
        await StopBoundedWrite.RunAsync(
            async write => marked = await _actions.MarkStartedAsync(act.Command.OrganizationId, act.Command.Id, _time.GetUtcNow(), write).ConfigureAwait(false),
            _time,
            ct).ConfigureAwait(false);
        if (!marked)
        {
            await this.WriteCommandAsync(act.Command, ConnectorCommandState.Failed, ConnectorCommandReasons.Ended, CancellationToken.None).ConfigureAwait(false);
        }

        return marked;
    }

    // The one call that changes something. Nothing is thrown out of here, a stop included.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Once the act may have left, every failure is an outcome; an exception would give the command back.")]
    private async Task<(T? Answer, ChannelPollActionStatus? Failed)> CallOnceAsync<T>(Act act, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        try
        {
            T answer = await ProviderCall.RunAsync(_callTimeout, _time, call, ct).ConfigureAwait(false);
            _throttle.Clear(act.AccountId);
            return (answer, null);
        }
        catch (ProviderCallNotStartedException)
        {
            return (default, ChannelPollActionStatus.NotStarted);
        }
        catch (Exception ex)
        {
            _logger.CommandProviderFailed(ErrorDescription.Of(ex), act.Command.Id);
            if (NeverConnected(ex))
            {
                return (default, ChannelPollActionStatus.NotStarted);
            }

            if (ZaloAccountThrottle.LooksLikeBlock(ex))
            {
                _ = _throttle.RegisterBlock(act.AccountId, _time.GetUtcNow());
                return (default, ChannelPollActionStatus.Blocked);
            }

            // Only an error code of the provider says it did nothing; an HTTP status, a timeout or an unreadable answer does not.
            return (default, ex is ZaloApiException { Code: not null } ? ChannelPollActionStatus.Refused : ChannelPollActionStatus.Unknown);
        }
    }

    private static bool NeverConnected(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError })
            {
                return true;
            }
        }

        return false;
    }

    private ChannelPollSnapshot? Snapshot(ChoiceAct act, ZaloPollDetail? detail)
        => ZaloPollReadCommandHandler.ToSnapshot(detail, act.Request.ProviderPollId, act.Session.Uid, _time.GetUtcNow());

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A lost write of what a read said must not change the outcome of the act.")]
    private async Task StoreAsync(ChoiceAct act, ChannelPollSnapshot snapshot, CancellationToken ct)
    {
        try
        {
            await StopBoundedWrite.RunAsync(
                write => _polls.ApplySnapshotAsync(act.Command.OrganizationId, act.Request.ConversationId, act.Request.Seq, snapshot, write),
                _time,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), act.Command.Id);
        }
    }

    // The ledger first, then the command: its change is what tells the Host to look. Nothing is thrown: after a lost write the
    // command stays running, and the Host's expiry ends it.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A lost write leaves the act to expire; an exception would give the command back.")]
    private async Task FinishAsync(ConnectorCommandRecord command, ChannelPollActionStatus status, long? providerPollId, CancellationToken ct)
    {
        try
        {
            await StopBoundedWrite.RunAsync(
                async write =>
                {
                    _ = await _actions.FinishAsync(command.OrganizationId, command.Id, status, providerPollId, _time.GetUtcNow(), write).ConfigureAwait(false);
                    await this.WriteCommandAsync(
                        command,
                        status == ChannelPollActionStatus.Done ? ConnectorCommandState.Succeeded : ConnectorCommandState.Failed,
                        ReasonOf(status),
                        write).ConfigureAwait(false);
                },
                _time,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.CommandCrashed(ErrorDescription.Of(ex), command.Id);
        }
    }

    // Overwrites the request, so a create's question and options do not stay in the command.
    private Task WriteCommandAsync(ConnectorCommandRecord command, ConnectorCommandState state, string? reason, CancellationToken ct)
        => _results.FinishWithinAsync(command, state, state == ConnectorCommandState.Succeeded
            ? ConnectorCommandResultPayload.Of(ConnectorCommandStatuses.Ok) with { Reason = reason }
            : ConnectorCommandResultPayload.Failed(reason), ct);

    private static string? ReasonOf(ChannelPollActionStatus status) => status switch
    {
        ChannelPollActionStatus.Done => null,
        ChannelPollActionStatus.Refused => ConnectorCommandReasons.Refused,
        ChannelPollActionStatus.Blocked => ConnectorCommandReasons.ProviderThrottled,
        ChannelPollActionStatus.Expired => ConnectorCommandReasons.Expired,
        ChannelPollActionStatus.NotStarted => ConnectorCommandReasons.NotStarted,
        ChannelPollActionStatus.Changed => ConnectorCommandReasons.Changed,
        ChannelPollActionStatus.Pending or ChannelPollActionStatus.Unknown or _ => ConnectorCommandReasons.Unknown,
    };

    // A call has to end before the command expires, so it may not start later than one call limit before that.
    private DateTimeOffset LatestStart(ConnectorCommandRecord command) => command.ExpiresAt - _callTimeout;

    private static bool IsComplete(PollCreateRequest? request)
        => request is not null
            && request.ConversationId != Guid.Empty
            && !string.IsNullOrEmpty(request.ThreadId)
            && !string.IsNullOrEmpty(request.Question)
            && request.Options is { Count: > 1 };

    private static bool IsComplete(PollChoiceRequest? request)
        => request is { ProviderPollId: > 0, Seq: > 0 } && request.ConversationId != Guid.Empty;

    // Whether the poll is no longer what the agent saw: its options or the account's choice.
    private static bool Differs(ChannelPollSnapshot poll, PollChoiceRequest seen)
    {
        if (poll.OptionsCut || poll.OptionIds.Count != seen.OptionIds.Count || seen.Chosen.Count != seen.OptionIds.Count)
        {
            return true;
        }

        for (int i = 0; i < seen.OptionIds.Count; i++)
        {
            int at = IndexOf(poll.OptionIds, seen.OptionIds[i]);
            if (at < 0 || poll.OptionChosen[at] != seen.Chosen[i])
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameOptions(ChannelPollSnapshot left, ChannelPollSnapshot right)
        => !right.OptionsCut && left.OptionIds.Count == right.OptionIds.Count && left.OptionIds.All(id => IndexOf(right.OptionIds, id) >= 0);

    private static bool Holds(ChannelPollSnapshot poll, long[] wish)
    {
        HashSet<long> chosen = [.. poll.OptionIds.Where((_, i) => poll.OptionChosen[i])];
        return chosen.SetEquals(wish);
    }

    private static T[] InOrderOf<T>(ChannelPollSnapshot order, ChannelPollSnapshot from, IReadOnlyList<T> values)
        => [.. order.OptionIds.Select(id => values[IndexOf(from.OptionIds, id)])];

    private static int IndexOf(IReadOnlyList<long> ids, long id)
    {
        for (int i = 0; i < ids.Count; i++)
        {
            if (ids[i] == id)
            {
                return i;
            }
        }

        return -1;
    }

    private record Act(
        ConnectorCommandRecord Command,
        ChannelPollActionRecord Row,
        Guid AccountId,
        ZaloSession Session,
        ZaloPollTurns.AccountTurn Turn);

    // A vote or an end: what the agent saw of the poll.
    private sealed record ChoiceAct(
        ConnectorCommandRecord Command,
        ChannelPollActionRecord Row,
        PollChoiceRequest Request,
        Guid AccountId,
        ZaloSession Session,
        ZaloPollTurns.AccountTurn Turn) : Act(Command, Row, AccountId, Session, Turn);
}
