// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Omnichannel.Friends;

namespace Nx.Abstractions.Omnichannel.Friends;

/// <summary>Result of one answer to a received friend request.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Refusal">Why nothing was done, or none.</param>
/// <param name="Invite">The card as stored now, when the caller may see it.</param>
public readonly record struct ChannelFriendAnswerResult(
    OpStatus Status,
    ChannelFriendRequestRefusal Refusal = ChannelFriendRequestRefusal.None,
    ChannelFriendInviteRecord? Invite = null);

/// <summary>Answers received friend requests: always an agent, one at a time.</summary>
public interface IChannelFriendInviteService
{
    /// <summary>Queues an accept or a decline of the card of a message, or closes a card without asking the provider.</summary>
    Task<ChannelFriendAnswerResult> AnswerAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        ChannelFriendInviteAnswer answer,
        CancellationToken ct = default);
}
