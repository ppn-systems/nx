// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Socket.Omnichannel.Contacts;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>
/// Manual channel friend flow: look up one user by phone, send a friend request, withdraw it, and answer a received one. Start packets are
/// never retried automatically; the caller polls <see cref="GetChannelFriendRequestAsync"/>.
/// </summary>
public interface IChannelFriendSocketClient
{
    /// <summary>Asks a channel account to look up one user by phone.</summary>
    Task<ChannelFriendRequestStartOutcome> FindChannelFriendByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default);

    /// <summary>Sends a friend request to the user found by an earlier lookup.</summary>
    Task<ChannelFriendRequestStartOutcome> SendChannelFriendRequestAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default);

    /// <summary>Withdraws a friend request previously sent by the channel account.</summary>
    Task<ChannelFriendRequestStartOutcome> UndoChannelFriendRequestAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default);

    /// <summary>Accepts or declines one friend request the account received, or closes its card without asking the platform.</summary>
    Task<AnswerChannelFriendInviteOutcome> AnswerChannelFriendInviteAsync(Guid conversationId, Guid messageId, ChannelFriendInviteAnswer answer, CancellationToken ct = default);

    /// <summary>Calls <paramref name="callback"/> when a card changes.</summary>
    IDisposable SubscribeChannelFriendInviteChanged(Action<ChannelFriendInviteChangedSnapshot> callback);

    /// <summary>Reads the status of a lookup, send or undo request.</summary>
    Task<ChannelFriendRequestPollOutcome> GetChannelFriendRequestAsync(Guid requestId, CancellationToken ct = default);
}
