// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel.Friends;

/// <summary>
/// Manual, one-at-a-time friend lookup and friend request. Each method re-checks the explicit permission server-side;
/// the phone number is never logged, stored or echoed.
/// </summary>
public interface IChannelFriendRequestService
{
    /// <summary>Queues one lookup of one user by phone.</summary>
    Task<ChannelFriendRequestStarted> StartFindByPhoneAsync(RequestContext context, Guid channelAccountId, string phone, CancellationToken ct = default);

    /// <summary>Queues one friend request to the user found by the caller's own earlier lookup.</summary>
    Task<ChannelFriendRequestStarted> StartSendAsync(RequestContext context, Guid channelAccountId, Guid lookupRequestId, string? greeting, CancellationToken ct = default);

    /// <summary>Queues one withdrawal of one friend request the channel account sent; any member holding the permission may withdraw it.</summary>
    Task<ChannelFriendRequestStarted> StartUndoAsync(RequestContext context, Guid channelAccountId, Guid sendRequestId, CancellationToken ct = default);

    /// <summary>Reads the status of a request started by the caller.</summary>
    Task<ChannelFriendRequestOutcome> GetOutcomeAsync(RequestContext context, Guid requestId, CancellationToken ct = default);
}
