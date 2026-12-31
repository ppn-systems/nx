// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Board;

/// <summary>Polls in internal rooms: create, vote, close, read and list voters.</summary>
public interface IRoomPollService
{
    /// <summary>Sends a poll as a message, under the rules of a send.</summary>
    Task<SendMessageResult> CreatePollAsync(RequestContext context, CreatePollCommand command, CancellationToken ct = default);

    /// <summary>Replaces or withdraws the caller's choice. Voting follows membership, not the posting policy.</summary>
    Task<PollResult> VoteAsync(RequestContext context, RoomId roomId, MessageId messageId, int optionMask, CancellationToken ct = default);

    /// <summary>Ends a poll.</summary>
    Task<OpStatus> ClosePollAsync(RequestContext context, RoomId roomId, MessageId messageId, CancellationToken ct = default);

    /// <summary>The polls of those messages that the caller may see, with the caller's choice.</summary>
    Task<PollListResult> GetPollsAsync(RequestContext context, RoomId roomId, IReadOnlyList<MessageId> messageIds, CancellationToken ct = default);

    /// <summary>Who voted for an option of a poll with names.</summary>
    Task<PollVoterListResult> ListVotersAsync(
        RequestContext context,
        RoomId roomId,
        MessageId messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit,
        CancellationToken ct = default);
}
