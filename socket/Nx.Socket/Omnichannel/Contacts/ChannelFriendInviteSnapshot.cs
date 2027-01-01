// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.FriendRequests;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>The card of a friend request a channel account received.</summary>
/// <param name="State">Where the card stands.</param>
/// <param name="Note">What an agent should know about the last answer.</param>
/// <param name="RequestedAtUnixMs">When the request arrived.</param>
/// <param name="ClosedAtUnixMs">When the card was closed; 0 while it is open.</param>
public sealed record ChannelFriendInviteSnapshot(
    ChannelFriendInviteState State,
    ChannelFriendInviteNote Note,
    long RequestedAtUnixMs,
    long ClosedAtUnixMs);

/// <summary>Client outcome of one answer of a friend request.</summary>
public sealed record AnswerChannelFriendInviteOutcome(OpStatus Status, ChannelFriendRequestRefusal Refusal, ChannelFriendInviteSnapshot? Invite);

/// <summary>A card that changed.</summary>
public sealed record ChannelFriendInviteChangedSnapshot(Guid ConversationId, Guid MessageId, ChannelFriendInviteSnapshot Invite);
