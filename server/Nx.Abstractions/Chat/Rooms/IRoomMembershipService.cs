// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Chat.Rooms;

/// <summary>Segregated application service managing the membership of existing rooms.</summary>
public interface IRoomMembershipService
{
    /// <summary>Lists one page of the public channels of the caller's organization that can be joined.</summary>
    Task<(OpStatus Status, IReadOnlyList<PublicChannelRecord> Channels, bool HasMore)> ListPublicChannelsAsync(
        RequestContext context,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Joins a public channel in the caller's organization.</summary>
    Task<OpStatus> JoinPublicChannelAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Adds one or more active organization members to a channel.</summary>
    Task<OpStatus> AddRoomMembersAsync(
        RequestContext context,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        CancellationToken ct = default);

    /// <summary>Removes the caller from a non-managed channel.</summary>
    Task<OpStatus> LeaveRoomAsync(
        RequestContext context,
        RoomId roomId,
        CancellationToken ct = default);
}
