// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Internal;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;

namespace Nx.Application.Chat.Board;

/// <summary>
/// Polls. A create is a send with a poll, so it takes every rule of a send. A vote needs membership only, takes no room sequence
/// and notifies nobody; the room learns the counts through <see cref="PollCountCoalescer"/>. Nothing here logs an option or a voter.
/// </summary>
public sealed class RoomPollService : IRoomPollService
{
    private readonly IRoomMessagingService _messaging;
    private readonly IRoomAccessStore _roomAccessStore;
    private readonly IPollStore _pollStore;
    private readonly IChatRealtimeNotifier _chatNotifier;
    private readonly IPollRealtimeNotifier _pollNotifier;
    private readonly PollCountCoalescer _counts;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="RoomPollService"/>.</summary>
    public RoomPollService(
        IRoomMessagingService messaging,
        IRoomAccessStore roomAccessStore,
        IPollStore pollStore,
        IChatRealtimeNotifier chatNotifier,
        IPollRealtimeNotifier pollNotifier,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(messaging);
        ArgumentNullException.ThrowIfNull(roomAccessStore);
        ArgumentNullException.ThrowIfNull(pollStore);
        ArgumentNullException.ThrowIfNull(chatNotifier);
        ArgumentNullException.ThrowIfNull(pollNotifier);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _messaging = messaging;
        _roomAccessStore = roomAccessStore;
        _pollStore = pollStore;
        _chatNotifier = chatNotifier;
        _pollNotifier = pollNotifier;
        _time = time;
        _logger = logger;
        _counts = new PollCountCoalescer(pollStore, pollNotifier, time, logger);
    }

    /// <inheritdoc />
    public Task<SendMessageResult> CreatePollAsync(RequestContext context, CreatePollCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!PollPolicy.TryCreate(
                command.Question,
                command.Options,
                command.Multiple,
                command.Anonymous,
                command.ClosesAtUnixMs,
                _time.GetUtcNow(),
                out string question,
                out PollDraft? draft))
        {
            return Task.FromResult(new SendMessageResult { Status = OpStatus.Invalid });
        }

        return _messaging.SendMessageAsync(
            context,
            new SendMessageCommand
            {
                RoomId = command.RoomId,
                ClientMessageId = command.ClientMessageId,
                Body = question,
                Poll = draft,
            },
            ct);
    }

    /// <inheritdoc />
    public async Task<PollResult> VoteAsync(RequestContext context, RoomId roomId, MessageId messageId, int optionMask, CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty || optionMask < 0)
        {
            return new PollResult(OpStatus.Invalid, null);
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new PollResult(access.Status, null);
        }

        PollVoteResult result = await _pollStore
            .VoteAsync(context.OrganizationId, roomId, messageId, context.MemberId, optionMask, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (result is { Status: PollStoreStatus.Updated, Poll: { } poll })
        {
            _counts.Mark(context.OrganizationId, roomId, messageId);
            await _pollNotifier
                .PublishOwnPollVoteAsync(context.OrganizationId, context.MemberId, roomId, messageId, poll, context.ConnectionKey, ct)
                .ConfigureAwait(false);
            _logger.PollVoteCommitted(context.OrganizationId.Value, roomId.Value, messageId.Value, poll.Version);
        }

        return new PollResult(Map(result.Status), result.Poll);
    }

    /// <inheritdoc />
    public async Task<OpStatus> ClosePollAsync(RequestContext context, RoomId roomId, MessageId messageId, CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty)
        {
            return OpStatus.Invalid;
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return access.Status;
        }

        PollCloseResult result = await _pollStore
            .CloseAsync(context.OrganizationId, roomId, messageId, context.MemberId, context.Role, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);

        if (result is { Status: PollStoreStatus.Updated, Message: { } closed })
        {
            await _chatNotifier.PublishRoomMessageChangedAsync(
                context.OrganizationId,
                closed,
                result.HiddenFrom,
                RoomTimelineEventKind.PollClosed,
                excludeConnectionKey: null,
                ct: ct).ConfigureAwait(false);
            _logger.PollClosed(context.OrganizationId.Value, closed.RoomId.Value, closed.Id.Value, closed.ModSeq);
        }

        return Map(result.Status);
    }

    /// <inheritdoc />
    public async Task<PollListResult> GetPollsAsync(RequestContext context, RoomId roomId, IReadOnlyList<MessageId> messageIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(messageIds);
        if (roomId.IsEmpty)
        {
            return new PollListResult(OpStatus.Invalid, []);
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new PollListResult(access.Status, []);
        }

        IReadOnlyList<(MessageId MessageId, PollRecord Poll)> polls = await _pollStore
            .GetPollsAsync(context.OrganizationId, roomId, context.MemberId, messageIds, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return new PollListResult(OpStatus.Ok, polls);
    }

    /// <inheritdoc />
    public async Task<PollVoterListResult> ListVotersAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit,
        CancellationToken ct = default)
    {
        if (roomId.IsEmpty || messageId.IsEmpty || optionIndex < 0 || limit is < 1 or > PollPolicy.MaxVoterPage)
        {
            return new PollVoterListResult(OpStatus.Invalid, [], false);
        }

        RoomAccessCheck access = await CallerRoomAccessGuard
            .RequireRoomMemberAsync(_roomAccessStore, context, roomId, ct)
            .ConfigureAwait(false);
        if (!access.IsOk)
        {
            return new PollVoterListResult(access.Status, [], false);
        }

        PollVoterPage page = await _pollStore
            .ListVotersAsync(context.OrganizationId, roomId, context.MemberId, messageId, optionIndex, afterMemberId, limit, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return new PollVoterListResult(Map(page.Status), page.Voters, page.HasMore);
    }

    private static OpStatus Map(PollStoreStatus status) => status switch
    {
        PollStoreStatus.Updated or PollStoreStatus.NoOp => OpStatus.Ok,
        PollStoreStatus.NotFound => OpStatus.NotFound,
        PollStoreStatus.Closed => OpStatus.Conflict,
        PollStoreStatus.Invalid => OpStatus.Invalid,
        PollStoreStatus.Forbidden => OpStatus.Forbidden,
        _ => OpStatus.Fault,
    };
}
