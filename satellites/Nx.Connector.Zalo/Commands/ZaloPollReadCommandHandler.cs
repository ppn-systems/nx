// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Polls;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Reads the results of one poll because an agent asked. Reads of one account wait for their turn and start at least
/// <see cref="MinCallSpacing"/> apart. The result is a code only, and no log line carries a question, an option, a name or the
/// poll id.
/// </summary>
internal sealed class ZaloPollReadCommandHandler
{
    /// <summary>Minimum spacing of poll reads per account.</summary>
    internal static readonly TimeSpan MinCallSpacing = TimeSpan.FromSeconds(3);

    // Below this the number is seconds, from it on milliseconds.
    private const long FirstMillisecondTime = 100_000_000_000;

    private const long LastMillisecondTime = 253_402_300_799_999;

    private readonly IChannelPollStore _polls;
    private readonly ZaloCommandResultWriter _results;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly ZaloAccountThrottle _throttle;
    private readonly TimeSpan _callTimeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ZaloPollTurns _turns;

    public ZaloPollReadCommandHandler(
        IConnectorCommandStore commands,
        IChannelPollStore polls,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        ZaloAccountThrottle throttle,
        TimeSpan callTimeout,
        TimeProvider time,
        ILogger logger,
        ZaloPollTurns? turns = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(polls);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _polls = polls;
        _results = new ZaloCommandResultWriter(commands, logger);
        _api = api;
        _sessions = sessions;
        _throttle = throttle;
        _callTimeout = callTimeout;
        _time = time;
        _logger = logger;
        _turns = turns ?? new ZaloPollTurns();
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a cancelled call raised, the stop ended the read.")]
    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ExpiresAt <= _time.GetUtcNow())
        {
            await this.FinishAsync(command, ConnectorCommandState.Expired, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.Expired).ConfigureAwait(false);
            return;
        }

        PollReadRequest? request = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.PollReadRequest);
        if (request is not { ProviderPollId: > 0, Seq: > 0 }
            || request.ConversationId == Guid.Empty
            || command.ChannelAccountId is not { } accountId)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        ZaloPollTurns.AccountTurn turn = _turns.For(accountId);

        // The call has to end before the command expires, so it may not start later than one call limit before that.
        DateTimeOffset latestStart = command.ExpiresAt - _callTimeout;
        if (!await ZaloPollTurns.WaitAsync(turn, latestStart, _time, ct).ConfigureAwait(false))
        {
            await this.FinishAsync(command, ConnectorCommandState.Succeeded, ConnectorCommandStatuses.Throttled, ConnectorCommandReasons.AccountBusy).ConfigureAwait(false);
            return;
        }

        try
        {
            TimeSpan pause = turn.NextStart - _time.GetUtcNow();
            if (_throttle.IsBlocked(accountId, _time.GetUtcNow(), out _))
            {
                await this.FinishAsync(command, ConnectorCommandState.Succeeded, ConnectorCommandStatuses.Throttled, ConnectorCommandReasons.AccountPaused).ConfigureAwait(false);
                return;
            }

            if (pause > TimeSpan.Zero)
            {
                if (_time.GetUtcNow() + pause > latestStart)
                {
                    await this.FinishAsync(command, ConnectorCommandState.Succeeded, ConnectorCommandStatuses.Throttled, ConnectorCommandReasons.AccountBusy).ConfigureAwait(false);
                    return;
                }

                await Task.Delay(pause, _time, ct).ConfigureAwait(false);
            }

            ZaloSession? session = _sessions?.GetSession(accountId);
            if (session is null)
            {
                await this.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.AccountNotActive).ConfigureAwait(false);
                return;
            }

            // Nothing was asked of Zalo yet: after a stop the command goes back to pending.
            ct.ThrowIfCancellationRequested();
            try
            {
                await this.ReadAsync(command, accountId, session, turn, request, ct).ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                await _results.TryFinishStoppedAsync(command, ConnectorCommandState.Failed, ConnectorCommandResultPayload.Failed(ConnectorCommandReasons.Stopped), _time, ct)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            _ = turn.Gate.Release();
        }
    }

    private async Task ReadAsync(
        ConnectorCommandRecord command,
        Guid accountId,
        ZaloSession session,
        ZaloPollTurns.AccountTurn turn,
        PollReadRequest request,
        CancellationToken ct)
    {
        DateTimeOffset started = _time.GetUtcNow();
        turn.NextStart = started + MinCallSpacing;
        ZaloPollDetail detail;
        try
        {
            detail = await ProviderCall.ReadAsync(_callTimeout, _time, call => _api.GetPollDetailAsync(session, request.ProviderPollId, call), ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ZaloApiException or HttpRequestException or TimeoutException or IOException or ProviderCallTimedOutException
            or InvalidOperationException or FormatException or OverflowException or JsonException)
        {
            if (ZaloAccountThrottle.LooksLikeBlock(ex))
            {
                _ = _throttle.RegisterBlock(accountId, _time.GetUtcNow());
                await this.FinishAsync(command, ConnectorCommandState.Succeeded, ConnectorCommandStatuses.Throttled, ConnectorCommandReasons.ProviderThrottled).ConfigureAwait(false);
                return;
            }

            _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
            await this.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.ProviderError).ConfigureAwait(false);
            return;
        }

        _throttle.Clear(accountId);
        if (ToSnapshot(detail, request.ProviderPollId, session.Uid, started) is not { } snapshot)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, ConnectorCommandStatuses.Failed, ConnectorCommandReasons.UnusableAnswer).ConfigureAwait(false);
            return;
        }

        // False for a poll that was recalled meanwhile or that a later read already filled: there is nothing to tell then.
        _ = await _polls.ApplySnapshotAsync(command.OrganizationId, request.ConversationId, request.Seq, snapshot, ct).ConfigureAwait(false);
        await this.FinishAsync(command, ConnectorCommandState.Succeeded, ConnectorCommandStatuses.Ok, null).ConfigureAwait(false);
    }

    /// <summary>
    /// What is stored of an answer, or <see langword="null"/> for one that must not replace what is there: no options, another
    /// poll, an option id of 0 or below, or one id twice.
    /// </summary>
    internal static ChannelPollSnapshot? ToSnapshot(ZaloPollDetail? detail, long pollId, string? accountUid, DateTimeOffset readStartedAt)
    {
        if (detail?.Options is not { Count: > 0 } options || detail.PollId != pollId)
        {
            return null;
        }

        HashSet<long> seen = [];
        foreach (ZaloPollOption option in options)
        {
            if (option is null || option.OptionId <= 0 || !seen.Add(option.OptionId))
            {
                return null;
            }
        }

        int kept = Math.Min(options.Count, ChannelPollSnapshot.MaxOptions);
        long[] ids = new long[kept];
        string[] texts = new string[kept];
        int[] counts = new int[kept];
        bool[] chosen = new bool[kept];
        for (int i = 0; i < kept; i++)
        {
            ZaloPollOption option = options[i];
            ids[i] = option.OptionId;
            texts[i] = ZaloText.Clean(option.Content, ChannelPollSnapshot.MaxOptionTextLength);
            counts[i] = Math.Max(0, option.Votes);
            chosen[i] = option.Voted;
        }

        return new ChannelPollSnapshot
        {
            ProviderPollId = pollId,
            OptionIds = ids,
            OptionTexts = texts,
            OptionCounts = counts,
            OptionChosen = chosen,
            OptionsCut = options.Count > kept,
            IsMultiple = detail.AllowMultiChoices,
            IsAnonymous = detail.IsAnonymous,
            IsResultHidden = detail.HideVotePreview,
            IsOwn = !string.IsNullOrEmpty(accountUid) && string.Equals(detail.CreatorId, accountUid, StringComparison.Ordinal),
            IsClosed = detail.Closed,
            ClosesAt = ToTime(detail.ExpiredTime),
            ReadStartedAt = readStartedAt,
        };
    }

    // 0 and below is no end time; so is a number that no calendar holds.
    private static DateTimeOffset? ToTime(long value)
    {
        if (value <= 0)
        {
            return null;
        }

        long milliseconds = value < FirstMillisecondTime ? value * 1000 : value;
        return milliseconds <= LastMillisecondTime ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
    }

    private Task FinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, string status, string? reason)
        => _results.FinishAsync(command, state, new ConnectorCommandResultPayload(status, null, 0, null, null, reason));
}
