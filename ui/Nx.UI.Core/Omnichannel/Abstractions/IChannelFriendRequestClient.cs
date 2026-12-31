// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Manual channel friend flow of the signed-in agent. The server stays the authority on every gate; start calls are
/// never retried and the caller polls <see cref="GetAsync"/>.
/// </summary>
public interface IChannelFriendRequestClient
{
    /// <summary>Asks the channel account to look up one user by phone.</summary>
    Task<ChannelFriendRequestStart> FindByPhoneAsync(Guid channelAccountId, string phone, CancellationToken ct = default);

    /// <summary>Sends a friend request to the user found by the lookup <paramref name="lookupRequestId"/>.</summary>
    Task<ChannelFriendRequestStart> SendAsync(Guid channelAccountId, Guid lookupRequestId, string greeting, CancellationToken ct = default);

    /// <summary>Withdraws the friend request <paramref name="sendRequestId"/>; the answer carries a new request id to poll.</summary>
    Task<ChannelFriendRequestStart> UndoAsync(Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default);

    /// <summary>Reads the status of a lookup, send or undo request.</summary>
    Task<ChannelFriendRequestPoll> GetAsync(Guid requestId, CancellationToken ct = default);
}
