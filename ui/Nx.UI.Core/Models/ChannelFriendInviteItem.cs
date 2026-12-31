// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.UI.Core.Models;

/// <summary>
/// The card of a friend request a channel account received, as the server last said. The client only repeats it.
/// </summary>
/// <param name="State">Where the card stands.</param>
/// <param name="Note">What an agent should know about the last answer.</param>
/// <param name="RequestedAtUtc">When the request arrived.</param>
/// <param name="ClosedAtUtc">When the card was closed; <see langword="null"/> while it is open.</param>
public sealed record ChannelFriendInviteItem(
    ChannelFriendInviteState State,
    ChannelFriendInviteNote Note,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? ClosedAtUtc = null)
{
    /// <summary>Whether the request can no longer change: it was accepted, declined or is no longer open.</summary>
    public bool IsClosed => this.State is ChannelFriendInviteState.Accepted or ChannelFriendInviteState.Declined or ChannelFriendInviteState.NoLongerOpen;

    /// <summary>
    /// The state to show when <paramref name="next"/> arrives over <paramref name="held"/>. A closed state is final: a
    /// late open one never replaces it.
    /// </summary>
    public static ChannelFriendInviteItem? Merge(ChannelFriendInviteItem? held, ChannelFriendInviteItem? next)
    {
        if (held is null || next is null)
        {
            return next ?? held;
        }

        return (held.IsClosed && !next.IsClosed) || next == held ? held : next;
    }
}

/// <summary>
/// The answer to one press on a card. <see cref="Status"/> is <see cref="OpStatus.Fault"/> when no answer came, so
/// whether the server has it is not known.
/// </summary>
/// <param name="Status">What the server answered.</param>
/// <param name="Refusal">Why nothing was queued.</param>
/// <param name="Invite">The card as the server holds it, when it said.</param>
public sealed record ChannelFriendInviteReply(OpStatus Status, ChannelFriendRequestRefusal Refusal, ChannelFriendInviteItem? Invite);
