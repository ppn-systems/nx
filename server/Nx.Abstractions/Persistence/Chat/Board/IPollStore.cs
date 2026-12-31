// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;
using Nx.Contracts.Identity.Roles;

namespace Nx.Abstractions.Persistence.Chat.Board;

/// <summary>
/// Votes and reads of polls. A poll is written with its message by <see cref="IRoomTimelineStore.AppendMessageAsync"/>.
/// Implementations never log an option or a voter.
/// </summary>
public interface IPollStore
{
    /// <summary>
    /// Replaces the member's choice under a lock on the poll alone, and checks in later statements that the member may still vote.
    /// A vote takes no room sequence.
    /// </summary>
    Task<PollVoteResult> VoteAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId memberId,
        int optionMask,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Closes a poll and stamps its message with one room sequence. Closing a closed or ended poll changes nothing.</summary>
    Task<PollCloseResult> CloseAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MessageId messageId,
        MemberId actorId,
        OrganizationRole actorRole,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>The counts to push to the room, without a viewer's choice, and who may not see the message; null when the poll is gone.</summary>
    Task<PollSnapshot?> ReadForPushAsync(OrganizationId organizationId, RoomId roomId, MessageId messageId, CancellationToken ct = default);

    /// <summary>The polls of those messages that the member may see, with the member's choice. The other ids are left out.</summary>
    Task<IReadOnlyList<(MessageId MessageId, PollRecord Poll)>> GetPollsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        IReadOnlyList<MessageId> messageIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Who voted for one option, in member id order. An anonymous poll answers <see cref="PollStoreStatus.Forbidden"/>.</summary>
    Task<PollVoterPage> ListVotersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId viewer,
        MessageId messageId,
        int optionIndex,
        Guid afterMemberId,
        int limit,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
