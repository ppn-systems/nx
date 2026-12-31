// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Domain.Omnichannel.Friends;

/// <summary>The card of one friend request a channel account received. It holds no name, greeting or provider id of the person.</summary>
/// <param name="State">Where the request stands.</param>
/// <param name="Note">What happened to the last answer.</param>
/// <param name="RequestedAt">When the request was made, or arrived when the provider gave no time.</param>
/// <param name="ClosedAt">When the card was closed, or <see langword="null"/> while it is open.</param>
/// <param name="AnswerRequestId">The answer on its way, or <see langword="null"/>.</param>
public sealed record ChannelFriendInviteRecord(
    ChannelFriendInviteState State,
    ChannelFriendInviteNote Note,
    DateTimeOffset RequestedAt,
    DateTimeOffset? ClosedAt = null,
    Guid? AnswerRequestId = null)
{
    /// <summary>Gets a value indicating whether the request can still be answered or is being answered.</summary>
    public bool IsOpen => this.State <= ChannelFriendInviteState.Declining;
}
