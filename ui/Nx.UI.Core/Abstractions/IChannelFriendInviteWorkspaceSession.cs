// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>The friend requests a channel account received: the card's changes and an agent's one answer.</summary>
public interface IChannelFriendInviteWorkspaceSession
{
    /// <summary>Raised with the conversation, the message and the card when a card changed. It is no new message.</summary>
    event Action<Guid, Guid, ChannelFriendInviteItem>? ChannelFriendInviteChanged;

    /// <summary>Whether this server lets agents answer; <see langword="null"/> until the server said.</summary>
    bool? CanAnswerChannelFriendInvites { get; }

    /// <summary>Sends one answer, once. A lost reply is not sent again.</summary>
    Task<ChannelFriendInviteReply> AnswerChannelFriendInviteAsync(Guid roomId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default);
}
